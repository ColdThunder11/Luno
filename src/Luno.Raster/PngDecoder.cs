// Zero-dependency, NativeAOT-compatible PNG decoder using System.IO.Compression.ZLibStream.
// Supports 8-bit non-interlaced Grayscale (0), RGB (2), Indexed/PLTE (3), Gray+Alpha (4), and RGBA (6).

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Luno.Raster;

public static class PngDecoder
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    public static Scene.Image DecodeFile(string path) => Decode(File.ReadAllBytes(path));

    /// <summary>Decodes a PNG byte buffer into a <see cref="Scene.Image"/> (premultiplied RGBA).</summary>
    public static Scene.Image Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(Signature))
        {
            throw new InvalidDataException("Invalid PNG signature.");
        }

        int width = 0, height = 0;
        byte bitDepth = 0, colorType = 0, interlace = 0;
        byte[]? palette = null;
        byte[]? trns = null;
        using var idat = new MemoryStream();

        int pos = 8;
        while (pos + 12 <= png.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.Slice(pos, 4));
            uint type = BinaryPrimitives.ReadUInt32BigEndian(png.Slice(pos + 4, 4));
            pos += 8;
            if (length < 0 || pos + length + 4 > png.Length)
            {
                throw new InvalidDataException("Truncated PNG chunk.");
            }
            ReadOnlySpan<byte> data = png.Slice(pos, length);
            pos += length + 4; // skip CRC

            switch (type)
            {
                case 0x49484452: // IHDR
                    if (length < 13) throw new InvalidDataException("Invalid IHDR.");
                    width = BinaryPrimitives.ReadInt32BigEndian(data[..4]);
                    height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(4, 4));
                    bitDepth = data[8];
                    colorType = data[9];
                    interlace = data[12];
                    break;
                case 0x504C5445: // PLTE
                    palette = data.ToArray();
                    break;
                case 0x74524E53: // tRNS
                    trns = data.ToArray();
                    break;
                case 0x49444154: // IDAT
                    idat.Write(data);
                    break;
                case 0x49454E44: // IEND
                    goto DoneChunks;
            }
        }

    DoneChunks:
        if (width <= 0 || height <= 0) throw new InvalidDataException("Missing or invalid PNG IHDR.");
        if (bitDepth != 8) throw new NotSupportedException($"PNG bit depth {bitDepth} is not supported (only 8-bit).");
        if (interlace != 0) throw new NotSupportedException("Interlaced PNG is not supported.");

        int bpp = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            6 => 4,
            _ => throw new NotSupportedException($"PNG color type {colorType} is not supported."),
        };

        int scanlineBytes = width * bpp;
        byte[] raw = new byte[height * (scanlineBytes + 1)];
        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true))
        {
            int total = 0;
            while (total < raw.Length)
            {
                int n = zlib.Read(raw, total, raw.Length - total);
                if (n == 0) break;
                total += n;
            }
            if (total < raw.Length) throw new InvalidDataException("Unexpected end of PNG IDAT stream.");
        }

        byte[] prevRow = new byte[scanlineBytes];
        byte[] curRow = new byte[scanlineBytes];
        byte[] rgba = new byte[width * height * 4];

        for (int y = 0; y < height; y++)
        {
            int srcOff = y * (scanlineBytes + 1);
            byte filter = raw[srcOff];
            ReadOnlySpan<byte> filtered = raw.AsSpan(srcOff + 1, scanlineBytes);
            Unfilter(filter, filtered, prevRow, curRow, bpp);

            int dstRow = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                byte r, g, b, a;
                switch (colorType)
                {
                    case 0: // Gray
                        r = g = b = curRow[x];
                        a = 255;
                        break;
                    case 2: // RGB
                        r = curRow[x * 3];
                        g = curRow[x * 3 + 1];
                        b = curRow[x * 3 + 2];
                        a = 255;
                        break;
                    case 3: // Indexed
                        int idx = curRow[x];
                        if (palette is not null && idx * 3 + 2 < palette.Length)
                        {
                            r = palette[idx * 3];
                            g = palette[idx * 3 + 1];
                            b = palette[idx * 3 + 2];
                        }
                        else
                        {
                            r = g = b = 0;
                        }
                        a = trns is not null && idx < trns.Length ? trns[idx] : (byte)255;
                        break;
                    case 4: // Gray + Alpha
                        r = g = b = curRow[x * 2];
                        a = curRow[x * 2 + 1];
                        break;
                    default: // RGBA (6)
                        r = curRow[x * 4];
                        g = curRow[x * 4 + 1];
                        b = curRow[x * 4 + 2];
                        a = curRow[x * 4 + 3];
                        break;
                }

                int d = dstRow + x * 4;
                rgba[d] = r;
                rgba[d + 1] = g;
                rgba[d + 2] = b;
                rgba[d + 3] = a;
            }

            (prevRow, curRow) = (curRow, prevRow);
        }

        return Scene.Scene.NewImageRGBA(width, height, rgba);
    }

    private static void Unfilter(byte filter, ReadOnlySpan<byte> src, ReadOnlySpan<byte> prev, Span<byte> dst, int bpp)
    {
        for (int i = 0; i < src.Length; i++)
        {
            byte a = i >= bpp ? dst[i - bpp] : (byte)0;
            byte b = prev[i];
            byte c = i >= bpp ? prev[i - bpp] : (byte)0;

            dst[i] = filter switch
            {
                0 => src[i],
                1 => (byte)(src[i] + a),
                2 => (byte)(src[i] + b),
                3 => (byte)(src[i] + ((a + b) >> 1)),
                4 => (byte)(src[i] + Paeth(a, b, c)),
                _ => throw new InvalidDataException($"Unknown PNG filter {filter}."),
            };
        }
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
}
