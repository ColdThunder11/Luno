// Zero-dependency PNG encoder, PNG decoder, layout-issue box annotator, and pixel diff
// for cross-platform offscreen E2E visual testing and failure diagnostics.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Luno.Core;

namespace Luno.Headless;

/// <summary>Result of comparing an offscreen rendered frame against a golden PNG snapshot.</summary>
public sealed record SnapshotDiffResult(
    bool Passed,
    int Width,
    int Height,
    int MaxChannelDiff,
    int DifferingPixels,
    double DiffRatio,
    byte[]? DiffStraightRgba,
    string Summary);

/// <summary>Pure-C# PNG encode/decode and visual diff utilities (zero native/OS codec dependencies).</summary>
public static class PngCodec
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Encodes tightly packed straight RGBA8888 pixels to a standard PNG byte array.</summary>
    public static byte[] EncodeStraightRgba(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (rgba.Length < width * height * 4) throw new ArgumentException("Pixel buffer too small.", nameof(rgba));

        using var ms = new MemoryStream();
        ms.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR"u8, ihdr);

        using var idat = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionLevel.Fastest, leaveOpen: true))
        {
            int rowBytes = width * 4;
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0); // filter type 0 (None)
                zlib.Write(rgba.Slice(y * rowBytes, rowBytes));
            }
        }
        WriteChunk(ms, "IDAT"u8, idat.ToArray());
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    /// <summary>Converts premultiplied BGRA8888 (with arbitrary stride) to tightly packed straight RGBA8888.</summary>
    public static byte[] PremulBgraToStraightRgba(ReadOnlySpan<byte> bgra, int stride, int width, int height)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int srcRow = y * stride;
            int dstRow = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int s = srcRow + x * 4;
                int d = dstRow + x * 4;
                byte a = bgra[s + 3];
                if (a == 0) continue;
                if (a == 255)
                {
                    rgba[d] = bgra[s + 2];
                    rgba[d + 1] = bgra[s + 1];
                    rgba[d + 2] = bgra[s];
                    rgba[d + 3] = 255;
                }
                else
                {
                    rgba[d] = (byte)Math.Min(255, (bgra[s + 2] * 255 + a / 2) / a);
                    rgba[d + 1] = (byte)Math.Min(255, (bgra[s + 1] * 255 + a / 2) / a);
                    rgba[d + 2] = (byte)Math.Min(255, (bgra[s] * 255 + a / 2) / a);
                    rgba[d + 3] = a;
                }
            }
        }
        return rgba;
    }

    /// <summary>Decodes an 8-bit non-interlaced RGBA/RGB PNG (including PNGs produced by <see cref="EncodeStraightRgba"/>) into straight RGBA8888.</summary>
    public static (int Width, int Height, byte[] StraightRgba) DecodeStraightRgba(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(Signature))
            throw new InvalidDataException("Invalid PNG signature.");

        int width = 0, height = 0, bitDepth = 0, colorType = -1, interlace = 0;
        using var idat = new MemoryStream();
        bool ended = false;
        int at = 8;
        while (at + 12 <= png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.Slice(at, 4));
            if (len < 0 || at + 12 + len > png.Length) throw new InvalidDataException("Corrupt PNG chunk length.");
            uint type = BinaryPrimitives.ReadUInt32BigEndian(png.Slice(at + 4, 4));
            ReadOnlySpan<byte> data = png.Slice(at + 8, len);
            at += 12 + len;
            switch (type)
            {
                case 0x49484452: // IHDR
                    if (len != 13) throw new InvalidDataException("Invalid IHDR.");
                    width = BinaryPrimitives.ReadInt32BigEndian(data[0..4]);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..8]);
                    bitDepth = data[8];
                    colorType = data[9];
                    interlace = data[12];
                    break;
                case 0x49444154: // IDAT
                    idat.Write(data);
                    break;
                case 0x49454E44: // IEND
                    ended = true;
                    break;
            }
            if (ended) break;
        }
        if (!ended || width <= 0 || height <= 0 || bitDepth != 8 || interlace != 0 || colorType is not (2 or 6))
            throw new NotSupportedException($"Unsupported PNG format ({width}x{height}, depth={bitDepth}, colorType={colorType}, interlace={interlace}).");

        int bpp = colorType == 6 ? 4 : 3;
        int stride = width * bpp;
        byte[] raw = new byte[height * (stride + 1)];
        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        {
            int readTotal = 0;
            while (readTotal < raw.Length)
            {
                int n = zlib.Read(raw, readTotal, raw.Length - readTotal);
                if (n == 0) break;
                readTotal += n;
            }
            if (readTotal < raw.Length) throw new InvalidDataException("Truncated PNG IDAT stream.");
        }

        byte[] prev = new byte[stride];
        byte[] cur = new byte[stride];
        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int srcRow = y * (stride + 1);
            byte filter = raw[srcRow];
            for (int x = 0; x < stride; x++)
            {
                byte r = raw[srcRow + 1 + x];
                byte a = x >= bpp ? cur[x - bpp] : (byte)0;
                byte b = prev[x];
                byte c = x >= bpp ? prev[x - bpp] : (byte)0;
                cur[x] = filter switch
                {
                    0 => r,
                    1 => (byte)(r + a),
                    2 => (byte)(r + b),
                    3 => (byte)(r + ((a + b) >> 1)),
                    4 => (byte)(r + Paeth(a, b, c)),
                    _ => throw new InvalidDataException($"Unknown PNG filter {filter}."),
                };
            }
            int dstRow = y * width * 4;
            if (bpp == 4)
            {
                Buffer.BlockCopy(cur, 0, rgba, dstRow, stride);
            }
            else
            {
                for (int x = 0; x < width; x++)
                {
                    rgba[dstRow + x * 4] = cur[x * 3];
                    rgba[dstRow + x * 4 + 1] = cur[x * 3 + 1];
                    rgba[dstRow + x * 4 + 2] = cur[x * 3 + 2];
                    rgba[dstRow + x * 4 + 3] = 255;
                }
            }
            (prev, cur) = (cur, prev);
        }
        return (width, height, rgba);
    }

    /// <summary>Overlays crisp red/amber diagnostic bounding boxes on straight RGBA pixels for visual failure inspection.</summary>
    public static void AnnotateLayoutIssues(byte[] straightRgba, int width, int height, float scale, IReadOnlyList<LayoutIssue> issues)
    {
        for (int i = 0; i < issues.Count; i++)
        {
            LayoutIssue issue = issues[i];
            (byte r, byte g, byte b) = issue.Severity == LayoutIssueSeverity.Error
                ? ((byte)245, (byte)55, (byte)65)
                : ((byte)250, (byte)175, (byte)40);

            DrawRectOutline(straightRgba, width, height, issue.Bounds, scale, r, g, b, thickness: Math.Max(2, (int)MathF.Round(2f * scale)));
            if (issue.RelatedBounds is { } rel)
            {
                DrawRectOutline(straightRgba, width, height, rel, scale, 80, 190, 255, thickness: Math.Max(1, (int)MathF.Round(1.5f * scale)));
            }
        }
    }

    /// <summary>Compares two straight RGBA buffers pixel-by-pixel with configurable channel tolerance and differing-pixel ratio.</summary>
    public static SnapshotDiffResult CompareRgba(
        ReadOnlySpan<byte> actual,
        int actualW,
        int actualH,
        ReadOnlySpan<byte> expected,
        int expectedW,
        int expectedH,
        int maxChannelDiff = 2,
        double maxDiffRatio = 0.005)
    {
        if (actualW != expectedW || actualH != expectedH)
        {
            return new SnapshotDiffResult(
                Passed: false,
                Width: actualW,
                Height: actualH,
                MaxChannelDiff: 255,
                DifferingPixels: actualW * actualH,
                DiffRatio: 1.0,
                DiffStraightRgba: null,
                Summary: $"Snapshot size mismatch: actual={actualW}x{actualH}, expected={expectedW}x{expectedH}");
        }

        int total = actualW * actualH;
        int differing = 0;
        int maxDiff = 0;
        byte[]? diffBuf = null;

        for (int p = 0; p < total; p++)
        {
            int o = p * 4;
            int dr = Math.Abs(actual[o] - expected[o]);
            int dg = Math.Abs(actual[o + 1] - expected[o + 1]);
            int db = Math.Abs(actual[o + 2] - expected[o + 2]);
            int da = Math.Abs(actual[o + 3] - expected[o + 3]);
            int d = Math.Max(Math.Max(dr, dg), Math.Max(db, da));
            if (d > maxDiff) maxDiff = d;
            if (d > maxChannelDiff)
            {
                differing++;
                diffBuf ??= CreateDimmedCopy(actual, actualW, actualH);
                diffBuf[o] = 255;
                diffBuf[o + 1] = 40;
                diffBuf[o + 2] = 90;
                diffBuf[o + 3] = 255;
            }
        }

        double ratio = total > 0 ? (double)differing / total : 0.0;
        bool passed = ratio <= maxDiffRatio;
        string summary = $"Snapshot diff ({actualW}x{actualH}): maxDiff={maxDiff}/255, differing={differing}/{total} ({ratio:P3}, limit {maxDiffRatio:P3})";
        return new SnapshotDiffResult(passed, actualW, actualH, maxDiff, differing, ratio, diffBuf, summary);
    }

    private static byte[] CreateDimmedCopy(ReadOnlySpan<byte> src, int w, int h)
    {
        byte[] dst = new byte[w * h * 4];
        for (int i = 0; i < dst.Length; i += 4)
        {
            dst[i] = (byte)(src[i] / 3);
            dst[i + 1] = (byte)(src[i + 1] / 3);
            dst[i + 2] = (byte)(src[i + 2] / 3);
            dst[i + 3] = 255;
        }
        return dst;
    }

    private static void DrawRectOutline(byte[] rgba, int imgW, int imgH, Rect dipRect, float scale, byte r, byte g, byte b, int thickness)
    {
        int x0 = Math.Clamp((int)MathF.Floor(dipRect.X * scale), 0, Math.Max(0, imgW - 1));
        int y0 = Math.Clamp((int)MathF.Floor(dipRect.Y * scale), 0, Math.Max(0, imgH - 1));
        int x1 = Math.Clamp((int)MathF.Ceiling((dipRect.X + dipRect.W) * scale), x0 + 1, imgW);
        int y1 = Math.Clamp((int)MathF.Ceiling((dipRect.Y + dipRect.H) * scale), y0 + 1, imgH);
        if (x1 <= x0 || y1 <= y0) return;

        for (int t = 0; t < thickness; t++)
        {
            int top = Math.Min(y1 - 1, y0 + t);
            int bot = Math.Max(y0, y1 - 1 - t);
            for (int x = x0; x < x1; x++)
            {
                Plot(rgba, imgW, x, top, r, g, b);
                Plot(rgba, imgW, x, bot, r, g, b);
            }
            int left = Math.Min(x1 - 1, x0 + t);
            int right = Math.Max(x0, x1 - 1 - t);
            for (int y = y0; y < y1; y++)
            {
                Plot(rgba, imgW, left, y, r, g, b);
                Plot(rgba, imgW, right, y, r, g, b);
            }
        }
    }

    private static void Plot(byte[] rgba, int imgW, int x, int y, byte r, byte g, byte b)
    {
        int o = (y * imgW + x) * 4;
        rgba[o] = r;
        rgba[o + 1] = g;
        rgba[o + 2] = b;
        rgba[o + 3] = 255;
    }

    private static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        stream.Write(lenBytes);
        stream.Write(type);
        stream.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
            crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
