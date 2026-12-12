// Luno's PNG decoder: every color type, bit depth, scanline filter and Adam7
// interlace, against PNGs the tests write for it, and against what the test
// support's own encoder writes.

using System.Buffers.Binary;
using System.IO.Compression;
using Luno.Testing;

namespace Luno.Linux.Tests;

/// <summary>Writes PNGs of any color type, bit depth, filter and interlace,
/// for the decoder's tests. It does the least the format asks: one IDAT, one
/// filter for every scanline.</summary>
internal static class TestPngWriter
{
    private static readonly (int X, int Y, int Dx, int Dy)[] Passes =
        [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];

    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Encodes an image whose samples are <paramref name="samples"/>,
    /// row by row: width × height × channels of them, each within its depth.</summary>
    public static byte[] Encode(int width, int height, int channels, int depth, int colorType, int interlace, int filter,
        ReadOnlySpan<ushort> samples, ReadOnlySpan<byte> palette = default, ReadOnlySpan<byte> transparency = default)
    {
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
        header[8] = (byte)depth;
        header[9] = (byte)colorType;
        header[12] = (byte)interlace;
        Chunk(png, "IHDR", header);
        if (!palette.IsEmpty)
        {
            Chunk(png, "PLTE", palette);
        }
        if (!transparency.IsEmpty)
        {
            Chunk(png, "tRNS", transparency);
        }

        // The scanlines of the image, or of each of Adam7's passes, each behind its filter byte.
        int bits = channels * depth;
        using var raw = new MemoryStream();
        int passes = interlace == 0 ? 1 : 7;
        for (int pass = 0; pass < passes; pass++)
        {
            (int x0, int y0, int dx, int dy) = interlace == 0 ? (0, 0, 1, 1) : Passes[pass];
            int passWidth = (width - x0 + dx - 1) / dx, passHeight = (height - y0 + dy - 1) / dy;
            if (passWidth == 0 || passHeight == 0)
            {
                continue;
            }
            int stride = (passWidth * bits + 7) / 8;
            int unit = Math.Max(1, bits / 8);
            var above = new byte[stride];
            var row = new byte[stride];
            for (int line = 0; line < passHeight; line++)
            {
                Pack(samples, width, x0, y0 + line * dy, dx, passWidth, channels, depth, row);
                raw.WriteByte((byte)filter);
                for (int i = 0; i < stride; i++)
                {
                    int left = i >= unit ? row[i - unit] : 0, up = above[i], corner = i >= unit ? above[i - unit] : 0;
                    int predicted = filter switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) >> 1,
                        _ => Paeth(left, up, corner),
                    };
                    raw.WriteByte((byte)(row[i] - predicted));
                }
                (above, row) = (row, above);
            }
        }
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(zlib);
        }
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void Pack(ReadOnlySpan<ushort> samples, int width, int x0, int y, int dx, int count, int channels, int depth, Span<byte> row)
    {
        row.Clear();
        for (int i = 0; i < count; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                int value = samples[(y * width + x0 + i * dx) * channels + c];
                int index = i * channels + c;
                if (depth == 8)
                {
                    row[index] = (byte)value;
                }
                else if (depth == 16)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(row[(index * 2)..], (ushort)value);
                }
                else
                {
                    int bit = index * depth;
                    row[bit >> 3] |= (byte)(value << (8 - depth - (bit & 7)));
                }
            }
        }
    }

    private static void Chunk(Stream png, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        png.Write(length);
        png.Write(System.Text.Encoding.ASCII.GetBytes(type));
        png.Write(data);
        uint crc = 0xffffffff;
        foreach (byte b in System.Text.Encoding.ASCII.GetBytes(type))
        {
            crc = CrcTable[(crc ^ b) & 0xff] ^ (crc >> 8);
        }
        foreach (byte b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xff] ^ (crc >> 8);
        }
        Span<byte> checksum = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(checksum, crc ^ 0xffffffff);
        png.Write(checksum);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xedb88320u ^ (c >> 8) : c >> 8;
            }
            table[n] = c;
        }
        return table;
    }
}
