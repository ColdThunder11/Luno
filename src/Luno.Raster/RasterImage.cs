// Premultiplied BGRA pixel buffer for CPU rendering and direct presentation
// via ISurface.PresentPixels (Win32 SetDIBitsToDevice).

using Luno.Core;

namespace Luno.Raster;

/// <summary>A premultiplied BGRA8888 bitmap rendered on the CPU.</summary>
public sealed class RasterImage
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Stride { get; private set; }
    public byte[] Pixels { get; private set; }

    public RasterImage(int width, int height)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        Stride = Width * 4;
        Pixels = new byte[Stride * Height];
    }

    /// <summary>Resizes the buffer, reusing backing storage when large enough.</summary>
    public void Resize(int width, int height)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        Stride = Width * 4;
        int needed = Stride * Height;
        if (Pixels.Length < needed)
        {
            Pixels = new byte[needed];
        }
    }

    /// <summary>Returns a tightly packed premultiplied RGBA8888 copy of the image.</summary>
    public byte[] ToPremulRgba()
    {
        byte[] rgba = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        {
            int srcRow = y * Stride;
            int dstRow = y * Width * 4;
            for (int x = 0; x < Width; x++)
            {
                int s = srcRow + x * 4;
                int d = dstRow + x * 4;
                rgba[d] = Pixels[s + 2];
                rgba[d + 1] = Pixels[s + 1];
                rgba[d + 2] = Pixels[s];
                rgba[d + 3] = Pixels[s + 3];
            }
        }
        return rgba;
    }

    /// <summary>Returns straight (unpremultiplied) RGBA8888 pixels suitable for standard PNG viewers.</summary>
    public byte[] ToStraightRgba()
    {
        byte[] rgba = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        {
            int srcRow = y * Stride;
            int dstRow = y * Width * 4;
            for (int x = 0; x < Width; x++)
            {
                int s = srcRow + x * 4;
                int d = dstRow + x * 4;
                byte a = Pixels[s + 3];
                if (a == 0)
                {
                    continue;
                }
                if (a == 255)
                {
                    rgba[d] = Pixels[s + 2];
                    rgba[d + 1] = Pixels[s + 1];
                    rgba[d + 2] = Pixels[s];
                    rgba[d + 3] = 255;
                }
                else
                {
                    rgba[d] = (byte)Math.Min(255, (Pixels[s + 2] * 255 + a / 2) / a);
                    rgba[d + 1] = (byte)Math.Min(255, (Pixels[s + 1] * 255 + a / 2) / a);
                    rgba[d + 2] = (byte)Math.Min(255, (Pixels[s] * 255 + a / 2) / a);
                    rgba[d + 3] = a;
                }
            }
        }
        return rgba;
    }

    /// <summary>Saves the image as a standard 8-bit RGBA PNG file.</summary>
    public void SavePng(string path)
    {
        using FileStream fs = File.Create(path);
        WritePng(fs);
    }

    /// <summary>Writes the image as a standard 8-bit RGBA PNG stream.</summary>
    public void WritePng(Stream stream) => PngEncoder.WriteRgba(stream, Width, Height, ToStraightRgba());
}
