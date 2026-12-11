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
}
