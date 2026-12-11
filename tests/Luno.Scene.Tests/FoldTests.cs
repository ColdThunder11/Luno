// Ported from MyGo (MIT), internal/scene/fold_test.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class FoldTests
{
    public static void TestFoldTranslations()
    {
        Affine m = Translation(10, 20), between = Translation(0.5f, 1);
        var s = new Scene { Width = 100, Height = 100 };
        s.Glyphs.AddRange([new Glyph { X = 3.4f, Y = 5.6f }, new Glyph { X = 1, Y = 1 }]);
        s.Ops.AddRange(
        [
            new Op { Kind = Kind.OpFill, Rect = new Rect(1, 2, 3, 4), Paint = Paint.PaintLinear, Gradient = new Vector4(0, 0, 3, 4), Transform = m },
            new Op { Kind = Kind.OpFill, Rect = new Rect(0, 0, 3, 4), Paint = Paint.PaintStripes, Gradient = new Vector4(1, 0, 2, 4), Transform = between },
            new Op { Kind = Kind.OpShadow, Rect = new Rect(0, 0, 5, 5), Cast = new Rect(1, 0, 4, 4), Transform = m },
            new Op { Kind = Kind.OpGlyphs, Start = 0, End = 1, Paint = Paint.PaintConic, Gradient = new Vector4(1, 1, 2, 0), Transform = m },
            new Op { Kind = Kind.OpGlyphs, Start = 1, End = 2, Transform = between },
            new Op { Kind = Kind.OpImage, Rect = new Rect(0, 0, 2, 2), Transform = m },
            new Op { Kind = Kind.OpImage, Rect = new Rect(0, 0, 2, 2), Transform = between },
            new Op { Kind = Kind.OpPushClip, Rect = new Rect(0, 0, 50, 50), Transform = m },
            new Op { Kind = Kind.OpFill, Rect = new Rect(0, 0, 3, 4), Transform = m.Mul(Rotation(10)) },
            new Op { Kind = Kind.OpPopClip },
            new Op { Kind = Kind.OpPushClip, Rect = new Rect(0, 0, 50, 50), Transform = m.Mul(Rotation(10)) },
            new Op { Kind = Kind.OpPopClip },
            new Op { Kind = Kind.OpFill, Rect = new Rect(0, 0, 4, 4), Paint = Paint.PaintRadial, Gradient = new Vector4(2, 1, 3, 0), Transform = m },
        ]);
        var f = new TranslationFolder();
        Assert.True(ReferenceEquals(f.Fold(s), s), "folded before FoldTranslations");
        TranslationFolder.FoldTranslations();
        Scene got = f.Fold(s);
        Op[] want =
        [
            new Op { Kind = Kind.OpFill, Rect = new Rect(11, 22, 3, 4), Paint = Paint.PaintLinear, Gradient = new Vector4(10, 20, 13, 24) },
            new Op { Kind = Kind.OpFill, Rect = new Rect(0.5f, 1, 3, 4), Paint = Paint.PaintStripes, Gradient = new Vector4(1, 0, 2, 4) },
            new Op { Kind = Kind.OpShadow, Rect = new Rect(10, 20, 5, 5), Cast = new Rect(11, 20, 4, 4) },
            new Op { Kind = Kind.OpGlyphs, Rect = new Rect(10, 20, 0, 0), Start = 0, End = 1, Paint = Paint.PaintConic, Gradient = new Vector4(11, 21, 2, 0) },
            s.Ops[4], // glyphs between pixels
            new Op { Kind = Kind.OpImage, Rect = new Rect(10, 20, 2, 2) },
            s.Ops[6], // an image between pixels
            new Op { Kind = Kind.OpPushClip, Rect = new Rect(10, 20, 50, 50) }, // a clip's edges are computed where they fall
            s.Ops[8], s.Ops[9], s.Ops[10], s.Ops[11],
            new Op { Kind = Kind.OpFill, Rect = new Rect(10, 20, 4, 4), Paint = Paint.PaintRadial, Gradient = new Vector4(12, 21, 3, 0) }, // its radius kept
        ];
        for (int i = 0; i < want.Length; i++)
        {
            Assert.True(got.Ops[i] == want[i], $"op {i}: {got.Ops[i].Kind}, differs from the op wanted");
        }
        Assert.True(got.Glyphs[0].X == 13 && got.Glyphs[0].Y == 26 && got.Glyphs[1] == s.Glyphs[1], "glyphs");
        Assert.True(s.Ops[0].Transform == m && s.Glyphs[0].X == 3.4f, "folding changed the scene");
        Scene plain = T.Scene(0, 0, s.Ops[8], s.Ops[10], s.Ops[11]);
        Assert.True(ReferenceEquals(f.Fold(plain), plain), "a scene without translations was copied");
    }

    // Package ui calls FoldTranslations wherever it makes a translation, on
    // any goroutine, while renderers fold on theirs; Go runs this test with
    // goroutines under -race. The port is single-threaded, like the package,
    // and exercises the same path.
    public static void TestFoldTranslationsConcurrently()
    {
        Scene s = T.Scene(10, 10, new Op { Kind = Kind.OpFill, Rect = new Rect(0, 0, 1, 1), Transform = Translation(1, 0) });
        for (int i = 0; i < 4 * 100; i++)
        {
            TranslationFolder.FoldTranslations();
        }
        var f = new TranslationFolder();
        for (int i = 0; i < 100; i++)
        {
            f.Fold(s);
        }
        Assert.False(ReferenceEquals(f.Fold(s), s), "a translated fill not folded after FoldTranslations");
    }
}
