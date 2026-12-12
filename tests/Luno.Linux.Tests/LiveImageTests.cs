// The image decoder on a Linux host: what it asks the desktop's gdk-pixbuf
// for, against the pictures tools/gen/make_images.ps1 wrote and the one BMP
// these tests write themselves. PNG is Luno's own, and has its tests in
// PngTests, on every OS.

using System;
using System.IO;
using Luno.Linux;
using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

internal static class LiveImageTests
{
    private static byte[] Picture(string name)
    {
        using Stream? stream = typeof(LiveImageTests).Assembly.GetManifestResourceStream("Luno.Linux.Tests.Images." + name);
        Assert.NotNull(stream, $"the picture {name} ");
        using var copy = new MemoryStream();
        stream!.CopyTo(copy);
        return copy.ToArray();
    }

    private static (int Red, int Green, int Blue, int Alpha) Pixel(DecodedImage image, int x, int y)
    {
        int at = (y * image.Width + x) * 4;
        return (image.PremulRgba[at], image.PremulRgba[at + 1], image.PremulRgba[at + 2], image.PremulRgba[at + 3]);
    }

    /// <summary>Whether the pixel is the color, as near as <paramref name="tolerance"/>
    /// of a channel allows for what a format loses.</summary>
    private static void ExpectPixel((int Red, int Green, int Blue, int Alpha) expected, DecodedImage image, int x, int y, int tolerance, string what)
    {
        (int red, int green, int blue, int alpha) = Pixel(image, x, y);
        Assert.True(Math.Abs(expected.Red - red) <= tolerance && Math.Abs(expected.Green - green) <= tolerance
                && Math.Abs(expected.Blue - blue) <= tolerance && Math.Abs(expected.Alpha - alpha) <= tolerance,
            $"{what}: {red},{green},{blue},{alpha}, not {expected.Red},{expected.Green},{expected.Blue},{expected.Alpha} ");
    }

    /// <summary>The picture of four quadrants: red, green, blue and white,
    /// as <paramref name="tolerance"/> of a channel allows for what the
    /// format loses. Empty where the desktop's gdk-pixbuf has no loader for
    /// the format.</summary>
    private static DecodedImage Quadrants(string format, int tolerance)
    {
        var decoder = new LinuxImageDecoder();
        DecodedImage image = decoder.Decode(Picture("quadrants." + format));
        if (image.IsEmpty)
        {
            Console.WriteLine($"  skipped: this desktop's gdk-pixbuf has no {format.ToUpperInvariant()} loader");
            return image;
        }
        Assert.Equal(8, image.Width, $"the {format} picture's width ");
        Assert.Equal(8, image.Height, $"the {format} picture's height ");
        ExpectPixel((255, 0, 0, 255), image, 1, 1, tolerance, $"{format}: red ");
        ExpectPixel((0, 255, 0, 255), image, 6, 1, tolerance, $"{format}: green ");
        ExpectPixel((0, 0, 255, 255), image, 1, 6, tolerance, $"{format}: blue ");
        ExpectPixel((255, 255, 255, 255), image, 6, 6, tolerance, $"{format}: white ");
        return image;
    }

    /// <summary>Four pixels — red at half its opacity, green at none, blue at
    /// all, and a dark one — as a 32-bit BMP holds them: a color whole,
    /// whether or not it shows, and its opacity apart. The decoder is to
    /// multiply the one by the other.</summary>
    private static byte[] TranslucentBmp()
    {
        const int header = 14 + 108, size = header + 16;
        var bytes = new byte[size];
        void Put(int at, int value)
        {
            bytes[at] = (byte)value;
            bytes[at + 1] = (byte)(value >> 8);
            bytes[at + 2] = (byte)(value >> 16);
            bytes[at + 3] = (byte)(value >> 24);
        }

        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        Put(2, size);
        Put(10, header);
        // A BITMAPV4HEADER: four by one, 32 bits a pixel, as BI_BITFIELDS
        // says, the mask of each channel in the header.
        Put(14, 108);
        Put(18, 4);
        Put(22, 1);
        Put(26, 1);
        Put(28, 32);
        Put(30, 3);
        Put(34, 16);
        Put(54, 0x00FF0000);
        Put(58, 0x0000FF00);
        Put(62, 0x000000FF);
        Put(66, unchecked((int)0xFF000000));
        // Blue, green, red and alpha, as the masks read them.
        byte[] pixels = [0, 0, 255, 128, 0, 255, 0, 0, 255, 0, 0, 255, 30, 20, 10, 255];
        pixels.CopyTo(bytes, header);
        return bytes;
    }

    /// <summary>What the four translucent pixels must come to.</summary>
    private static void ExpectTranslucent(DecodedImage image, string what)
    {
        Assert.Equal(4, image.Width, $"{what}: the width ");
        Assert.Equal(1, image.Height, $"{what}: the height ");
        // Red at half its opacity is half of itself: the pixels are premultiplied.
        ExpectPixel((128, 0, 0, 128), image, 0, 0, 2, $"{what}: red at half opacity ");
        ExpectPixel((0, 0, 0, 0), image, 1, 0, 0, $"{what}: green at none ");
        ExpectPixel((0, 0, 255, 255), image, 2, 0, 0, $"{what}: blue at all ");
        ExpectPixel((10, 20, 30, 255), image, 3, 0, 0, $"{what}: a dark one at all ");
    }

    internal static void Run()
    {
        Test.Run("[linux] LinuxImageDecoder decodes a BMP through gdk-pixbuf, pixel for pixel", () =>
        {
            Assert.False(Quadrants("bmp", 0).IsEmpty, "every gdk-pixbuf reads BMPs ");
        });

        Test.Run("[linux] LinuxImageDecoder decodes GIF and TIFF through gdk-pixbuf where the desktop has their loaders", () =>
        {
            Quadrants("gif", 16);
            Quadrants("tif", 0);
        });

        Test.Run("[linux] LinuxImageDecoder decodes a JPEG through gdk-pixbuf, as well as the format keeps it", () =>
        {
            Quadrants("jpg", 48);
        });

        Test.Run("[linux] LinuxImageDecoder premultiplies a BMP's translucent pixels", () =>
        {
            DecodedImage image = new LinuxImageDecoder().Decode(TranslucentBmp());
            Assert.False(image.IsEmpty, "a 32-bit BMP ");
            ExpectTranslucent(image, "the BMP");
        });

        Test.Run("[linux] LinuxImageDecoder takes a TIFF's translucent pixels as libtiff premultiplied them, and does not premultiply them twice", () =>
        {
            DecodedImage alpha = new LinuxImageDecoder().Decode(Picture("alpha.tif"));
            if (alpha.IsEmpty)
            {
                Console.WriteLine("  skipped: this desktop's gdk-pixbuf has no TIFF loader");
                return;
            }
            ExpectTranslucent(alpha, "the TIFF");
        });

        Test.Run("[linux] LinuxImageDecoder gives nothing for what no one can read", () =>
        {
            var decoder = new LinuxImageDecoder();
            Assert.True(decoder.Decode([]).IsEmpty, "nothing ");
            Assert.True(decoder.Decode([1, 2, 3, 4, 5, 6, 7, 8]).IsEmpty, "what is no image ");
            Assert.True(decoder.Decode(Picture("quadrants.jpg")[..40]).IsEmpty, "the head of a JPEG ");

            string path = Path.Join(Path.GetTempPath(), "luno-quadrants-" + Environment.ProcessId + ".bmp");
            try
            {
                File.WriteAllBytes(path, Picture("quadrants.bmp"));
                DecodedImage fromFile = decoder.DecodeFile(path);
                Assert.False(fromFile.IsEmpty, "a file ");
                Assert.Equal(8, fromFile.Width);
                Assert.Throws<FileNotFoundException>(() => decoder.DecodeFile(path + ".missing"));
            }
            finally
            {
                File.Delete(path);
            }
        });
    }
}
