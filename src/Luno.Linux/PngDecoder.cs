// PNG decoding without a library: the format's chunks and scanline filters,
// over the base class library's zlib (System.IO.Compression.ZLibStream).
// Linux has no one image decoder of its own, as Windows (WIC) and macOS
// (ImageIO) have: PNG, which Luno's own images are, decodes here; the other
// formats come from the desktop's gdk-pixbuf where it is installed.

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>Decodes PNG images of every bit depth, color type and interlace
/// into premultiplied RGBA8888 pixels.</summary>
internal static unsafe class PngDecoder
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Adam7's passes: where each starts, and how its pixels are spaced.</summary>
    private static readonly (int X, int Y, int Dx, int Dy)[] Passes =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    /// <summary>Whether bytes are a PNG image.</summary>
    internal static bool IsPng(ReadOnlySpan<byte> bytes) => bytes.Length >= 8 && bytes[..8].SequenceEqual(Signature);

    /// <summary>Decodes a PNG image into premultiplied RGBA8888 pixels.</summary>
    internal static DecodedImage Decode(ReadOnlySpan<byte> png)
    {
        if (!IsPng(png))
        {
            throw new InvalidDataException("The bytes do not start with a PNG signature.");
        }
        int width = 0, height = 0, depth = 0, colorType = -1, interlace = 0;
        ReadOnlySpan<byte> palette = default, transparency = default;
        using var compressed = new MemoryStream();
        bool ended = false;

        int at = 8;
        while (at + 12 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png[at..]);
            if (length < 0 || length > png.Length - at - 12)
            {
                throw new InvalidDataException("A PNG chunk runs past the end of the image.");
            }
            uint type = BinaryPrimitives.ReadUInt32BigEndian(png[(at + 4)..]);
            ReadOnlySpan<byte> data = png.Slice(at + 8, length);
            at += length + 12; // the chunk's checksum follows its data
            switch (type)
            {
                case 0x49484452: // IHDR
                    if (length != 13)
                    {
                        throw new InvalidDataException("A PNG header is not 13 bytes.");
                    }
                    width = BinaryPrimitives.ReadInt32BigEndian(data);
                    height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                    depth = data[8];
                    colorType = data[9];
                    interlace = data[12];
                    break;
                case 0x504C5445: // PLTE
                    palette = data;
                    break;
                case 0x74524E53: // tRNS
                    transparency = data;
                    break;
                case 0x49444154: // IDAT
                    compressed.Write(data);
                    break;
                case 0x49454E44: // IEND
                    ended = true;
                    break;
            }
            if (ended)
            {
                break;
            }
        }
        if (width <= 0 || height <= 0 || colorType < 0 || !ended)
        {
            throw new InvalidDataException("The PNG has no complete header and image data.");
        }
        if (interlace > 1)
        {
            throw new NotSupportedException($"PNG interlace method {interlace} is not Adam7's.");
        }
        if (width > 65535 || height > 65535 || (long)width * height * 4 > int.MaxValue)
        {
            throw new NotSupportedException($"The PNG's {width}x{height} pixels are too many.");
        }
        int channels = colorType switch
        {
            0 => 1, // grayscale
            2 => 3, // RGB
            3 => 1, // palette
            4 => 2, // grayscale and alpha
            6 => 4, // RGBA
            _ => throw new NotSupportedException($"PNG color type {colorType} is not one of the format's."),
        };
        if (depth is not (1 or 2 or 4 or 8 or 16)
            || (colorType == 3 && depth == 16)
            || (colorType != 3 && colorType != 0 && depth < 8))
        {
            throw new NotSupportedException($"PNG color type {colorType} does not come at {depth} bits a sample.");
        }
        if (colorType == 3 && palette.Length < 3)
        {
            throw new InvalidDataException("A palette PNG has no palette.");
        }

        // Each scanline starts with its filter byte. The passes of an
        // interlaced image are images of their own, and share no rows.
        int bits = channels * depth;
        int passes = interlace == 0 ? 1 : 7;
        long size = 0;
        for (int pass = 0; pass < passes; pass++)
        {
            (int passWidth, int passHeight) = PassSize(width, height, interlace, pass);
            size += (long)passHeight * (1 + ((long)passWidth * bits + 7) / 8);
        }
        var raw = new byte[size];
        compressed.Position = 0;
        using (var zlib = new ZLibStream(compressed, CompressionMode.Decompress, leaveOpen: true))
        {
            int total = 0;
            while (total < raw.Length)
            {
                int read = zlib.Read(raw, total, raw.Length - total);
                if (read == 0)
                {
                    break;
                }
                total += read;
            }
            if (total < raw.Length)
            {
                throw new InvalidDataException("The PNG's image data ends before its last scanline.");
            }
        }

        var rgba = new byte[width * height * 4];
        int next = 0;
        int unit = Math.Max(1, bits / 8); // what the filters take as one pixel
        for (int pass = 0; pass < passes; pass++)
        {
            (int passWidth, int passHeight) = PassSize(width, height, interlace, pass);
            if (passWidth == 0 || passHeight == 0)
            {
                continue;
            }
            int stride = (int)(((long)passWidth * bits + 7) / 8);
            (int x0, int y0, int dx, int dy) = interlace == 0 ? (0, 0, 1, 1) : Passes[pass];
            var above = new byte[stride]; // zeros over a pass's first scanline
            var row = new byte[stride];
            for (int line = 0; line < passHeight; line++)
            {
                Unfilter(raw[next++], raw.AsSpan(next, stride), above, row, unit);
                next += stride;
                Place(rgba, width, x0, y0 + line * dy, dx, row, passWidth, channels, colorType, depth, palette, transparency);
                (above, row) = (row, above);
            }
        }
        return new DecodedImage(width, height, rgba);
    }

    /// <summary>The size of a pass's image: the whole image for one that is
    /// not interlaced, and the pixels of one of Adam7's passes otherwise.</summary>
    private static (int Width, int Height) PassSize(int width, int height, int interlace, int pass)
    {
        if (interlace == 0)
        {
            return (width, height);
        }
        (int x0, int y0, int dx, int dy) = Passes[pass];
        return ((width - x0 + dx - 1) / dx, (height - y0 + dy - 1) / dy);
    }

    /// <summary>Undoes a scanline's filter: a is the pixel to the left, b the
    /// one above, and c the one above left, each 0 where there is none.</summary>
    private static void Unfilter(byte filter, ReadOnlySpan<byte> source, ReadOnlySpan<byte> above, Span<byte> row, int unit)
    {
        switch (filter)
        {
            case 0: // None
                source.CopyTo(row);
                break;
            case 1: // Sub
                for (int i = 0; i < source.Length; i++)
                {
                    row[i] = (byte)(source[i] + (i >= unit ? row[i - unit] : 0));
                }
                break;
            case 2: // Up
                for (int i = 0; i < source.Length; i++)
                {
                    row[i] = (byte)(source[i] + above[i]);
                }
                break;
            case 3: // Average
                for (int i = 0; i < source.Length; i++)
                {
                    row[i] = (byte)(source[i] + (((i >= unit ? row[i - unit] : 0) + above[i]) >> 1));
                }
                break;
            case 4: // Paeth
                for (int i = 0; i < source.Length; i++)
                {
                    int a = i >= unit ? row[i - unit] : 0;
                    int b = above[i];
                    int c = i >= unit ? above[i - unit] : 0;
                    int pa = Math.Abs(b - c), pb = Math.Abs(a - c), pc = Math.Abs(a + b - 2 * c);
                    byte nearest = pa <= pb && pa <= pc ? (byte)a : pb <= pc ? (byte)b : (byte)c;
                    row[i] = (byte)(source[i] + nearest);
                }
                break;
            default:
                throw new InvalidDataException($"The PNG's scanline filter {filter} is not one of the format's.");
        }
    }

    /// <summary>Puts a scanline's pixels where they belong in the image: every
    /// dx-th pixel of the line dy-th rows apart, from (x0, y).</summary>
    private static void Place(byte[] rgba, int width, int x0, int y, int dx, ReadOnlySpan<byte> row, int count,
        int channels, int colorType, int depth, ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency)
    {
        fixed (byte* target = rgba)
        {
            byte* at = target + ((long)y * width + x0) * 4;
            int step = dx * 4;
            for (int i = 0; i < count; i++, at += step)
            {
                (byte r, byte g, byte b, byte a) = Pixel(row, i * channels, colorType, depth, palette, transparency);
                if (a != 255)
                {
                    // The pixels are premultiplied: a color is as much of itself as its alpha leaves.
                    r = (byte)((r * a + 127) / 255);
                    g = (byte)((g * a + 127) / 255);
                    b = (byte)((b * a + 127) / 255);
                }
                at[0] = r;
                at[1] = g;
                at[2] = b;
                at[3] = a;
            }
        }
    }

    /// <summary>A pixel of a scanline, from its first sample, as straight RGBA,
    /// with the format's transparency (tRNS) applied.</summary>
    private static (byte R, byte G, byte B, byte A) Pixel(ReadOnlySpan<byte> row, int at,
        int colorType, int depth, ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency)
    {
        switch (colorType)
        {
            case 0: // Grayscale: a tRNS chunk names the gray that is transparent, in the image's own depth.
            {
                int gray = Sample(row, at, depth);
                bool clear = transparency.Length >= 2 && gray == BinaryPrimitives.ReadUInt16BigEndian(transparency);
                return clear ? default : (Scale(gray, depth), Scale(gray, depth), Scale(gray, depth), (byte)255);
            }
            case 2: // RGB: a tRNS chunk names the color that is transparent.
            {
                int red = Sample(row, at, depth), green = Sample(row, at + 1, depth), blue = Sample(row, at + 2, depth);
                bool clear = transparency.Length >= 6
                    && red == BinaryPrimitives.ReadUInt16BigEndian(transparency)
                    && green == BinaryPrimitives.ReadUInt16BigEndian(transparency[2..])
                    && blue == BinaryPrimitives.ReadUInt16BigEndian(transparency[4..]);
                return clear ? default : (Scale(red, depth), Scale(green, depth), Scale(blue, depth), (byte)255);
            }
            case 3: // Palette: a tRNS chunk has an alpha for each entry it covers.
            {
                int entry = Sample(row, at, depth);
                if ((long)entry * 3 + 2 >= palette.Length)
                {
                    return default;
                }
                byte alpha = entry < transparency.Length ? transparency[entry] : (byte)255;
                return alpha == 0 ? default : (palette[entry * 3], palette[entry * 3 + 1], palette[entry * 3 + 2], alpha);
            }
            case 4: // Grayscale and alpha
            {
                byte alpha = Scale(Sample(row, at + 1, depth), depth);
                byte gray = Scale(Sample(row, at, depth), depth);
                return (gray, gray, gray, alpha);
            }
            default: // RGBA
            {
                return (Scale(Sample(row, at, depth), depth), Scale(Sample(row, at + 1, depth), depth),
                    Scale(Sample(row, at + 2, depth), depth), Scale(Sample(row, at + 3, depth), depth));
            }
        }
    }

    /// <summary>The sample at an index in its scanline's samples: 1, 2 and 4
    /// bits pack into bytes from the high end.</summary>
    private static int Sample(ReadOnlySpan<byte> row, int index, int depth)
    {
        return depth switch
        {
            8 => row[index],
            16 => BinaryPrimitives.ReadUInt16BigEndian(row[(index * 2)..]),
            _ => (row[index * depth >> 3] >> (8 - depth - (index * depth & 7))) & ((1 << depth) - 1),
        };
    }

    /// <summary>A sample as 8 bits: the high half of a 16-bit one, and the
    /// share of white a narrower one is.</summary>
    private static byte Scale(int sample, int depth)
    {
        return depth switch
        {
            16 => (byte)(sample >> 8),
            8 => (byte)sample,
            _ => (byte)(sample * 255 / ((1 << depth) - 1)),
        };
    }
}
