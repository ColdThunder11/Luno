// The integer point and rectangle Go's image package provides, as the
// scene's damage rectangles, atlas rectangles and backdrop areas use them.

namespace Luno.Core;

/// <summary>Go's image.Point.</summary>
public struct IntPoint : IEquatable<IntPoint>
{
    public int X;
    public int Y;

    public IntPoint(int x, int y) { X = x; Y = y; }

    /// <summary>Go's image.Pt.</summary>
    public static IntPoint Pt(int x, int y) => new IntPoint(x, y);

    public bool Equals(IntPoint o) => X == o.X && Y == o.Y;
    public override bool Equals(object? o) => o is IntPoint p && Equals(p);
    public override int GetHashCode() => HashCode.Combine(X, Y);
    public override string ToString() => $"({X}, {Y})";
    public static bool operator ==(IntPoint a, IntPoint b) => a.Equals(b);
    public static bool operator !=(IntPoint a, IntPoint b) => !a.Equals(b);
}

/// <summary>Go's image.Rectangle, with the same methods and the same empty
/// and canonicalization rules.</summary>
public struct IntRect : IEquatable<IntRect>
{
    public IntPoint Min;
    public IntPoint Max;

    public IntRect(IntPoint min, IntPoint max) { Min = min; Max = max; }

    /// <summary>Go's image.Rect, swapping reversed corners.</summary>
    public static IntRect Rect(int x0, int y0, int x1, int y1)
    {
        if (x0 > x1) { (x0, x1) = (x1, x0); }
        if (y0 > y1) { (y0, y1) = (y1, y0); }
        return new IntRect(new IntPoint(x0, y0), new IntPoint(x1, y1));
    }

    public int Dx() => Max.X - Min.X;
    public int Dy() => Max.Y - Min.Y;

    /// <summary>Empty reports whether the rectangle contains no points.</summary>
    public bool Empty() => Min.X >= Max.X || Min.Y >= Max.Y;

    /// <summary>In reports whether every point of r is in s.</summary>
    public bool In(IntRect s) =>
        Min.X >= s.Min.X && Min.Y >= s.Min.Y && Max.X <= s.Max.X && Max.Y <= s.Max.Y;

    /// <summary>Overlaps reports whether r and s have a non-empty intersection.</summary>
    public bool Overlaps(IntRect s)
    {
        if (Empty() || s.Empty())
        {
            return false;
        }
        return Min.X < s.Max.X && s.Min.X < Max.X && Min.Y < s.Max.Y && s.Min.Y < Max.Y;
    }

    /// <summary>Intersect returns the largest rectangle containing only points
    /// in both r and s, empty when they do not overlap.</summary>
    public IntRect Intersect(IntRect s)
    {
        if (Min.X < s.Max.X && s.Min.X < Max.X && Min.Y < s.Max.Y && s.Min.Y < Max.Y)
        {
            return new IntRect(
                new IntPoint(Math.Max(Min.X, s.Min.X), Math.Max(Min.Y, s.Min.Y)),
                new IntPoint(Math.Min(Max.X, s.Max.X), Math.Min(Max.Y, s.Max.Y)));
        }
        return default;
    }

    /// <summary>Union returns the smallest rectangle containing all points of
    /// both r and s.</summary>
    public IntRect Union(IntRect s) => new IntRect(
        new IntPoint(Math.Min(Min.X, s.Min.X), Math.Min(Min.Y, s.Min.Y)),
        new IntPoint(Math.Max(Max.X, s.Max.X), Math.Max(Max.Y, s.Max.Y)));

    /// <summary>Inset returns the rectangle grown by n on every side, or
    /// shrunk when n is negative.</summary>
    public IntRect Inset(int n) => new IntRect(
        new IntPoint(Min.X + n, Min.Y + n),
        new IntPoint(Max.X - n, Max.Y - n));

    public bool Equals(IntRect o) => Min.Equals(o.Min) && Max.Equals(o.Max);
    public override bool Equals(object? o) => o is IntRect r && Equals(r);
    public override int GetHashCode() => HashCode.Combine(Min, Max);
    public override string ToString() => $"({Min.X},{Min.Y})-({Max.X},{Max.Y})";
    public static bool operator ==(IntRect a, IntRect b) => a.Equals(b);
    public static bool operator !=(IntRect a, IntRect b) => !a.Equals(b);
}

/// <summary>Go's *image.RGBA, as far as the scene package uses it: rows of
/// Stride premultiplied RGBA bytes over Rect.</summary>
public sealed class Rgba
{
    public byte[] Pix = [];
    public int Stride;
    public IntRect Rect;

    /// <summary>Go's image.NewRGBA.</summary>
    public static Rgba New(IntRect r)
    {
        int w = r.Dx(), h = r.Dy();
        return new Rgba
        {
            Pix = new byte[4 * w * h],
            Stride = 4 * w,
            Rect = IntRect.Rect(r.Min.X, r.Min.Y, r.Max.X, r.Max.Y),
        };
    }
}
