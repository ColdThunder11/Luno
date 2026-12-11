// Ported from MyGo (MIT), internal/scene/damage_test.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class DamageTests
{
    /// <summary>
    /// TestDamageOfNestedTransformedClip checks that a clip under a
    /// transform that turns it, nested in a rounded one, changes all the
    /// rounded one cuts as it comes and goes: the GPU's renderers then cut the
    /// outer clip with a mask rather than in the shader, at its edges a unit in
    /// the last place apart. A clip only moved changes nothing around it, as
    /// the renderers cut it as any other.
    /// </summary>
    public static void TestDamageOfNestedTransformedClip()
    {
        Op outer = new Op { Kind = OpKind.PushClip, Rect = new Rect(10, 10, 150, 150), Radii = Uniform(8) };
        Op corner = new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 20, 20), Color = new Color { R = 255, A = 255 } };
        Op[] nested =
        [
            new Op { Kind = OpKind.PushClip, Rect = new Rect(0, 0, 40, 40), Transform = Translation(100, 100).Mul(Rotation(10)) },
            new Op { Kind = OpKind.Fill, Rect = new Rect(100, 100, 20, 20), Color = new Color { G = 255, A = 255 } },
            new Op { Kind = OpKind.PopClip },
        ];
        Scene without = T.Scene(200, 200, outer, corner, new Op { Kind = OpKind.PopClip });
        Scene with = T.Scene(200, 200,
            [outer, corner, .. nested, new Op { Kind = OpKind.PopClip }]);
        foreach ((Scene from, Scene to) in new[] { (without, with), (with, without) })
        {
            Differ d = new Differ { Reach = 2 };
            d.Diff(from);
            d.Remember(from);
            (List<IntRect> damage, bool ok) = d.Diff(to);
            Assert.True(ok, "no damage found");
            // The fill in the outer clip's corner, which the inner clip
            // does not reach.
            IntRect at = IntRect.Rect(10, 10, 30, 30);
            bool hit = false;
            foreach (IntRect r in damage)
            {
                hit = hit || at.In(r);
            }
            Assert.True(hit, $"{from.Ops.Count} to {to.Ops.Count} ops: damage {Describe(damage)} misses {at}");
        }
        nested[0].Transform = Translation(100.5f, 100.25f);
        with = T.Scene(200, 200, [outer, corner, .. nested, new Op { Kind = OpKind.PopClip }]);
        Differ d2 = new Differ { Reach = 2 };
        d2.Diff(without);
        d2.Remember(without);
        (List<IntRect> damage2, _) = d2.Diff(with);
        foreach (IntRect r in damage2)
        {
            Assert.False(r.Overlaps(IntRect.Rect(10, 10, 30, 30)),
                $"a clip only moved coming: damage {Describe(damage2)} reaches the outer clip's corner");
        }
    }

    /// <summary>
    /// TestDamageOfClipInRoundedCorners checks that a clip reaching into the
    /// corners of a rounded one changes all the rounded one cuts as it comes
    /// and goes, which the GPU's renderers then cut with a mask (#1418), and
    /// that one away from them changes only what it cuts.
    /// </summary>
    public static void TestDamageOfClipInRoundedCorners()
    {
        Op outer = new Op { Kind = OpKind.PushClip, Rect = new Rect(10, 10, 150, 150), Radii = Uniform(8) };
        Op corner = new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 20, 20), Color = new Color { R = 255, A = 255 } };
        Op[] Nested(Rect r) =>
        [
            new Op { Kind = OpKind.PushClip, Rect = r },
            new Op { Kind = OpKind.Fill, Rect = r, Color = new Color { G = 255, A = 255 } },
            new Op { Kind = OpKind.PopClip },
        ];
        Scene without = T.Scene(200, 200, outer, corner, new Op { Kind = OpKind.PopClip });
        IntRect at = IntRect.Rect(10, 10, 30, 30);
        (Rect r, bool corners)[] cases =
        [
            (new Rect(10, 120, 150, 40), true),
            (new Rect(60, 60, 40, 40), false),
        ];
        foreach ((Rect r, bool corners) in cases)
        {
            Scene with = T.Scene(200, 200, [outer, corner, .. Nested(r), new Op { Kind = OpKind.PopClip }]);
            foreach ((Scene from, Scene to) in new[] { (without, with), (with, without) })
            {
                Differ d = new Differ { Reach = 2 };
                d.Diff(from);
                d.Remember(from);
                (List<IntRect> damage, bool ok) = d.Diff(to);
                Assert.True(ok, "no damage found");
                bool hit = false;
                foreach (IntRect rect in damage)
                {
                    hit = hit || rect.Overlaps(at);
                }
                Assert.Equal(corners, hit,
                    $"clip {r}, {from.Ops.Count} to {to.Ops.Count} ops: damage {Describe(damage)} reaches {at}: {hit}");
            }
        }
    }

    /// <summary>
    /// A masked clip changes all it cuts when its mask changes: the stops of
    /// its gradient, or the pixels of its image; and nothing when they are the
    /// same, in another frame's scene.
    /// </summary>
    public static void TestDamageOfMaskedClip()
    {
        Image img = NewImageRGBA(4, 4, new byte[64]);
        Scene Build(byte alpha)
        {
            var s = new Scene { Width = 100, Height = 100 };
            s.Stops.Add(new Stop(new Color { A = alpha }, 0));
            s.Stops.Add(new Stop(new Color(), 1));
            s.Ops.AddRange(
            [
                new Op { Kind = OpKind.PushClip, Rect = new Rect(10, 10, 40, 40), Paint = Paint.LinearStops, Gradient = new Vector4(10, 10, 50, 10), Stops = new IntPoint(0, 2) },
                new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 40, 40), Color = new Color { R = 255, A = 255 } },
                new Op { Kind = OpKind.PopClip },
                new Op { Kind = OpKind.PushClip, Rect = new Rect(60, 60, 4, 4), Image = img, Src = new Rect(0, 0, 4, 4) },
                new Op { Kind = OpKind.Fill, Rect = new Rect(60, 60, 4, 4), Color = new Color { G = 255, A = 255 } },
                new Op { Kind = OpKind.PopClip },
            ]);
            return s;
        }
        Differ d = new Differ { Reach = 1 };
        d.Diff(Build(255));
        d.Remember(Build(255));
        (List<IntRect> damage, bool ok) = d.Diff(Build(255));
        Assert.True(ok && damage.Count == 0, $"the same masks: damage {Describe(damage)}, {ok}");
        d.Remember(Build(255));
        (damage, ok) = d.Diff(Build(128));
        Assert.True(ok && damage.Count == 1 && IntRect.Rect(10, 10, 50, 50).In(damage[0]), $"other stops: damage {Describe(damage)}, {ok}");
        d.Remember(Build(128));
        img.Changed();
        (damage, ok) = d.Diff(Build(128));
        Assert.True(ok && damage.Count == 1 && IntRect.Rect(60, 60, 64, 64).In(damage[0]), $"the image changed: damage {Describe(damage)}, {ok}");
    }

    /// <summary>
    /// An effect painting quads (EffectOp.Instances) damages where it paints
    /// when a quad's data changes, though the scene reuses its words next
    /// frame (Words), and nothing when the quads stay the same.
    /// </summary>
    public static void TestDamageOfInstances()
    {
        Effect fx = new Effect { Name = "quads" };
        var words = new List<uint>(new uint[2 * (EffectOp.InstanceHead + 1)]);
        Scene Build(float data)
        {
            Rect[] quads = [new Rect(10, 10, 20, 20), new Rect(50, 40, 20, 20)];
            for (int i = 0; i < quads.Length; i++)
            {
                int at = i * (EffectOp.InstanceHead + 1);
                float[] values = [quads[i].X, quads[i].Y, quads[i].W, quads[i].H, quads[i].W, quads[i].H, data];
                for (int k = 0; k < values.Length; k++)
                {
                    words[at + k] = T.Bits(values[k]);
                }
            }
            var s = new Scene { Width = 100, Height = 100 };
            s.Words = words;
            s.Ops.Add(new Op { Kind = OpKind.Effect, Rect = new Rect(10, 10, 60, 50) });
            s.Effects.Add(new EffectOp { Effect = fx, Instances = new ListSlice<uint>(words, 0, words.Count), InstanceWords = EffectOp.InstanceHead + 1 });
            return s;
        }
        Differ d = new Differ { Reach = 1 };
        d.Diff(Build(1));
        d.Remember(Build(1));
        (List<IntRect> damage, bool ok) = d.Diff(Build(1));
        Assert.True(ok && damage.Count == 0, $"the same quads: damage {Describe(damage)}, {ok}");
        d.Remember(Build(1));
        (damage, ok) = d.Diff(Build(2));
        Assert.True(ok && damage.Count == 1 && IntRect.Rect(10, 10, 70, 60).In(damage[0]), $"other data: damage {Describe(damage)}, {ok}");
    }

    /// <summary>
    /// Invalidating the differ, or releasing it, makes the next Diff find that
    /// everything changed.
    /// </summary>
    public static void TestDifferInvalidateRelease()
    {
        Scene Build()
        {
            return T.Scene(100, 100,
                new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 20, 20), Color = new Color { R = 255, A = 255 } });
        }
        Differ d = new Differ { Reach = 1 };
        d.Diff(Build());
        d.Remember(Build());
        (List<IntRect> damage, bool ok) = d.Diff(Build());
        Assert.True(ok && damage.Count == 0, $"the same scene twice: damage {Describe(damage)}, {ok}");
        d.Invalidate();
        (_, ok) = d.Diff(Build());
        Assert.False(ok, "Invalidate left the last scene good");
        d.Diff(Build());
        d.Remember(Build());
        d.Release();
        (_, ok) = d.Diff(Build());
        Assert.False(ok, "Release left the last scene good");
    }

    /// <summary>
    /// Match says which of the last scene's ops the scene's ops stand for:
    /// those the scenes share, and none for what one has alone.
    /// </summary>
    public static void TestDifferMatch()
    {
        Op Op(byte c) => new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 20, 20), Color = new Color { R = c, A = 255 } };
        Scene last = T.Scene(100, 100, Op(1), Op(2), Op(3), Op(4), Op(5));
        Scene next = T.Scene(100, 100, Op(1), Op(2), Op(9), Op(4), Op(5));
        Differ d = new Differ { Reach = 1 };
        d.Diff(last);
        d.Remember(last);
        (_, bool ok) = d.Diff(next);
        Assert.True(ok, "no damage found");
        // Scenes of as many ops: each op stands for the one in its place.
        int i;
        bool found;
        for (int j = 0; j < 5; j++)
        {
            (i, found) = d.Match(j);
            Assert.True(found && i == j, $"Match({j}) = ({i}, {found})");
        }
        (i, found) = d.Match(5);
        Assert.False(found || i != 0, $"Match past the end = ({i}, {found})");

        // An op prepended: the shared tail stands for the same ops, the new
        // one for none.
        Scene prepended = T.Scene(100, 100, Op(9), Op(1), Op(2), Op(3), Op(4), Op(5));
        d.Remember(last);
        (_, ok) = d.Diff(prepended);
        Assert.True(ok, "no damage found");
        (i, found) = d.Match(0);
        Assert.False(found, "the new op stands for one of the last scene's");
        for (int j = 1; j < 6; j++)
        {
            (i, found) = d.Match(j);
            Assert.True(found && i == j - 1, $"Match({j}) = ({i}, {found}), want ({j - 1}, true)");
        }
    }

    /// <summary>
    /// Bounds says where each operation of the scene draws, within the clips
    /// around it, out to the renderer's reach.
    /// </summary>
    public static void TestDifferBounds()
    {
        Scene s = T.Scene(100, 100,
            new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 20, 20), Color = new Color { R = 255, A = 255 } },
            new Op { Kind = OpKind.PushClip, Rect = new Rect(10, 10, 40, 40) },
            new Op { Kind = OpKind.Fill, Rect = new Rect(0, 0, 100, 100), Color = new Color { G = 255, A = 255 } },
            new Op { Kind = OpKind.PopClip });
        Differ d = new Differ { Reach = 2 };
        d.Diff(s);
        List<IntRect> bounds = d.Bounds();
        Assert.Equal(4, bounds.Count, $"Bounds = {bounds.Count} rectangles");
        Assert.True(bounds[0] == IntRect.Rect(8, 8, 32, 32), $"the fill's bounds = {bounds[0]}, want (8, 8, 32, 32)");
        Assert.True(bounds[1] == IntRect.Rect(8, 8, 52, 52), $"the clip's bounds = {bounds[1]}, want (8, 8, 52, 52)");
        Assert.True(bounds[2] == IntRect.Rect(8, 8, 52, 52), $"the clipped fill's bounds = {bounds[2]}, want (8, 8, 52, 52)");
        Assert.True(bounds[3].Empty(), $"the pop's bounds = {bounds[3]}, want none");
    }

    /// <summary>
    /// AddBackdrops grows damage to hold the backdrops of the effects it meets:
    /// an effect reads its backdrop whole, so what is redrawn around it must
    /// hold all of it.
    /// </summary>
    public static void TestDifferAddBackdrops()
    {
        Effect fx = new Effect { Name = "glass", Backdrop = true };
        Effect plain = new Effect { Name = "plain" };
        Scene Build(EffectOp[] effects)
        {
            var s = T.Scene(100, 100,
                new Op { Kind = OpKind.Fill, Rect = new Rect(0, 0, 100, 100), Color = new Color { R = 255, A = 255 } },
                new Op { Kind = OpKind.Effect, Rect = new Rect(40, 40, 20, 20), Start = 0, End = 1 });
            s.Effects.AddRange(effects);
            return s;
        }
        Scene s = Build([new EffectOp { Effect = fx, Blur = 1 }]);
        Differ d = new Differ { Reach = 1 };
        d.Diff(s);

        // Damage overlapping the backdrop grows to hold it, at a blur of 1
        // four pixels around the effect.
        List<IntRect> got = d.AddBackdrops(s, new List<IntRect> { IntRect.Rect(48, 48, 52, 52) });
        Assert.True(got.Count == 1 && IntRect.Rect(36, 36, 64, 64).In(got[0]), $"AddBackdrops = {Describe(got)}, want the backdrop's area");
        // Damage apart from it stays as it is.
        got = d.AddBackdrops(s, new List<IntRect> { IntRect.Rect(0, 0, 10, 10) });
        Assert.True(got.Count == 1 && got[0] == IntRect.Rect(0, 0, 10, 10), $"AddBackdrops apart from the backdrop = {Describe(got)}");
        // An effect that reads no backdrop adds nothing.
        s = Build([new EffectOp { Effect = plain }]);
        d.Diff(s);
        got = d.AddBackdrops(s, new List<IntRect> { IntRect.Rect(48, 48, 52, 52) });
        Assert.True(got.Count == 1 && got[0] == IntRect.Rect(48, 48, 52, 52), $"AddBackdrops of a plain effect = {Describe(got)}");
        // No effects, or no damage: nothing to add.
        got = d.AddBackdrops(Build([]), new List<IntRect> { IntRect.Rect(48, 48, 52, 52) });
        Assert.Equal(1, got.Count, "AddBackdrops without effects");
        got = d.AddBackdrops(s, new List<IntRect>());
        Assert.Equal(0, got.Count, "AddBackdrops without damage");
    }

    /// <summary>TestOutsetEdges checks the box of pixels an op's edge reaches over.</summary>
    public static void TestOutsetEdges()
    {
        IntRect r = Differ.OutsetEdges(10.2f, 10.2f, 20.7f, 20.7f, 2);
        Assert.True(r == IntRect.Rect(8, 8, 23, 23), $"outsetEdges = {r}, want (8, 8, 23, 23)");
        r = Differ.OutsetEdges(10.5f, 10.5f, 10.5f, 10.5f, 0);
        Assert.True(r == IntRect.Rect(10, 10, 11, 11), $"outsetEdges of a point = {r}, want (10, 10, 11, 11)");
    }

    internal static string Describe(List<IntRect> rects)
    {
        var parts = new List<string>();
        foreach (IntRect r in rects)
        {
            parts.Add(r.ToString());
        }
        return "[" + string.Join(" ", parts) + "]";
    }
}
