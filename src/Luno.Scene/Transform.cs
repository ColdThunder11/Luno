// Ported from MyGo (MIT), internal/scene/transform.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;

namespace Luno.Scene;

/// <summary>
/// ClipShape is a clip in the coordinate system in which it was pushed.
/// </summary>
public struct ClipShape : IEquatable<ClipShape>
{
    public Rect Rect;
    public Vector4 Radii;
    public Affine Transform;
    public bool Continuous;

    /// <summary>
    /// Paint, unless PaintSolid, is a gradient whose alpha masks the clip,
    /// with Gradient, Color, Color2 and Stops, as an OpFill's.
    /// </summary>
    public Paint Paint;
    public Vector4 Gradient;
    public Color Color;
    public Color Color2;
    public ListSlice<Stop> Stops;

    /// <summary>
    /// Mask, unless nil, is an image whose alpha in MaskSrc, drawn over
    /// Rect, masks the clip, as it was at MaskVersion.
    /// </summary>
    public Image? Mask;
    public Rect MaskSrc;
    public ulong MaskVersion;

    /// <summary>
    /// Masks reports whether a gradient or an image masks the clip, which
    /// then lets through less than all of what it holds inside its rounded
    /// rectangle.
    /// </summary>
    public bool Masks() => Paint != Paint.Solid || Mask != null;

    /// <summary>
    /// Same reports whether the clips are the same, their stops compared by
    /// what they hold.
    /// </summary>
    public bool Same(in ClipShape o) =>
        Rect == o.Rect && Radii == o.Radii && Transform == o.Transform && Continuous == o.Continuous &&
        Paint == o.Paint && Gradient == o.Gradient && Color == o.Color && Color2 == o.Color2 &&
        ReferenceEquals(Mask, o.Mask) && MaskSrc == o.MaskSrc && MaskVersion == o.MaskVersion &&
        Stops.SequenceEqual(o.Stops);

    public bool Equals(ClipShape o) => Same(in o);
    public override bool Equals(object? o) => o is ClipShape c && Same(in c);
    public override int GetHashCode() => HashCode.Combine(Rect, Radii, Transform, Paint, MaskSrc, MaskVersion);
}

// The package-level functions of transform.go, as statics on Scene.

public partial class Scene
{
    /// <summary>Matrix returns the affine map with coefficients a, b, c, d,
    /// x and y.</summary>
    public static Affine Matrix(float a, float b, float c, float d, float x, float y) =>
        Projective(a, b, c, d, x, y, 0, 0);

    /// <summary>
    /// Projective returns the projective map of the matrix
    ///
    ///     | a c x |
    ///     | b d y |
    ///     | g h 1 |
    /// </summary>
    public static Affine Projective(float a, float b, float c, float d, float x, float y, float g, float h)
    {
        if (a == 1 && b == 0 && c == 0 && d == 1 && x == 0 && y == 0 && g == 0 && h == 0)
        {
            return default;
        }
        return new Affine { A = a, B = b, C = c, D = d, X = x, Y = y, G = g, H = h, Set = true };
    }

    /// <summary>Translation returns the map moving by (x, y).</summary>
    public static Affine Translation(float x, float y) => Matrix(1, 0, 0, 1, x, y);

    /// <summary>Scaling returns the map scaling x along x and y along y.</summary>
    public static Affine Scaling(float x, float y) => Matrix(x, 0, 0, y, 0, 0);

    /// <summary>Rotation returns the map turning degrees clockwise.</summary>
    public static Affine Rotation(float degrees)
    {
        double angle = Math.IEEERemainder(degrees, 360);
        if (angle == 0) { return default; }
        if (angle == 90) { return Matrix(0, 1, -1, 0, 0, 0); }
        if (angle == -90) { return Matrix(0, -1, 1, 0, 0, 0); }
        if (angle == 180 || angle == -180) { return Matrix(-1, 0, 0, -1, 0, 0); }
        double s = Math.Sin(angle * Math.PI / 180), c = Math.Cos(angle * Math.PI / 180);
        return Matrix((float)c, (float)s, -(float)s, (float)c, 0, 0);
    }

    /// <summary>
    /// MovedClip returns the rectangle of a clip of r under m, and what of m is
    /// left to apply to it: nothing when m only moves it, as a pose sliding a
    /// panel in or a card lifting under the pointer does. A clip only moved is
    /// a rectangle like any other, which renderers cut as they cut those that
    /// nothing transforms, rather than with a mask of its transformed shape.
    /// </summary>
    public static (Rect Moved, Affine Remaining) MovedClip(Rect r, Affine m)
    {
        if (!m.Set || m.A != 1 || m.B != 0 || m.C != 0 || m.D != 1 || m.G != 0 || m.H != 0)
        {
            return (r, m);
        }
        r.X += m.X;
        r.Y += m.Y;
        return (r, default);
    }

    /// <summary>
    /// MovedClipOp returns op, an OpPushClip, as MovedClip moves it: its
    /// rectangle moved, with the points of its gradient, when its transform
    /// only moves them, the transform then unset. A clip that nothing masks
    /// (ClipShape.Masks) is a rectangle of the frame too when its transform
    /// scales it along its axes and moves it, as an element scaled by an
    /// animation scales the clips it pushes (#3340), and uniformly when it
    /// has corners, whose radii scale with it: its rectangle is the frame's
    /// that the transform maps it to (Affine.Bounds).
    /// </summary>
    public static Op MovedClipOp(in Op op)
    {
        Op o = op;
        Affine m = o.Transform;
        if (ScalesAlongAxes(m) && (m.A == m.D || o.Radii == default) &&
            o.Paint == Paint.Solid && o.Image == null)
        {
            o.Rect = m.Bounds(o.Rect);
            o.Radii *= m.A;
            o.Transform = default;
            return o;
        }
        (Rect r, Affine rest) = MovedClip(o.Rect, o.Transform);
        if (rest.Set || !o.Transform.Set)
        {
            return o;
        }
        float dx = r.X - o.Rect.X, dy = r.Y - o.Rect.Y;
        o.Rect = r;
        o.Transform = default;
        o.MoveGradient(dx, dy);
        return o;
    }

    /// <summary>
    /// scalesAlongAxes reports whether m scales by a positive factor along
    /// each axis and moves, and does more than move: no flip, turn, skew or
    /// perspective.
    /// </summary>
    internal static bool ScalesAlongAxes(Affine m) =>
        m.Set && m.B == 0 && m.C == 0 && m.G == 0 && m.H == 0 && m.A > 0 && m.D > 0 && !m.Moves();

    /// <summary>
    /// Reshaped reports whether op of s draws under a transform that does more
    /// than move it (scales, turns, skews it or shows it in perspective): its
    /// own, or, for glyphs and an effect masked by glyphs, a glyph's. Drawing
    /// a transform only moves lies in its clips as it would unmoved, which the
    /// GPU's renderers cut in the frame's coordinates whatever the transform,
    /// so the clips around it need no mask (gpu.Builder), and damage tracking has them change no more than
    /// for drawing not moved (Differ). Clips are the same (MovedClipOp): a
    /// clip pushed under a transform that only moves it, or that scales one
    /// nothing masks along its axes, reshapes none around it.
    /// </summary>
    public static bool Reshaped(Scene s, in Op op)
    {
        if (op.Transform.Set && !op.Transform.Moves())
        {
            if (op.Kind == OpKind.PushClip)
            {
                Op o = MovedClipOp(in op);
                return o.Transform.Set;
            }
            return true;
        }
        int start = -1, end = -1;
        switch (op.Kind)
        {
            case OpKind.Glyphs:
                start = op.Start;
                end = op.End;
                break;
            case OpKind.Effect:
                // A shader's effect masked by glyphs draws them with their own
                // transforms too (EffectOp.Glyphs).
                if (op.Start >= 0 && op.Start < s.Effects.Count)
                {
                    start = s.Effects[op.Start].Glyphs.X;
                    end = s.Effects[op.Start].Glyphs.Y;
                }
                break;
        }
        if (start >= 0 && start <= end && end <= s.Glyphs.Count)
        {
            for (int i = start; i < end; i++)
            {
                var g = s.Glyphs[i];
                if (g.Transform.Set && !g.Transform.Moves())
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// ClipShapeOf returns the shape of op, an OpPushClip of a scene with
    /// stops, moved as MovedClipOp moves it: its Stops are a part of stops.
    /// </summary>
    public static ClipShape ClipShapeOf(in Op op, List<Stop> stops)
    {
        Op o = MovedClipOp(in op);
        ClipShape c = default;
        c.Rect = o.Rect;
        c.Radii = o.Radii;
        c.Transform = o.Transform;
        c.Continuous = o.Continuous;
        if (o.Paint != Paint.Solid)
        {
            c.Paint = o.Paint;
            c.Gradient = o.Gradient;
            c.Color = o.Color;
            c.Color2 = o.Color2;
            if (o.Paint.HasStops())
            {
                int a = o.Stops.X, b = o.Stops.Y;
                if (a >= 0 && b <= stops.Count && a < b)
                {
                    int end = Math.Min(b, a + MaxStops);
                    c.Stops = new ListSlice<Stop>(stops, a, end - a);
                }
                else
                {
                    // No stops: the gradient lets nothing through, as it
                    // fills nothing.
                    c.Stops = default;
                }
            }
        }
        if (o.Image != null)
        {
            c.Mask = o.Image;
            c.MaskSrc = o.Src;
            c.MaskVersion = o.Image.Version();
        }
        return c;
    }
}

// moveGradient is a method on Op in Go.

public partial struct Op
{
    /// <summary>
    /// moveGradient moves the points of the op's gradient by (x, y); stripes
    /// start from Rect.
    /// </summary>
    internal void MoveGradient(float x, float y)
    {
        switch (Paint)
        {
            case Paint.Linear or Paint.Oklab or Paint.LinearStops or Paint.LinearStopsOklab:
                Gradient = new Vector4(Gradient.X + x, Gradient.Y + y, Gradient.Z + x, Gradient.W + y);
                break;
            case Paint.Conic or Paint.ConicOklab or Paint.Radial or Paint.RadialOklab:
                Gradient.X += x;
                Gradient.Y += y;
                break;
        }
    }
}

/// <summary>
/// Affine maps drawing coordinates to frame coordinates: an affine map,
/// or, when G or H is set, a projective one, which shows a plane turned in
/// 3D in perspective, x and y going to
///
///     ((A*x + C*y + X) / w, (B*x + D*y + Y) / w), with w = G*x + H*y + 1,
///
/// or, when Behind is set, with w = G*x + H*y - 1. What shows is where w is
/// positive, in front of the viewer. Behind keeps its sign for a plane whose
/// origin, (0, 0), is behind the viewer though what is drawn on it is in
/// front: a card turning over in perspective far from the origin, its
/// horizon between the card and the origin. Behind is set only with G or H.
///
/// The zero value is identity; Set distinguishes a singular matrix
/// (including scale zero).
/// </summary>
public partial struct Affine : IEquatable<Affine>
{
    public float A;
    public float B;
    public float C;
    public float D;
    public float X;
    public float Y;
    public float G;
    public float H;
    public bool Set;
    public bool Behind;

    /// <summary>singular is a map without an inverse, which shows nothing.</summary>
    internal static readonly Affine Singular = new Affine { Set = true };

    public bool Equals(Affine o) =>
        A == o.A && B == o.B && C == o.C && D == o.D && X == o.X && Y == o.Y &&
        G == o.G && H == o.H && Set == o.Set && Behind == o.Behind;
    public override bool Equals(object? o) => o is Affine m && Equals(m);
    public override int GetHashCode() => HashCode.Combine(A, B, C, D, X, Y, G, H);
    public static bool operator ==(Affine a, Affine b) => a.Equals(b);
    public static bool operator !=(Affine a, Affine b) => !a.Equals(b);

    /// <summary>Perspective reports whether m is projective, not affine.</summary>
    public readonly bool Perspective() => Set && (G != 0 || H != 0);

    /// <summary>
    /// Mul returns m*n: n acts first, then m.
    /// </summary>
    public readonly Affine Mul(Affine n)
    {
        if (!Set)
        {
            return n;
        }
        if (!n.Set)
        {
            return this;
        }
        if (Moves() && n.Moves())
        {
            // As the general product, but for the signs of zeros.
            return Scene.Matrix(1, 0, 0, 1, n.X + X, n.Y + Y);
        }
        if (!Perspective() && !n.Perspective())
        {
            return Scene.Matrix(A * n.A + C * n.B, B * n.A + D * n.B,
                A * n.C + C * n.D, B * n.C + D * n.D,
                A * n.X + C * n.Y + X, B * n.X + D * n.Y + Y);
        }
        Mat3 a = Matrix(), b = n.Matrix(), p = default;
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                p[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
            }
        }
        (Affine r, bool ok) = FromMatrix(in p);
        if (!ok)
        {
            return Singular;
        }
        return r;
    }

    /// <summary>
    /// W returns the projective divisor of (x, y): positive in front of the
    /// viewer, as all of an affine map's plane is.
    /// </summary>
    public readonly float W(float x, float y)
    {
        if (!Set)
        {
            return 1;
        }
        return G * x + H * y + Constant();
    }

    /// <summary>
    /// Point returns where m maps (x, y). A point behind the viewer of a
    /// projective map (W not positive) goes far away.
    /// </summary>
    public readonly (float X, float Y) Point(float x, float y)
    {
        if (!Set)
        {
            return (x, y);
        }
        float px = A * x + C * y + X, py = B * x + D * y + Y;
        if (G == 0 && H == 0)
        {
            return (px, py);
        }
        float w = MathF.Max(W(x, y), 1e-6f);
        return (px / w, py / w);
    }

    /// <summary>
    /// VectorAt returns how far m moves the point (x, y) moved by (dx, dy):
    /// the same for every point of an affine map.
    /// </summary>
    public readonly (float X, float Y) VectorAt(float x, float y, float dx, float dy)
    {
        if (!Set)
        {
            return (dx, dy);
        }
        if (G == 0 && H == 0)
        {
            return (A * dx + C * dy, B * dx + D * dy);
        }
        (float x0, float y0) = Point(x, y);
        (float x1, float y1) = Point(x + dx, y + dy);
        return (x1 - x0, y1 - y0);
    }

    public readonly (Affine Inverse, bool Ok) Inverse()
    {
        if (!Set)
        {
            return (this, true);
        }
        if (G == 0 && H == 0)
        {
            double det = (double)A * (double)D - (double)B * (double)C;
            if (det == 0 || double.IsNaN(det) || double.IsInfinity(det))
            {
                return (default, false);
            }
            float a = (float)((double)D / det);
            float b = (float)(-(double)B / det);
            float c = (float)(-(double)C / det);
            float d = (float)((double)A / det);
            Affine n = Scene.Matrix(a, b, c, d, -a * X - c * Y, -b * X - d * Y);
            ReadOnlySpan<float> vs = [n.A, n.B, n.C, n.D, n.X, n.Y];
            foreach (float v in vs)
            {
                if (float.IsNaN(v) || float.IsInfinity(v))
                {
                    return (default, false);
                }
            }
            return (n, true);
        }
        Mat3 q = Matrix();
        Mat3 adj = default;
        adj[0, 0] = Cof(in q, 1, 2, 1, 2); adj[0, 1] = -Cof(in q, 0, 2, 1, 2); adj[0, 2] = Cof(in q, 0, 1, 1, 2);
        adj[1, 0] = -Cof(in q, 1, 2, 0, 2); adj[1, 1] = Cof(in q, 0, 2, 0, 2); adj[1, 2] = -Cof(in q, 0, 1, 0, 2);
        adj[2, 0] = Cof(in q, 1, 2, 0, 1); adj[2, 1] = -Cof(in q, 0, 2, 0, 1); adj[2, 2] = Cof(in q, 0, 1, 0, 1);
        double det2 = q[0, 0] * adj[0, 0] + q[0, 1] * adj[1, 0] + q[0, 2] * adj[2, 0];
        if (double.Abs(det2) < 1e-12 || double.IsNaN(det2) || double.IsInfinity(det2))
        {
            return (default, false);
        }
        // adj is the inverse times det, which fromMatrix drops but for its
        // sign: the inverse's w is positive at the points of the frame that
        // show what is in front of the viewer.
        if (det2 < 0)
        {
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    adj[i, j] = -adj[i, j];
                }
            }
        }
        return FromMatrix(in adj);
    }

    public readonly Rect Bounds(Rect r)
    {
        if (!Set)
        {
            return r;
        }
        if (B == 0 && C == 0 && G == 0 && H == 0)
        {
            // Without rotation, skew or perspective: as from the corners, but
            // for the signs of zeros, rounding the products as Point does
            // (float32 keeps them from fusing with the sums). Go swaps both
            // ends from the old values; the port does the same.
            float x0 = A * r.X + X;
            float x1 = A * (r.X + r.W) + X;
            float y0 = D * r.Y + Y;
            float y1 = D * (r.Y + r.H) + Y;
            (x0, x1) = (MathF.Min(x0, x1), MathF.Max(x0, x1));
            (y0, y1) = (MathF.Min(y0, y1), MathF.Max(y0, y1));
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }
        if (Perspective())
        {
            for (int j = 0; j < 4; j++)
            {
                float px = (j & 1) != 0 ? r.X + r.W : r.X;
                float py = (j & 2) != 0 ? r.Y + r.H : r.Y;
                if (W(px, py) <= 1e-6f)
                {
                    // Part of it is behind the viewer: it may show anywhere.
                    return new Rect(-1e6f, -1e6f, 2e6f, 2e6f);
                }
            }
        }
        (float bx0, float by0) = Point(r.X, r.Y);
        float bx1 = bx0, by1 = by0;
        for (int j = 1; j < 4; j++)
        {
            float px = (j & 1) != 0 ? r.X + r.W : r.X;
            float py = (j & 2) != 0 ? r.Y + r.H : r.Y;
            (float x, float y) = Point(px, py);
            bx0 = MathF.Min(bx0, x);
            by0 = MathF.Min(by0, y);
            bx1 = MathF.Max(bx1, x);
            by1 = MathF.Max(by1, y);
        }
        return new Rect(bx0, by0, bx1 - bx0, by1 - by0);
    }

    /// <summary>Pixels expresses a DIP transform in device pixels.</summary>
    public readonly Affine Pixels(float scale)
    {
        // Go's value receiver copies; a non-readonly struct method would
        // scale the caller's map in place.
        Affine m = this;
        if (m.Set)
        {
            m.X *= scale;
            m.Y *= scale;
            m.G /= scale;
            m.H /= scale;
        }
        return m;
    }

    /// <summary>
    /// moves reports whether m only moves what it maps, without scaling,
    /// turning, skewing it or showing it in perspective.
    /// </summary>
    internal readonly bool Moves() => A == 1 && B == 0 && C == 0 && D == 1 && G == 0 && H == 0;

    /// <summary>matrix returns m's matrix, by rows, without heap allocation.</summary>
    internal readonly Mat3 Matrix()
    {
        Mat3 m = default;
        if (!Set)
        {
            m[0, 0] = 1; m[1, 1] = 1; m[2, 2] = 1;
            return m;
        }
        m[0, 0] = A; m[0, 1] = C; m[0, 2] = X;
        m[1, 0] = B; m[1, 1] = D; m[1, 2] = Y;
        m[2, 0] = G; m[2, 1] = H; m[2, 2] = Constant();
        return m;
    }

    /// <summary>
    /// constant returns the constant term of m's divisor w, 1 or, Behind, -1.
    /// </summary>
    internal readonly float Constant() => Behind ? -1 : 1;

    /// <summary>
    /// fromMatrix returns the map of matrix p, scaled by a positive factor so
    /// that its last entry is 1 or -1 (Behind), and whether it has one: the
    /// sign of w, which tells what is in front of the viewer, is p's.
    /// </summary>
    internal static (Affine M, bool Ok) FromMatrix(in Mat3 p)
    {
        double k = p[2, 2];
        if (double.Abs(k) < 1e-12 || double.IsNaN(k) || double.IsInfinity(k))
        {
            return (default, false);
        }
        bool behind = k < 0;
        k = double.Abs(k);
        ReadOnlySpan<double> v =
        [
            p[0, 0] / k, p[1, 0] / k, p[0, 1] / k, p[1, 1] / k,
            p[0, 2] / k, p[1, 2] / k, p[2, 0] / k, p[2, 1] / k,
        ];
        foreach (double x in v)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || double.Abs(x) > float.MaxValue)
            {
                return (default, false);
            }
        }
        Affine m = Scene.Projective((float)v[0], (float)v[1], (float)v[2], (float)v[3], (float)v[4], (float)v[5], (float)v[6], (float)v[7]);
        if (behind)
        {
            if (!m.Perspective())
            {
                // w is -1 everywhere: all of the plane is behind the viewer.
                return (Singular, true);
            }
            m.Behind = true;
        }
        return (m, true);
    }

    /// <summary>cof is the 2×2 minor of q, for the adjugate.</summary>
    static double Cof(in Mat3 q, int r0, int r1, int c0, int c1) =>
        q[r0, c0] * q[r1, c1] - q[r0, c1] * q[r1, c0];
}

internal unsafe struct Mat3
{
    private fixed double _m[9];
    public double this[int r, int c]
    {
        readonly get => _m[r * 3 + c];
        set => _m[r * 3 + c] = value;
    }
}

/// <summary>
/// ClipCorners follows the clips of a scene, op by op, to find those that
/// reach into the rounded corners of a clip around them (Push). The GPU's
/// renderers cut drawing with the innermost clip's shape in the shader and
/// with the scissor rectangles of the others, which cut no corners: drawing
/// in a clip that reaches into those of one around it is cut with a mask of
/// the clips instead (gpu.Builder), whose pixels at the clips' edges
/// differ from the shader's by a unit in the last place (Differ).
/// </summary>
public class ClipCorners
{
    internal readonly List<CornerClip> Open = [];

    /// <summary>
    /// contReach is how far from its corner the curve of a continuous corner
    /// of radius 1 leaves the edges.
    /// </summary>
    internal const float ContReach = 1.528665f;

    /// <summary>Reset forgets the clips pushed, for a new scene.</summary>
    public void Reset() { Open.Clear(); }

    /// <summary>
    /// Push enters op, an OpPushClip, and returns the place among the clips
    /// open around it (0 the outermost) of the innermost whose rounded corners
    /// what op lets through reaches into, or -1 for none.
    /// </summary>
    public int Push(in Op op)
    {
        Op o = Scene.MovedClipOp(in op);
        CornerClip k = default;
        k.Area = o.Transform.Bounds(o.Rect);
        int n = Open.Count;
        if (n > 0)
        {
            k.Area = k.Area.Intersect(Open[n - 1].Area);
        }
        int at = -1;
        for (int j = n - 1; j >= 0 && !k.Area.Empty(); j--)
        {
            if (Open[j].Cuts(k.Area))
            {
                at = j;
                break;
            }
        }
        if (!o.Transform.Set)
        {
            k.Rect = o.Rect;
            float ext = 1;
            if (o.Continuous)
            {
                ext = ContReach;
            }
            Vector4 fit = Scene.FitRadii(o.Rect, o.Radii);
            if (fit.X > 0) { k.Reach.X = fit.X * ext + 1; }
            if (fit.Y > 0) { k.Reach.Y = fit.Y * ext + 1; }
            if (fit.Z > 0) { k.Reach.Z = fit.Z * ext + 1; }
            if (fit.W > 0) { k.Reach.W = fit.W * ext + 1; }
        }
        Open.Add(k);
        return at;
    }

    /// <summary>Pop leaves the innermost clip, at an OpPopClip.</summary>
    public void Pop()
    {
        if (Open.Count > 0)
        {
            Open.RemoveAt(Open.Count - 1);
        }
    }
}

internal struct CornerClip
{
    /// <summary>
    /// area is what the clip and those around it let through, in the
    /// frame; rect its rectangle, and reach how far from its corners
    /// their curves and their antialiasing reach, zero for a square
    /// corner or a clip transformed (which is cut with a mask anyway).
    /// </summary>
    internal Rect Area;
    internal Rect Rect;
    internal Vector4 Reach;

    /// <summary>
    /// cuts reports whether a, not empty, overlaps a box of a rounded corner
    /// of the clip, where its curve cuts.
    /// </summary>
    internal bool Cuts(Rect a)
    {
        Rect r = Rect;
        Vector4 e = Reach;
        return (e.X > 0 && OverlapsBox(a, r.X, r.Y, e.X)) ||
               (e.Y > 0 && OverlapsBox(a, r.X + r.W - e.Y, r.Y, e.Y)) ||
               (e.Z > 0 && OverlapsBox(a, r.X + r.W - e.Z, r.Y + r.H - e.Z, e.Z)) ||
               (e.W > 0 && OverlapsBox(a, r.X, r.Y + r.H - e.W, e.W));
    }

    static bool OverlapsBox(Rect a, float bx, float by, float size) =>
        a.X < bx + size && bx < a.X + a.W && a.Y < by + size && by < a.Y + a.H;
}
