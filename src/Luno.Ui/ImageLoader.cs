// High-level multi-format image loader and ImageFit geometry calculator.
// Delegates decoding exclusively to the platform's zero-dependency native OS image codec
// (Windows WIC / macOS ImageIO / Linux PNG+gdk-pixbuf).
// Remote URL fetching is opt-in via UrlFetcher so offline NativeAOT apps omit System.Net.Http / TLS / Crypto.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Luno.Core;
using Luno.Platform;

namespace Luno.Ui;

/// <summary>Controls how a <c>Views.Image</c> element fits within its layout box.</summary>
public enum ImageFit : byte
{
    /// <summary>Scales uniformly to fit entirely inside the box while preserving aspect ratio (letterboxed).</summary>
    Contain = 0,
    /// <summary>Scales uniformly to fill the entire box while preserving aspect ratio (cropped symmetrically).</summary>
    Cover = 1,
    /// <summary>Stretches the image to fill the box exactly without preserving aspect ratio.</summary>
    Fill = 2,
    /// <summary>Draws at natural 1:1 DIP dimensions centered inside the box, cropping if larger.</summary>
    None = 3,
    /// <summary>Behaves like <see cref="Contain"/> if the image is larger than the box, otherwise like <see cref="None"/>.</summary>
    ScaleDown = 4,
}

/// <summary>Decodes and caches images via native OS codecs (Windows WIC / macOS ImageIO / Linux).</summary>
public static class ImageLoader
{
    private static readonly object CacheGate = new();
    private static readonly Dictionary<string, (long Ticks, Scene.Image Image)> FileCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Scene.Image> UrlCache = new(StringComparer.Ordinal);

    /// <summary>Native platform decoder wired automatically by <c>LunoApp</c>.</summary>
    public static IImageDecoder? NativeDecoder { get; set; }

    /// <summary>Main-thread dispatcher wired automatically by <c>LunoApp</c> for async image loads.</summary>
    public static Action<Action>? PostToMain { get; set; }

    /// <summary>
    /// Optional async fetcher for HTTP(S) image URLs (e.g. <c>(url, ct) =&gt; httpClient.GetByteArrayAsync(url, ct)</c>).
    /// Kept opt-in so offline NativeAOT apps do not link <c>System.Net.Http</c> or TLS/cryptography assemblies.
    /// </summary>
    public static Func<string, CancellationToken, Task<byte[]>>? UrlFetcher { get; set; }

    /// <summary>Decodes encoded image bytes (PNG, JPEG, WebP, GIF, BMP, ICO, TIFF, etc.) via the native OS codec.</summary>
    public static Scene.Image FromBytes(ReadOnlySpan<byte> bytes)
    {
        IImageDecoder decoder = NativeDecoder
            ?? throw new InvalidOperationException("No native IImageDecoder is registered. Start via LunoApp.Run or set ImageLoader.NativeDecoder.");
        DecodedImage decoded = decoder.Decode(bytes);
        return Scene.Scene.NewImageRGBA(decoded.Width, decoded.Height, decoded.PremulRgba);
    }

    /// <summary>Wraps a premultiplied RGBA8888 pixel buffer with a unique GPU texture identity.</summary>
    public static Scene.Image FromRgba(int width, int height, byte[] premulRgba) =>
        Scene.Scene.NewImageRGBA(width, height, premulRgba);

    /// <summary>Decodes an image file from disk (PNG, JPEG, WebP, GIF, BMP, ICO, TIFF, etc.), caching by path and timestamp.</summary>
    public static Scene.Image FromFile(string path, bool cache = true)
    {
        IImageDecoder decoder = NativeDecoder
            ?? throw new InvalidOperationException("No native IImageDecoder is registered. Start via LunoApp.Run or set ImageLoader.NativeDecoder.");
        string fullPath = Path.GetFullPath(path);
        long ticks = File.GetLastWriteTimeUtc(fullPath).Ticks;
        if (cache)
        {
            lock (CacheGate)
            {
                if (FileCache.TryGetValue(fullPath, out var entry) && entry.Ticks == ticks)
                {
                    return entry.Image;
                }
            }
        }

        DecodedImage decoded = decoder.DecodeFile(fullPath);
        Scene.Image img = Scene.Scene.NewImageRGBA(decoded.Width, decoded.Height, decoded.PremulRgba);

        if (cache)
        {
            lock (CacheGate)
            {
                FileCache[fullPath] = (ticks, img);
            }
        }
        return img;
    }

    /// <summary>Tries to decode an image file from disk, returning <see langword="null"/> on failure.</summary>
    public static Scene.Image? TryFromFile(string path, bool cache = true)
    {
        try
        {
            return FromFile(path, cache);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Downloads and decodes an image asynchronously using <see cref="UrlFetcher"/> (with in-memory URL caching).</summary>
    public static async Task<Scene.Image> FromUrlAsync(string url, CancellationToken cancellationToken = default)
    {
        lock (CacheGate)
        {
            if (UrlCache.TryGetValue(url, out Scene.Image? cached))
            {
                return cached;
            }
        }
        Func<string, CancellationToken, Task<byte[]>> fetcher = UrlFetcher
            ?? throw new InvalidOperationException(
                "No ImageLoader.UrlFetcher is registered. Set ImageLoader.UrlFetcher = (u, ct) => httpClient.GetByteArrayAsync(u, ct) to load remote images.");
        byte[] data = await fetcher(url, cancellationToken).ConfigureAwait(false);
        Scene.Image decoded = await Task.Run(() => FromBytes(data), cancellationToken).ConfigureAwait(false);
        lock (CacheGate)
        {
            UrlCache[url] = decoded;
        }
        return decoded;
    }

    /// <summary>Clears cached file and URL images.</summary>
    public static void ClearCache()
    {
        lock (CacheGate)
        {
            FileCache.Clear();
            UrlCache.Clear();
        }
    }

    /// <summary>Computes destination DIP rect and source pixel crop rect for <paramref name="fit"/>.</summary>
    public static (Rect Dst, Rect Src) ComputeFitRects(Rect box, int imgW, int imgH, ImageFit fit)
    {
        if (box.W <= 0f || box.H <= 0f || imgW <= 0 || imgH <= 0)
        {
            return (default, default);
        }

        float iw = imgW;
        float ih = imgH;
        var fullSrc = new Rect(0f, 0f, iw, ih);

        if (fit == ImageFit.ScaleDown)
        {
            fit = (iw > box.W || ih > box.H) ? ImageFit.Contain : ImageFit.None;
        }

        switch (fit)
        {
            case ImageFit.Fill:
                return (box, fullSrc);

            case ImageFit.Contain:
            {
                float s = MathF.Min(box.W / iw, box.H / ih);
                float dw = iw * s;
                float dh = ih * s;
                return (new Rect(box.X + (box.W - dw) * 0.5f, box.Y + (box.H - dh) * 0.5f, dw, dh), fullSrc);
            }

            case ImageFit.Cover:
            {
                float s = MathF.Max(box.W / iw, box.H / ih);
                float srcW = MathF.Min(iw, box.W / s);
                float srcH = MathF.Min(ih, box.H / s);
                var src = new Rect((iw - srcW) * 0.5f, (ih - srcH) * 0.5f, srcW, srcH);
                return (box, src);
            }

            case ImageFit.None:
            {
                float visW = MathF.Min(box.W, iw);
                float visH = MathF.Min(box.H, ih);
                var dst = new Rect(box.X + (box.W - visW) * 0.5f, box.Y + (box.H - visH) * 0.5f, visW, visH);
                var src = new Rect((iw - visW) * 0.5f, (ih - visH) * 0.5f, visW, visH);
                return (dst, src);
            }

            default:
                return (box, fullSrc);
        }
    }
}
