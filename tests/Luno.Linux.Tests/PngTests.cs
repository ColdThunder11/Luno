// Luno's PNG decoder: every color type, bit depth, scanline filter and Adam7
// interlace, against PNGs the tests write for it with TestPngWriter, and
// against what the test support's own encoder writes.

using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

internal static class PngTests
{
    internal static void Run()
    {
        Test.Run("PngDecoder decodes what PngEncoder writes, pixel for pixel", () =>
        {
            var random = new Random(2026);
            const int width = 37, height = 23;
            var rgba = new byte[width * height * 4];
            for (int i = 0; i < rgba.Length; i++)
            {
                rgba[i] = (byte)random.Next(256);
            }
            // PngEncoder writes straight RGBA, and its pixels are all opaque below.
            for (int i = 3; i < rgba.Length; i += 4)
            {
                rgba[i] = 255;
            }
            DecodedImage image = PngDecoder.Decode(PngEncoder.EncodeRgba(width, height, rgba));
            Assert.Equal(width, image.Width, "width ");
            Assert.Equal(height, image.Height, "height ");
            Assert.EqualBytes(rgba, image.PremulRgba, "opaque pixels keep their colors ");
        });

        Test.Run("PngDecoder decodes every color type and bit depth, in every scanline filter", () =>
        {
            const int width = 13, height = 7;
            // Each case: color type, bits a sample, and the samples' range.
            (int ColorType, int Depth)[] formats =
            [
                (0, 1), (0, 2), (0, 4), (0, 8), (0, 16),
                (2, 8), (2, 16),
                (3, 1), (3, 2), (3, 4), (3, 8),
                (4, 8), (4, 16),
                (6, 8), (6, 16),
            ];
            var random = new Random(7);
            foreach ((int colorType, int depth) in formats)
            {
                for (int filter = 0; filter <= 4; filter++)
                {
                    int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
                    int ceiling = 1 << depth;
                    var samples = new ushort[width * height * channels];
                    for (int i = 0; i < samples.Length; i++)
                    {
                        samples[i] = (ushort)random.Next(ceiling);
                    }
                    byte[] palette = colorType == 3 ? Palette(ceiling) : [];
                    byte[] transparency = colorType switch
                    {
                        0 => Transparency([samples[width * channels]], depth),
                        2 => Transparency([samples[0], samples[1], samples[2]], depth),
                        3 => [0, 255, 128],
                        _ => [],
                    };
                    byte[] png = TestPngWriter.Encode(width, height, channels, depth, colorType, interlace: 0, filter, samples, palette, transparency);
                    byte[] want = Expected(samples, width, height, channels, depth, colorType, palette, transparency);
                    DecodedImage image = PngDecoder.Decode(png);
                    Assert.EqualBytes(want, image.PremulRgba, $"color type {colorType}, {depth} bits, filter {filter} ");
                }
            }
        });

        Test.Run("PngDecoder decodes Adam7 interlaced images", () =>
        {
            const int width = 21, height = 17;
            var random = new Random(11);
            (int ColorType, int Depth)[] formats = [(2, 8), (6, 8), (0, 4), (3, 8), (2, 16)];
            foreach ((int colorType, int depth) in formats)
            {
                int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, _ => 4 };
                var samples = new ushort[width * height * channels];
                for (int i = 0; i < samples.Length; i++)
                {
                    samples[i] = (ushort)random.Next(1 << depth);
                }
                byte[] palette = colorType == 3 ? Palette(256) : [];
                foreach (int interlace in new[] { 0, 1 })
                {
                    byte[] png = TestPngWriter.Encode(width, height, channels, depth, colorType, interlace, filter: 4, samples, palette);
                    byte[] want = Expected(samples, width, height, channels, depth, colorType, palette, []);
                    DecodedImage image = PngDecoder.Decode(png);
                    Assert.EqualBytes(want, image.PremulRgba, $"color type {colorType}, interlace {interlace} ");
                }
            }
        });

        Test.Run("PngDecoder premultiplies the colors of transparent pixels", () =>
        {
            // Two RGBA pixels: an opaque one, and one of half alpha.
            ushort[] samples = [255, 64, 32, 255, 255, 64, 32, 128];
            DecodedImage image = PngDecoder.Decode(TestPngWriter.Encode(2, 1, 4, 8, 6, 0, 0, samples));
            Assert.EqualBytes([255, 64, 32, 255], image.PremulRgba.AsSpan(0, 4), "opaque pixel ");
            Assert.EqualBytes([(255 * 128 + 127) / 255, (64 * 128 + 127) / 255, (32 * 128 + 127) / 255, 128], image.PremulRgba.AsSpan(4, 4), "half alpha pixel ");
        });

        Test.Run("PngDecoder tells PNGs from other bytes, and refuses what it cannot read", () =>
        {
            Assert.True(PngDecoder.IsPng([137, 80, 78, 71, 13, 10, 26, 10, 0]), "PNG signature ");
            Assert.False(PngDecoder.IsPng([255, 216, 255, 224, 0, 0, 0, 0]), "JPEG signature ");
            Assert.False(PngDecoder.IsPng([1, 2]), "too short ");

            Assert.Throws<InvalidDataException>(() => PngDecoder.Decode([255, 216, 255]), "not a PNG ");
            Assert.Throws<InvalidDataException>(() => PngDecoder.Decode([137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 0]), "no header ");
            ushort[] samples = new ushort[4 * 4 * 4];
            byte[] png = TestPngWriter.Encode(4, 4, 4, 8, 6, 0, 0, samples);
            Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(png[..^20]), "cut short ");
            // The interlace method is the header's last byte, at offset 28.
            byte[] unknownInterlace = TestPngWriter.Encode(4, 4, 4, 8, 6, 0, 0, samples);
            unknownInterlace[28] = 2;
            Assert.Throws<NotSupportedException>(() => PngDecoder.Decode(unknownInterlace), "an interlace method that is not Adam7's ");
        });
    }

    /// <summary>A palette of the first entries, as distinct colors.</summary>
    private static byte[] Palette(int entries)
    {
        var palette = new byte[entries * 3];
        for (int i = 0; i < entries; i++)
        {
            palette[i * 3] = (byte)(i * 7);
            palette[i * 3 + 1] = (byte)(255 - i * 3);
            palette[i * 3 + 2] = (byte)(i * 11 + 5);
        }
        return palette;
    }

    /// <summary>A tRNS chunk for a grayscale or an RGB image: the samples of
    /// its transparent pixel, each in the image's own depth.</summary>
    private static byte[] Transparency(ReadOnlySpan<ushort> samples, int depth)
    {
        var chunk = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            chunk[i * 2] = (byte)(samples[i] >> 8);
            chunk[i * 2 + 1] = (byte)samples[i];
        }
        return chunk;
    }

    /// <summary>What an image's samples decode to, figured out here: straight
    /// RGBA by the format's rules, then premultiplied.</summary>
    private static byte[] Expected(ReadOnlySpan<ushort> samples, int width, int height, int channels, int depth, int colorType,
        ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            (int r, int g, int b, int a) = colorType switch
            {
                0 => Gray(samples[i], transparency, depth),
                2 => Rgb(samples[(i * 3)..], transparency, depth),
                3 => Indexed(samples[i], palette, transparency),
                4 => (Scale(samples[i * 2], depth), Scale(samples[i * 2], depth), Scale(samples[i * 2], depth), Scale(samples[i * 2 + 1], depth)),
                _ => (Scale(samples[i * 4], depth), Scale(samples[i * 4 + 1], depth), Scale(samples[i * 4 + 2], depth), Scale(samples[i * 4 + 3], depth)),
            };
            rgba[i * 4] = (byte)((r * a + 127) / 255);
            rgba[i * 4 + 1] = (byte)((g * a + 127) / 255);
            rgba[i * 4 + 2] = (byte)((b * a + 127) / 255);
            rgba[i * 4 + 3] = (byte)a;
        }
        return rgba;
    }

    private static int Scale(int sample, int depth) => depth switch
    {
        16 => sample >> 8,
        8 => sample,
        _ => sample * 255 / ((1 << depth) - 1),
    };

    private static (int, int, int, int) Gray(int sample, ReadOnlySpan<byte> transparency, int depth)
    {
        bool clear = transparency.Length >= 2 && sample == System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(transparency);
        return clear ? (0, 0, 0, 0) : (Scale(sample, depth), Scale(sample, depth), Scale(sample, depth), 255);
    }

    private static (int, int, int, int) Rgb(ReadOnlySpan<ushort> samples, ReadOnlySpan<byte> transparency, int depth)
    {
        bool clear = false;
        if (transparency.Length >= 6)
        {
            clear = samples[0] == System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(transparency)
                && samples[1] == System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(transparency[2..])
                && samples[2] == System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(transparency[4..]);
        }
        return clear ? (0, 0, 0, 0) : (Scale(samples[0], depth), Scale(samples[1], depth), Scale(samples[2], depth), 255);
    }

    private static (int, int, int, int) Indexed(int entry, ReadOnlySpan<byte> palette, ReadOnlySpan<byte> transparency)
    {
        if (entry * 3 + 2 >= palette.Length)
        {
            return (0, 0, 0, 0);
        }
        int alpha = entry < transparency.Length ? transparency[entry] : 255;
        return alpha == 0 ? (0, 0, 0, 0) : (palette[entry * 3], palette[entry * 3 + 1], palette[entry * 3 + 2], alpha);
    }
}
