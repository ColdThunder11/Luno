// Zero-dependency, NativeAOT-compatible 8-bit RGBA PNG encoder for test snapshots and decoder tests.

using System.Buffers.Binary;
using System.IO.Compression;

namespace Luno.Testing;

/// <summary>Encodes tightly packed 8-bit RGBA8888 pixels to PNG format (test/snapshot utility).</summary>
public static class PngEncoder
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] EncodeRgba(int width, int height, ReadOnlySpan<byte> rgba)
    {
        using var ms = new MemoryStream();
        WriteRgba(ms, width, height, rgba);
        return ms.ToArray();
    }

    public static void SaveRgba(string path, int width, int height, ReadOnlySpan<byte> rgba)
    {
        using FileStream fs = File.Create(path);
        WriteRgba(fs, width, height, rgba);
    }

    public static void WriteRgba(Stream output, int width, int height, ReadOnlySpan<byte> rgba)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (rgba.Length < width * height * 4)
        {
            throw new ArgumentException("RGBA buffer is smaller than width * height * 4.", nameof(rgba));
        }

        output.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // color type: RGBA
        ihdr[10] = 0; // compression: deflate
        ihdr[11] = 0; // filter: adaptive
        ihdr[12] = 0; // interlace: none
        WriteChunk(output, "IHDR"u8, ihdr);

        byte[] compressed;
        using (var compressedStream = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressedStream, CompressionLevel.Fastest, leaveOpen: true))
            {
                int rowBytes = width * 4;
                byte[] scanline = new byte[1 + rowBytes];
                scanline[0] = 0; // filter type: None
                for (int y = 0; y < height; y++)
                {
                    rgba.Slice(y * rowBytes, rowBytes).CopyTo(scanline.AsSpan(1));
                    zlib.Write(scanline, 0, scanline.Length);
                }
            }
            compressed = compressedStream.ToArray();
        }
        WriteChunk(output, "IDAT"u8, compressed);
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
        output.Write(header);
        output.Write(type);
        if (!data.IsEmpty)
        {
            output.Write(data);
        }

        uint crc = UpdateCrc(0xFFFFFFFFu, type);
        crc = UpdateCrc(crc, data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(header, crc);
        output.Write(header);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }
}
