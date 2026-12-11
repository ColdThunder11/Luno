// Ported in spirit from MyGo (MIT), internal/gpu/gpu.go.
// Scissor rectangles, shader specialization classes, and draw batches.

namespace Luno.Gpu;

/// <summary>A scissor rectangle in device pixels [Left, Right) × [Top, Bottom).</summary>
public readonly record struct Scissor(int Left, int Top, int Right, int Bottom)
{
    public bool IsEmpty => Right <= Left || Bottom <= Top;
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);

    public Scissor Intersect(Scissor other) =>
        new(Math.Max(Left, other.Left), Math.Max(Top, other.Top), Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
}

/// <summary>Which fragment shader paths a batch's instances require.</summary>
public enum BatchClass : byte
{
    General = 0,
    Plain = 1,
    Fill = 2,
    Shadow = 3,
    Glyph = 4,
    Subpixel = 5,
    Image = 6,
    BackdropBlur = 7,
}

/// <summary>Parameters for a 3-pass (Down + BlurH + BlurV) GPU/CPU backdrop blur.</summary>
public readonly record struct BackdropSpec(
    int OriginX,
    int OriginY,
    int LimitX,
    int LimitY,
    int TexWidth,
    int TexHeight,
    int Down,
    int Radius,
    float Sigma)
{
    public static BackdropSpec Compute(Luno.Core.Rect rect, float blurRadiusPx, int frameW, int frameH)
    {
        int down = blurRadiusPx >= 12f ? 2 : 1;
        float sigma = MathF.Max(0.5f, (blurRadiusPx * 0.5f) / down);
        int radius = Math.Clamp((int)MathF.Ceiling(3f * sigma), 1, 24);
        int pad = radius * down + down;

        int x0 = Math.Clamp((int)MathF.Floor(rect.X) - pad, 0, Math.Max(0, frameW - 1));
        int y0 = Math.Clamp((int)MathF.Floor(rect.Y) - pad, 0, Math.Max(0, frameH - 1));
        int x1 = Math.Clamp((int)MathF.Ceiling(rect.X + rect.W) + pad, x0 + 1, Math.Max(x0 + 1, frameW));
        int y1 = Math.Clamp((int)MathF.Ceiling(rect.Y + rect.H) + pad, y0 + 1, Math.Max(y0 + 1, frameH));

        int texW = Math.Max(1, (x1 - x0 + down - 1) / down);
        int texH = Math.Max(1, (y1 - y0 + down - 1) / down);
        return new BackdropSpec(x0, y0, Math.Max(0, frameW - 1), Math.Max(0, frameH - 1), texW, texH, down, radius, sigma);
    }
}

/// <summary>A contiguous range of <see cref="GpuInstance"/> sharing scissor, image, and blend state.</summary>
public struct Batch
{
    public int Start;
    public int Count;
    public Scissor Scissor;
    public nint Image;
    public nint ClipMask;
    public bool Hole;
    public bool Opaque;
    public BatchClass Class;
    public bool Continuous;
    public BackdropSpec Backdrop;
}
