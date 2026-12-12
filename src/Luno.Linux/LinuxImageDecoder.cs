// Images on Linux. The desktop has no one image decoder, as Windows (WIC)
// and macOS (ImageIO) have: PNG decodes by Luno's own decoder, from the base
// class library's zlib, and is always there; the other formats come from the
// desktop's gdk-pixbuf where it is installed.

using System;
using System.IO;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>Decodes images into premultiplied RGBA8888 pixels: PNG always,
/// and what gdk-pixbuf has loaders for (JPEG, WebP, GIF, BMP, ICO, TIFF).</summary>
internal sealed unsafe class LinuxImageDecoder : IImageDecoder
{
    public DecodedImage Decode(ReadOnlySpan<byte> bytes)
    {
        if (PngDecoder.IsPng(bytes))
        {
            return PngDecoder.Decode(bytes);
        }
        return GdkPixbuf.Decode(bytes);
    }

    public DecodedImage DecodeFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("Image file not found.", path);
        }
        return Decode(File.ReadAllBytes(path));
    }
}
