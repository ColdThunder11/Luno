// Ported from MyGo (MIT), internal/scene/scene.go.

namespace Luno.Core;

/// <summary>
/// Rect is a rectangle in device pixels.
/// </summary>
public struct Rect : IEquatable<Rect>
{
    public float X;
    public float Y;
    public float W;
    public float H;

    public Rect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }

    /// <summary>Empty reports whether the rectangle has no area.</summary>
    public bool Empty() => W <= 0 || H <= 0;

    /// <summary>Intersect returns the intersection of r and o.</summary>
    public Rect Intersect(Rect o)
    {
        float x0 = MathF.Max(X, o.X), y0 = MathF.Max(Y, o.Y);
        float x1 = MathF.Min(X + W, o.X + o.W), y1 = MathF.Min(Y + H, o.Y + o.H);
        if (x1 <= x0 || y1 <= y0)
        {
            return new Rect(x0, y0, 0, 0);
        }
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Contains reports whether the point is inside r.</summary>
    public bool Contains(float x, float y) => x >= X && y >= Y && x < X + W && y < Y + H;

    public bool Equals(Rect o) => X == o.X && Y == o.Y && W == o.W && H == o.H;
    public override bool Equals(object? o) => o is Rect r && Equals(r);
    public override int GetHashCode() => HashCode.Combine(X, Y, W, H);
    public override string ToString() => $"Rect{{X: {X}, Y: {Y}, W: {W}, H: {H}}}";
    public static bool operator ==(Rect a, Rect b) => a.Equals(b);
    public static bool operator !=(Rect a, Rect b) => !a.Equals(b);
}
