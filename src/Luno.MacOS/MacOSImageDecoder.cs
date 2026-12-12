// Zero-dependency native macOS image decoder via ImageIO + CoreGraphics.
// Decodes PNG, JPEG, WebP, GIF, BMP, TIFF, ICO, and HEIF/HEIC into premultiplied RGBA8888.

using System;
using System.IO;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed unsafe class MacOSImageDecoder : IImageDecoder
{
    private const uint CGBitmapByteOrder32Big = 4u << 12;
    private const uint CGImageAlphaPremultipliedLast = 1u;

    public DecodedImage DecodeFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("Image file not found.", path);
        }
        return Decode(File.ReadAllBytes(path));
    }

    public DecodedImage Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            throw new InvalidDataException("Image data is empty.");
        }
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("MacOSImageDecoder requires macOS.");
        }

        ObjC.EnsureLoaded();
        if (!ObjC.HasImageIO) throw new PlatformNotSupportedException("ImageIO decoding is unavailable.");
        nint cfData = 0;
        nint source = 0;
        nint cgImage = 0;
        nint cs = 0;
        nint ctx = 0;

        try
        {
            fixed (byte* ptr = bytes)
            {
                cfData = ObjC.CFDataCreate(0, ptr, bytes.Length);
            }
            if (cfData == 0)
            {
                throw new InvalidDataException("CFDataCreate failed.");
            }

            source = ObjC.CGImageSourceCreateWithData(cfData, 0);
            if (source == 0)
            {
                throw new InvalidDataException("ImageIO could not recognize image format.");
            }

            cgImage = ObjC.CGImageSourceCreateImageAtIndex(source, 0, 0);
            if (cgImage == 0)
            {
                throw new InvalidDataException("ImageIO failed to decode image frame 0.");
            }

            int width = (int)ObjC.CGImageGetWidth(cgImage);
            int height = (int)ObjC.CGImageGetHeight(cgImage);
            if (width <= 0 || height <= 0 || width > 32768 || height > 32768)
            {
                throw new InvalidDataException($"ImageIO invalid image dimensions {width}x{height}.");
            }

            byte[] pixels = new byte[checked(width * height * 4)];
            cs = ObjC.CGColorSpaceCreateWithName(ObjC.KCGColorSpaceSRGB);
            fixed (byte* dst = pixels)
            {
                ctx = ObjC.CGBitmapContextCreate(
                    dst,
                    (nuint)width,
                    (nuint)height,
                    8,
                    (nuint)(width * 4),
                    cs,
                    CGBitmapByteOrder32Big | CGImageAlphaPremultipliedLast);
                if (ctx == 0)
                {
                    throw new InvalidOperationException("CGBitmapContextCreate failed.");
                }
                ObjC.CGContextDrawImage(ctx, new CGRect(0, 0, width, height), cgImage);
            }

            return new DecodedImage(width, height, pixels);
        }
        finally
        {
            if (ctx != 0) ObjC.CGContextRelease(ctx);
            if (cs != 0) ObjC.CGColorSpaceRelease(cs);
            if (cgImage != 0) ObjC.CGImageRelease(cgImage);
            if (source != 0) ObjC.CFRelease(source);
            if (cfData != 0) ObjC.CFRelease(cfData);
        }
    }
}
