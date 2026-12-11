// Ported from MyGo (MIT), internal/scene/surface.go.

using System.Threading;

namespace Luno.Scene;

/// <summary>
/// A Surface is a picture that a system decoder left where it decoded it,
/// a frame of video, which renderers sample where it is rather than upload
/// as RGBA (Image.Surface). The image showing it keeps W and H, and its
/// version changes with each frame; its Pixels, which the CPU renderer
/// draws and blurs read, come from its Restore, which converts the frame.
/// </summary>
public class Surface
{
    /// <summary>
    /// Format is how the pixels are laid out: SurfaceNV12's luma, then
    /// chroma at half the size both ways, Cb and Cr interleaved, which
    /// renderers convert to RGB with Matrix as they sample them; or
    /// SurfaceBGRA, opaque or premultiplied as Image's pixels are.
    /// </summary>
    public SurfaceFormat Format;

    /// <summary>NextNativeID's counter.</summary>
    static long _lastNativeID;

    /// <summary>
    /// NextNativeID returns a process-wide unique identifier for a Surface.Native
    /// shared texture, so all producers in an app (ui.Video engines, native.Texture,
    /// custom decoders) share one namespace in renderer caches.
    /// </summary>
    public static ulong NextNativeID() => (ulong)Interlocked.Increment(ref _lastNativeID);

    /// <summary>How a Surface's YCbCr converts to RGB (YUVMatrix).</summary>
    public YUVMatrix Matrix;

    /// <summary>
    /// Planes are the frame in memory, for renderers to upload: the luma
    /// and the chroma of NV12, or BGRA's one. Nil for a frame only on the
    /// GPU, as Native has it.
    /// </summary>
    public Plane[] Planes = new Plane[2];

    /// <summary>
    /// Native is the frame on the GPU, as the platform's renderer takes it:
    /// a CVPixelBufferRef on macOS, which Metal wraps as textures; on
    /// Windows the NT handle of a shared Direct3D 11 texture in BGRA with a
    /// keyed mutex, which Direct3D opens on its device once (NativeID) and
    /// acquires with key 0 around the frames reading it, as the producer
    /// does around writing it; in browsers the number of the video element
    /// playing it (media.AddElement), which WebGL uploads from. 0 for
    /// none. The producer keeps it valid
    /// while the image shows the surface; renderers keep what they made of
    /// it until the GPU read it.
    /// </summary>
    public nint Native;

    /// <summary>
    /// NativeID identifies Native's texture among all those the producers
    /// of an app ever share, which renderers open once: a handle's number
    /// may name another texture once closed.
    /// </summary>
    public ulong NativeID;

    /// <summary>
    /// RGBA converts the surface's planes in memory into premultiplied RGBA,
    /// 4×W×H bytes, into dst when it has room, as the shaders sample them:
    /// each pixel's chroma bilinear between the chroma samples around it
    /// (centered between luma's, as MPEG-1 and JPEG place them). It returns
    /// nil without planes.
    /// </summary>
    public byte[]? RGBA(byte[]? dst, int w, int h)
    {
        byte[]? pix0 = Planes[0].Pix;
        if (pix0 == null || w <= 0 || h <= 0)
        {
            return null;
        }
        int n = 4 * w * h;
        if (dst == null || dst.Length < n)
        {
            dst = new byte[n];
        }
        switch (Format)
        {
            case SurfaceFormat.SurfaceBGRA:
            {
                byte[] src = pix0;
                int stride = Planes[0].Stride;
                for (int y = 0; y < h; y++)
                {
                    int srcAt = y * stride, outAt = 4 * w * y;
                    for (int x = 0; x < 4 * w; x += 4)
                    {
                        dst[outAt + x + 0] = src[srcAt + x + 2];
                        dst[outAt + x + 1] = src[srcAt + x + 1];
                        dst[outAt + x + 2] = src[srcAt + x + 0];
                        dst[outAt + x + 3] = src[srcAt + x + 3];
                    }
                }
                break;
            }
            case SurfaceFormat.SurfaceNV12:
            {
                byte[] luma = pix0;
                int lumaStride = Planes[0].Stride;
                byte[] chroma = Planes[1].Pix!;
                int chromaStride = Planes[1].Stride;
                int cw = (w + 1) / 2, ch = (h + 1) / 2;
                float Chroma(int x, int y, int k)
                {
                    x = Math.Min(Math.Max(x, 0), cw - 1);
                    y = Math.Min(Math.Max(y, 0), ch - 1);
                    return chroma[y * chromaStride + 2 * x + k] / 255f;
                }
                for (int y = 0; y < h; y++)
                {
                    // The chroma sample's center is at (2i+1)/2 in luma pixels.
                    float fy = (y + 0.5f) / 2 - 0.5f;
                    int y0 = Floor(fy);
                    float ty = fy - y0;
                    for (int x = 0; x < w; x++)
                    {
                        float fx = (x + 0.5f) / 2 - 0.5f;
                        int x0 = Floor(fx);
                        float tx = fx - x0;
                        float cbA = Chroma(x0, y0, 0) * (1 - tx) + Chroma(x0 + 1, y0, 0) * tx;
                        float cbB = Chroma(x0, y0 + 1, 0) * (1 - tx) + Chroma(x0 + 1, y0 + 1, 0) * tx;
                        float cb = cbA * (1 - ty) + cbB * ty;
                        float crA = Chroma(x0, y0, 1) * (1 - tx) + Chroma(x0 + 1, y0, 1) * tx;
                        float crB = Chroma(x0, y0 + 1, 1) * (1 - tx) + Chroma(x0 + 1, y0 + 1, 1) * tx;
                        float cr = crA * (1 - ty) + crB * ty;
                        (float r, float g, float b) = Matrix.YUVToRGB(luma[y * lumaStride + x] / 255f, cb, cr);
                        int o = 4 * (w * y + x);
                        dst[o + 0] = To8(r);
                        dst[o + 1] = To8(g);
                        dst[o + 2] = To8(b);
                        dst[o + 3] = 255;
                    }
                }
                break;
            }
        }
        return dst;
    }

    /// <summary>floor of v, as Go's scene.floor.</summary>
    internal static int Floor(float v)
    {
        int i = (int)v;
        if (i > v)
        {
            i--;
        }
        return i;
    }

    internal static byte To8(float v) => (byte)(v * 255 + 0.5f);

    internal static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
}

/// <summary>SurfaceFormat is the pixel format of a Surface.</summary>
public enum SurfaceFormat : byte
{
    /// <summary>
    /// SurfaceNV12 is 8-bit YCbCr 4:2:0: a plane of luma, a byte a pixel,
    /// then a plane of chroma half as wide and high, Cb and Cr a byte each.
    /// </summary>
    SurfaceNV12 = 0,
    /// <summary>SurfaceBGRA is a plane of 8-bit blue, green, red and alpha.</summary>
    SurfaceBGRA = 1,
}

/// <summary>Plane is a plane of a Surface in memory: rows of Stride bytes.</summary>
public struct Plane
{
    public byte[]? Pix;
    public int Stride;
}

/// <summary>
/// YUVMatrix is how a Surface's YCbCr converts to RGB: the coefficients of
/// a standard, and whether the samples take their full range or the
/// limited (video) range, 16 to 235 for luma and 16 to 240 for chroma.
/// </summary>
public readonly struct YUVMatrix
{
    public readonly byte Value;

    public YUVMatrix(byte value) { Value = value; }

    public static readonly YUVMatrix BT601 = new(0);
    public static readonly YUVMatrix BT709 = new(1);
    public static readonly YUVMatrix BT2020 = new(2);

    /// <summary>FullRange is added to a matrix for samples of the full range.</summary>
    public static readonly YUVMatrix FullRange = new(3);

    public static implicit operator byte(YUVMatrix m) => m.Value;
    public static YUVMatrix operator +(YUVMatrix a, YUVMatrix b) => new((byte)(a.Value + b.Value));
    public static bool operator ==(YUVMatrix a, YUVMatrix b) => a.Value == b.Value;
    public static bool operator !=(YUVMatrix a, YUVMatrix b) => a.Value != b.Value;
    public static bool operator >(YUVMatrix a, YUVMatrix b) => a.Value > b.Value;
    public static bool operator <(YUVMatrix a, YUVMatrix b) => a.Value < b.Value;
    public static bool operator >=(YUVMatrix a, YUVMatrix b) => a.Value >= b.Value;
    public static bool operator <=(YUVMatrix a, YUVMatrix b) => a.Value <= b.Value;
    public override bool Equals(object? o) => o is YUVMatrix m && Value == m.Value;
    public override int GetHashCode() => Value.GetHashCode();
    public override string ToString() => $"YUVMatrix({Value})";

    // yuvCoeffs are Kr and Kb of each standard.
    static readonly float[,] Coeffs = { { 0.299f, 0.114f }, { 0.2126f, 0.0722f }, { 0.2627f, 0.0593f } };

    /// <summary>
    /// YUVToRGB converts samples y, cb and cr, 0 to 1, to RGB, 0 to 1 and
    /// clamped, as the renderers' shaders do (yuvToRGB in each).
    /// </summary>
    public (float R, float G, float B) YUVToRGB(float y, float cb, float cr)
    {
        int std = Value % 3;
        bool full = Value >= 3;
        if (std > 2)
        {
            std = 1;
        }
        float kr = Coeffs[std, 0], kb = Coeffs[std, 1];
        if (full)
        {
            cb -= 128f / 255;
            cr -= 128f / 255;
        }
        else
        {
            y = (y - 16f / 255) * (255f / 219);
            cb = (cb - 128f / 255) * (255f / 224);
            cr = (cr - 128f / 255) * (255f / 224);
        }
        float r = y + 2 * (1 - kr) * cr;
        float b = y + 2 * (1 - kb) * cb;
        float g = (y - kr * r - kb * b) / (1 - kr - kb);
        return (Surface.Clamp01(r), Surface.Clamp01(g), Surface.Clamp01(b));
    }
}
