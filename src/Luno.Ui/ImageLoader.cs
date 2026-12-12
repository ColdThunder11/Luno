// High-level multi-format image loader and ImageFit geometry calculator.
// Delegates decoding exclusively to the platform's zero-dependency native OS image codec
// (Windows WIC / macOS ImageIO).

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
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

/// <summary>Decodes and caches images via native OS codecs (Windows WIC / macOS ImageIO).</summary>
public static class ImageLoader
{
    private static readonly ConcurrentDictionary<(string Path, long Ticks), Scene.Image> FileCache = new();
    private static readonly ConcurrentDictionary<string, Scene.Image> UrlCache = new(StringComparer.Ordinal);
    private static readonly Lazy<HttpClient> SharedHttp = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(15) });

    /// <summary>Native platform decoder wired automatically by <c>LunoApp</c> (Windows WIC / macOS ImageIO).</summary>
    public static IImageDecoder? NativeDecoder { get; set; }

    /// <summary>Main-thread dispatcher wired automatically by <c>LunoApp</c> for async image loads.</summary>
    public static Action<Action>? PostToMain { get; set; }

    /// <summary>Decodes encoded image bytes (PNG, JPEG, WebP, GIF, BMP, ICO, TIFF, etc.) via the native OS codec.</summary>
    public static Scene.Image FromBytes(ReadOnlySpan<byte> bytes)
    {
        IImageDecoder decoder = NativeDecoder
            ?? throw new InvalidOperationException("No native IImageDecoder is registered. Start via LunoApp.Run or set ImageLoader.NativeDecoder.");
        DecodedImage decoded = decoder.Decode(bytes);
        return new Scene.Image { W = decoded.Width, H = decoded.Height, Pix = decoded.PremulRgba };
    }

    /// <summary>Decodes an image file from disk (PNG, JPEG, WebP, GIF, BMP, ICO, TIFF, etc.), caching by path and timestamp.</summary>
    public static Scene.Image FromFile(string path, bool cache = true)
    {
        IImageDecoder decoder = NativeDecoder
            ?? throw new InvalidOperationException("No native IImageDecoder is registered. Start via LunoApp.Run or set ImageLoader.NativeDecoder.");
        string fullPath = Path.GetFullPath(path);
        long ticks = File.GetLastWriteTimeUtc(fullPath).Ticks;
        if (cache && FileCache.TryGetValue((fullPath, ticks), out Scene.Image? cached))
        {
            return cached;
        }

        DecodedImage decoded = decoder.DecodeFile(fullPath);
        var img = new Scene.Image { W = decoded.Width, H = decoded.Height, Pix = decoded.PremulRgba };

        if (cache)
        {
            FileCache[(fullPath, ticks)] = img;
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

    /// <summary>Downloads and decodes an image asynchronously on a background thread (with in-memory URL caching).</summary>
    public static async Task<Scene.Image> FromUrlAsync(string url, CancellationToken cancellationToken = default)
    {
        if (UrlCache.TryGetValue(url, out Scene.Image? cached))
        {
            return cached;
        }
        byte[] data = await SharedHttp.Value.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
        Scene.Image decoded = await Task.Run(() => FromBytes(data), cancellationToken).ConfigureAwait(false);
        UrlCache[url] = decoded;
        return decoded;
    }

    /// <summary>Clears cached file and URL images.</summary>
    public static void ClearCache()
    {
        FileCache.Clear();
        UrlCache.Clear();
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
