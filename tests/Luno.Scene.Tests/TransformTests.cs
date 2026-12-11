// Ported from MyGo (MIT), internal/scene/transform_test.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class TransformTests
{
    public static void TestAffineCompositionInverseAndSingular()
    {
        Affine m = Translation(30, 20).Mul(Rotation(90)).Mul(Scaling(2, -3));
        (float x, float y) = m.Point(4, 5);
        Assert.Near(45, x, 1e-4, "composed point x");
        Assert.Near(28, y, 1e-4, "composed point y");
        (Affine i, bool ok) = m.Inverse();
        Assert.True(ok, "invertible matrix rejected");
        (x, y) = i.Point(x, y);
        Assert.Near(4, x, 1e-4, "inverse point x");
        Assert.Near(5, y, 1e-4, "inverse point y");
        (_, ok) = Scaling(0, 1).Inverse();
        Assert.False(ok, "singular matrix inverted");
        Rect b = m.Bounds(new Rect(0, 0, 4, 5));
        Assert.Near(15, b.W, 1e-4, "bounds width");
        Assert.Near(8, b.H, 1e-4, "bounds height");
        Affine zero = default;
        Assert.True(zero.Mul(m) == m && m.Mul(zero) == m, "zero value is not identity");
    }

    /// <summary>
    /// Bounds and Mul of maps that only move or scale take shortcuts: they
    /// must give what the corners and the general product give.
    /// </summary>
    public static void TestAffineShortcutsMatch()
    {
        var r = new Random(1234);
        float V()
        {
            switch (r.Next(4))
            {
                case 0: return 0;
                case 1: return r.Next(200) - 100;
            }
            return (r.NextSingle() - 0.5f) * 2000;
        }
        for (int round = 0; round < 100000; round++)
        {
            Affine m = Matrix(1, 0, 0, 1, V(), V());
            if (r.Next(2) == 0)
            {
                m = Matrix(V() / 100, 0, 0, V() / 100, V(), V());
            }
            Affine n = Translation(V(), V());
            Rect rect = new Rect(V(), V(), V(), V());
            Rect got = m.Bounds(rect);
            Rect want = CornerBounds(m, rect);
            Assert.True(got == want, $"{m.A}, {m.B}, {m.C}, {m.D} bounds of {rect.X}, {rect.Y}, {rect.W}, {rect.H} = {got.X}, {got.Y}, {got.W}, {got.H}, corners give {want.X}, {want.Y}, {want.W}, {want.H}");
            if (m.Moves() && n.Set)
            {
                Affine wantMul = Matrix(m.A * n.A + m.C * n.B, m.B * n.A + m.D * n.B, m.A * n.C + m.C * n.D, m.B * n.C + m.D * n.D,
                    m.A * n.X + m.C * n.Y + m.X, m.B * n.X + m.D * n.Y + m.Y);
                Affine gotMul = m.Mul(n);
                Assert.True(gotMul == wantMul, "Mul of translations matches the general product");
            }
        }
    }

    /// <summary>cornerBounds is Bounds from the corners, for maps without perspective.</summary>
    private static Rect CornerBounds(Affine m, Rect r)
    {
        if (!m.Set)
        {
            return r;
        }
        (float x0, float y0) = m.Point(r.X, r.Y);
        float x1 = x0, y1 = y0;
        for (int j = 1; j < 4; j++)
        {
            float px = (j & 1) != 0 ? r.X + r.W : r.X;
            float py = (j & 2) != 0 ? r.Y + r.H : r.Y;
            (float x, float y) = m.Point(px, py);
            x0 = MathF.Min(x0, x);
            y0 = MathF.Min(y0, y);
            x1 = MathF.Max(x1, x);
            y1 = MathF.Max(y1, y);
        }
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    public static void TestMovedClip()
    {
        Rect r = new Rect(10, 20, 100, 50);
        (Rect got, Affine m) = MovedClip(r, Translation(5, -8));
        Assert.True(got == new Rect(15, 12, 100, 50) && !m.Set, $"moved: {got}, left {m.Set}");
        (got, m) = MovedClip(r, default);
        Assert.True(got == r && !m.Set, $"untransformed: {got}, left {m.Set}");
        foreach (Affine t in new[] { Scaling(2, 2), Rotation(10), Translation(5, 5).Mul(Scaling(1.5f, 1)) })
        {
            (got, Affine left) = MovedClip(r, t);
            Assert.True(got == r && left == t, $"{t.A}, {t.D}: {got}, left {left.Set}, want the clip as it was");
        }
    }

    /// <summary>
    /// TestScaledClipFolds checks that a clip nothing masks, scaled along its
    /// axes and moved, is the rectangle of the frame it is mapped to, its
    /// corners scaled with it, and that the transforms a rectangle with
    /// corners cannot take stay with the clip (#3340).
    /// </summary>
    public static void TestScaledClipFolds()
    {
        Rect card = new Rect(10, 20, 100, 50);
        // A card scaled around its corner, as an animation shrinks it.
        Affine m = Translation(10, 20).Mul(Scaling(0.75f, 0.75f)).Mul(Translation(-10, -20));
        Op o = MovedClipOp(new Op { Kind = Kind.OpPushClip, Rect = card, Radii = T.R4(12), Continuous = true, Transform = m });
        Assert.True(!o.Transform.Set && o.Rect == m.Bounds(card) && o.Rect == new Rect(10, 20, 75, 37.5f) &&
            o.Radii == T.R4(9) && o.Continuous, $"a rounded clip scaled uniformly: {o.Transform.Set}");
        // A square one scaled along one axis only, as an overscroll stretches.
        o = MovedClipOp(new Op { Kind = Kind.OpPushClip, Rect = card, Transform = Translation(3, 4).Mul(Scaling(1, 1.25f)) });
        Assert.True(!o.Transform.Set && o.Rect == new Rect(13, 29, 100, 62.5f), $"a square clip stretched: {o.Rect}");
        (string name, Op op)[] cases =
        [
            ("rounded, stretched", new Op { Rect = card, Radii = new Vector4(0, 0, 4, 0), Transform = Scaling(1, 1.25f) }),
            ("flipped", new Op { Rect = card, Transform = Scaling(-1, 1) }),
            ("turned", new Op { Rect = card, Transform = Rotation(180) }),
            ("skewed", new Op { Rect = card, Transform = Matrix(1, 0, 0.2f, 1, 0, 0) }),
            ("in perspective", new Op { Rect = card, Transform = Projective(0.5f, 0, 0, 0.5f, 0, 0, 0.001f, 0) }),
            ("masked by a gradient", new Op { Rect = card, Transform = Scaling(2, 2), Paint = Paint.PaintRadial }),
            ("masked by an image", new Op { Rect = card, Transform = Scaling(2, 2), Image = new Image() }),
        ];
        foreach ((string name, Op opIn) in cases)
        {
            Op op = opIn;
            op.Kind = Kind.OpPushClip;
            Op moved = MovedClipOp(op);
            Assert.True(moved.Rect == op.Rect && moved.Radii == op.Radii && moved.Transform == op.Transform,
                $"{name}: moved {moved.Rect.X}, want the clip as it was");
        }
        // A clip folded reshapes none around it; one not folded does.
        var s = new Scene();
        Assert.False(Reshaped(s, new Op { Kind = Kind.OpPushClip, Rect = card, Radii = T.R4(12), Transform = m }),
            "a clip scaled uniformly reshapes those around it");
        Assert.True(Reshaped(s, new Op { Kind = Kind.OpPushClip, Rect = card, Radii = T.R4(12), Transform = Scaling(1, 2) }),
            "a rounded clip stretched reshapes none around it");
        Assert.True(Reshaped(s, new Op { Kind = Kind.OpFill, Rect = card, Transform = m }),
            "a fill scaled reshapes none around it");
    }

    /// <summary>
    /// A plane turned in perspective around a point far from its origin can
    /// have the origin behind the viewer, past the horizon, while what is
    /// drawn around that point is in front (#1406). Moving the turn there
    /// keeps the sign of the divisor: what is in front stays in front, under
    /// the map and under its inverse, and its bounds are its own.
    /// </summary>
    public static void TestAffineKeepsWhatIsInFront()
    {
        // Turned 75 degrees about the horizontal axis, its top toward the
        // viewer, seen from 600: w = 1 + y·sin(75°)/600 around the turn's own
        // origin, which (62, 650) moves to (0, 0) and back.
        double s = Math.Sin(-75 * Math.PI / 180);
        double c = Math.Cos(-75 * Math.PI / 180);
        Affine turn = Projective(1, 0, 0, (float)c, 0, 0, 0, (float)(-s / 600));
        Affine m = Translation(62, 650).Mul(turn).Mul(Translation(-62, -650));
        Assert.True(m.Behind && m.W(0, 0) < 0, $"the origin, behind the viewer, has w {m.W(0, 0)}");
        Rect card = new Rect(24, 612, 76, 76);
        (float px, float py)[] points = [(24, 612), (100, 612), (24, 688), (100, 688), (62, 650)];
        foreach ((float px, float py) in points)
        {
            float w = m.W(px, py);
            Assert.True(w > 0, $"({px}, {py}) of the card is behind the viewer: w {w}");
            // Where it shows: as the turn has it around its own origin.
            (float sx, float sy) = m.Point(px, py);
            (float wx, float wy) = turn.Point(px - 62, py - 650);
            Assert.Near(wx + 62, sx, 1e-3, $"({px}, {py}) x");
            Assert.Near(wy + 650, sy, 1e-3, $"({px}, {py}) y");
        }
        Rect b = m.Bounds(card);
        Assert.True(b.W <= 2 * card.W && b.H <= card.H && b.X >= card.X - card.W && b.Y >= card.Y,
            $"the card shows within {b.X}, {b.Y}, {b.W}, {b.H}");
        (Affine inv, bool ok) = m.Inverse();
        Assert.True(ok, "no inverse");
        (float mx, float my) = m.Point(80, 640);
        float wInv = inv.W(mx, my);
        Assert.True(wInv > 0, $"the inverse puts what the card shows behind the viewer: w {wInv}");
        (float lx, float ly) = inv.Point(mx, my);
        Assert.Near(80, lx, 1e-2, "there and back, x");
        Assert.Near(640, ly, 1e-2, "there and back, y");
        // Composed with more, the sign holds: scaled, and in pixels.
        Affine p = Scaling(2, 2).Mul(m);
        Assert.True(p.Behind && p.W(62, 650) > 0, $"scaled, the card's center has w {p.W(62, 650)}");
        p = m.Pixels(2);
        Assert.True(p.Behind && p.W(124, 1300) > 0, $"in pixels, the card's center has w {p.W(124, 1300)}");
        // Moved back to its own origin, the origin is in front again.
        Affine back = Translation(-62, -650).Mul(m).Mul(Translation(62, 650));
        Assert.True(!back.Behind && Math.Abs((double)(back.H - turn.H)) <= 1e-6, $"moved back, {back.Behind}");
        // All of a plane behind the viewer, w = -1 everywhere: nothing shows.
        Affine near = Projective(1, 0, 0, 1, 0, 0, 0, 0.001f);
        p = near.Mul(Projective(1, 0, 0, 1, 0, -2000, 0, -0.001f));
        Assert.True(p == Affine.Singular, $"all behind the viewer, {p.Behind}");
    }

    /// <summary>
    /// Reshaped tells drawing a transform only moves from drawing it scales or
    /// turns, its own transform or its glyphs', as of an effect masked by
    /// glyphs, which draws them with their transforms too.
    /// </summary>
    public static void TestReshaped()
    {
        var s = new Scene();
        s.Glyphs.AddRange(
        [
            new Glyph { W = 8, H = 12 },
            new Glyph { W = 8, H = 12, Transform = Rotation(3) },
            new Glyph { W = 8, H = 12, Transform = Translation(0.5f, 0.25f) },
        ]);
        s.Effects.AddRange(
        [
            new EffectOp { Glyphs = new IntPoint(0, 1) },
            new EffectOp { Glyphs = new IntPoint(1, 2) },
            new EffectOp { Glyphs = new IntPoint(2, 3) },
        ]);
        (string name, Op op, bool want)[] cases =
        [
            ("fill moved", new Op { Kind = Kind.OpFill, Transform = Translation(0, -1.27f) }, false),
            ("fill turned", new Op { Kind = Kind.OpFill, Transform = Rotation(3) }, true),
            ("fill scaled", new Op { Kind = Kind.OpFill, Transform = Matrix(2, 0, 0, 2, 0, 0) }, true),
            ("glyphs moved", new Op { Kind = Kind.OpGlyphs, Start = 0, End = 1, Transform = Translation(0, -2.54f) }, false),
            ("glyph moved", new Op { Kind = Kind.OpGlyphs, Start = 2, End = 3 }, false),
            ("glyph turned", new Op { Kind = Kind.OpGlyphs, Start = 0, End = 2, Transform = Translation(0, -2.54f) }, true),
            ("effect moved", new Op { Kind = Kind.OpEffect, Start = 0, Transform = Translation(0.5f, 0) }, false),
            ("effect's glyph moved", new Op { Kind = Kind.OpEffect, Start = 2, Transform = Translation(0.5f, 0) }, false),
            ("effect's glyph turned", new Op { Kind = Kind.OpEffect, Start = 1, Transform = Translation(0.5f, 0) }, true),
        ];
        foreach ((string name, Op op, bool want) in cases)
        {
            Assert.Equal(want, Reshaped(s, op), $"{name}: Reshaped");
        }
    }

    /// <summary>
    /// TestAffineVectorAt checks how far a map moves a vector: as the linear
    /// part of an affine map, and as the difference of two points of a
    /// projective one.
    /// </summary>
    public static void TestAffineVectorAt()
    {
        (float x, float y) = default(Affine).VectorAt(0, 0, 3, 4);
        Assert.True(x == 3 && y == 4, $"VectorAt of nothing = ({x}, {y})");
        // An affine map's vector ignores its translation.
        (x, y) = Translation(10, 20).Mul(Scaling(2, 3)).VectorAt(5, 5, 3, 4);
        Assert.True(x == 6 && y == 12, $"VectorAt of an affine map = ({x}, {y}), want (6, 12)");
        // A projective one moves each vector by where it lands.
        Affine m = Projective(1, 0, 0, 1, 0, 0, 0.5f, 0);
        (x, y) = m.VectorAt(0, 0, 1, 0);
        Assert.Near(2.0 / 3, x, 1e-4, "VectorAt of a projective map x");
        Assert.Equal(0, y, "VectorAt of a projective map y");
    }

    /// <summary>
    /// TestClipShapeOf checks what a clip op becomes: its rectangle as MovedClip
    /// moves it, its gradient and stops, and its image mask.
    /// </summary>
    public static void TestClipShapeOf()
    {
        var stops = new List<Stop>
        {
            new(new Color(10, 0, 0, 255), 0.1f),
            new(new Color(20, 0, 0, 255), 0.5f),
            new(new Color(30, 0, 0, 255), 0.9f),
        };

        // A plain clip.
        Op op = new Op { Kind = Kind.OpPushClip, Rect = new Rect(1, 2, 10, 10) };
        ClipShape c = ClipShapeOf(op, stops);
        Assert.True(c.Rect == op.Rect && c.Paint == Paint.PaintSolid && !c.Masks() && c.Stops.Count == 0,
            "ClipShapeOf of a plain clip");

        // A transform that only moves the clip moves its rectangle.
        op = new Op { Kind = Kind.OpPushClip, Rect = new Rect(0, 0, 10, 10), Transform = Translation(5, 7) };
        c = ClipShapeOf(op, stops);
        Assert.True(c.Rect == new Rect(5, 7, 10, 10) && !c.Transform.Set, "ClipShapeOf of a moved clip");
        // One that scales it is folded into its rectangle (MovedClipOp).
        op = new Op { Kind = Kind.OpPushClip, Rect = new Rect(0, 0, 10, 10), Transform = Scaling(2, 2) };
        c = ClipShapeOf(op, stops);
        Assert.True(c.Rect == new Rect(0, 0, 20, 20) && !c.Transform.Set, "ClipShapeOf of a scaled clip");
        // Unless a gradient masks it: that stays with the clip.
        op = new Op { Kind = Kind.OpPushClip, Rect = new Rect(0, 0, 10, 10), Transform = Scaling(2, 2), Paint = Paint.PaintLinear };
        c = ClipShapeOf(op, stops);
        Assert.True(c.Rect == op.Rect && c.Transform.Set, "ClipShapeOf of a scaled gradient clip");

        // A gradient of stops takes its part of the scene's stops.
        op = new Op
        {
            Kind = Kind.OpPushClip, Rect = new Rect(0, 0, 10, 10),
            Paint = Paint.PaintLinearStops, Color = new Color(1, 2, 3, 255), Color2 = new Color(4, 5, 6, 255),
            Stops = new IntPoint(1, 3),
        };
        c = ClipShapeOf(op, stops);
        Assert.True(c.Paint == Paint.PaintLinearStops && c.Color == op.Color && c.Color2 == op.Color2 &&
            c.Stops.Count == 2 && c.Stops[0].At == 0.5f && c.Stops[1].At == 0.9f,
            "ClipShapeOf of a gradient");
        // A range past the stops, or backwards, masks nothing.
        op.Stops = new IntPoint(1, 100);
        c = ClipShapeOf(op, stops);
        Assert.Equal(0, c.Stops.Count, "ClipShapeOf of stops past the end");
        op.Stops = new IntPoint(2, 1);
        c = ClipShapeOf(op, stops);
        Assert.Equal(0, c.Stops.Count, "ClipShapeOf of backwards stops");

        // An image masks the clip as it was.
        Image img = new Image();
        op = new Op { Kind = Kind.OpPushClip, Rect = new Rect(0, 0, 10, 10), Image = img, Src = new Rect(1, 2, 3, 4) };
        c = ClipShapeOf(op, new List<Stop>());
        Assert.True(ReferenceEquals(c.Mask, img) && c.MaskSrc == op.Src && c.Masks(), "ClipShapeOf of a masked clip");
    }

    /// <summary>
    /// TestClipShapeSame checks what makes two clips the same: every field,
    /// the stops by what they hold.
    /// </summary>
    public static void TestClipShapeSame()
    {
        ClipShape baseClip = new ClipShape
        {
            Rect = new Rect(1, 2, 3, 4), Radii = new Vector4(1, 2, 3, 4),
            Transform = Translation(5, 6), Continuous = true,
            Paint = Paint.PaintLinearStops, Gradient = new Vector4(1, 2, 3, 4),
            Color = new Color(1, 2, 3, 255), Color2 = new Color(4, 5, 6, 255),
            Stops = new StopSlice(new List<Stop> { new(new Color(7, 8, 9, 255), 0.5f) }, 0, 1),
        };
        ClipShape same = baseClip;
        same.Stops = new StopSlice(new List<Stop>(baseClip.Stops.List!), baseClip.Stops.Start, baseClip.Stops.Count);
        Assert.True(baseClip.Same(in same), "the same clip is not the same");
        // Each field apart makes it another. Go mutates &c through a pointer;
        // the port's mutators return the changed copy.
        (string name, Func<ClipShape, ClipShape> mutate)[] mutations =
        [
            ("rect", static (ClipShape c) => { c.Rect.X++; return c; }),
            ("radii", static (ClipShape c) => { c.Radii.X++; return c; }),
            ("transform", static (ClipShape c) => { c.Transform = Scaling(2, 2); return c; }),
            ("continuous", static (ClipShape c) => { c.Continuous = false; return c; }),
            ("paint", static (ClipShape c) => { c.Paint = Paint.PaintSolid; return c; }),
            ("gradient", static (ClipShape c) => { c.Gradient.X++; return c; }),
            ("color", static (ClipShape c) => { c.Color.R++; return c; }),
            ("color2", static (ClipShape c) => { c.Color2.R++; return c; }),
            ("stops", static (ClipShape c) => { c.Stops = new StopSlice([new Stop(new Color(7, 8, 9, 255), 0.6f)], 0, 1); return c; }),
            ("mask", static (ClipShape c) => { c.Mask = new Image(); return c; }),
        ];
        foreach ((string name, Func<ClipShape, ClipShape> mutate) in mutations)
        {
            ClipShape c = baseClip;
            c.Stops = new StopSlice(new List<Stop>(baseClip.Stops.List!), baseClip.Stops.Start, baseClip.Stops.Count);
            c = mutate(c);
            Assert.False(baseClip.Same(in c), $"a clip with another {name} is the same");
        }
    }
}
