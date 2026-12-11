// Ported from MyGo (MIT), internal/scene/own_test.go.

using System.Collections.Generic;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;

namespace Luno.Scene.Tests;

internal static class OwnTests
{
    /// <summary>ownedBitmap returns the w×h bitmap a glyph of s shows, from its atlas.</summary>
    private static List<byte> OwnedBitmap(Scene s, Glyph g)
    {
        Atlas? a = s.MaskAtlas;
        if (g.Colored || g.Subpixel)
        {
            a = s.ColorAtlas;
        }
        var pix = new List<byte>();
        Atlas atlas = a!;
        for (int y = 0; y < g.VH; y++)
        {
            int i = ((g.V + y) * atlas.W + g.U) * atlas.BPP;
            for (int k = 0; k < g.UW * atlas.BPP; k++)
            {
                pix.Add(atlas.Pix[i + k]);
            }
        }
        return pix;
    }

    /// <summary>
    /// TestOwn checks that a scene given atlases of its own draws the bitmaps
    /// its glyphs showed, though the atlases it was painted with then hold
    /// others in their places, from atlases holding nothing else.
    /// </summary>
    public static void TestOwn()
    {
        Atlas mask = new Atlas(1, 64, 64), color = new Atlas(4, 64, 64);
        (ushort u, ushort v) Put(Atlas a, int w, int h, byte fill)
        {
            (int x, int y, bool ok) = a.Alloc(w, h);
            Assert.True(ok, "no room");
            a.Put(x, y, w, h, T.Repeat(fill, w * h * a.BPP), w * a.BPP);
            return ((ushort)x, (ushort)y);
        }
        // Others first, so that the scene's are not at the atlases' corners.
        Put(mask, 20, 20, 1);
        Put(color, 20, 20, 2);
        (ushort au, ushort av) = Put(mask, 9, 11, 30);
        (ushort bu, ushort bv) = Put(mask, 30, 5, 60);
        (ushort cu, ushort cv) = Put(color, 7, 7, 90);
        var s = new Scene { MaskAtlas = mask, ColorAtlas = color };
        s.Glyphs.AddRange(
        [
            new Glyph { U = au, V = av, UW = 9, VH = 11 },
            new Glyph { U = bu, V = bv, UW = 30, VH = 5 },
            new Glyph { U = cu, V = cv, UW = 7, VH = 7, Colored = true },
            new Glyph { U = au, V = av, UW = 9, VH = 11 }, // the first again
            new Glyph(),                                   // a glyph without pixels
        ]);
        var want = new List<List<byte>>();
        foreach (Glyph g in s.Glyphs)
        {
            want.Add(OwnedBitmap(s, g));
        }
        var o = new Owned();
        Assert.True(s.Own(o), "the bitmaps did not fit atlases of their own");
        Assert.True(ReferenceEquals(s.MaskAtlas, o.Mask) && ReferenceEquals(s.ColorAtlas, o.Color) &&
            !ReferenceEquals(o.Mask, mask) && !ReferenceEquals(o.Color, color),
            "the scene draws from the atlases it was painted with");
        // As another frame making room in them leaves them.
        mask.Reset();
        color.Reset();
        for (int i = 0; i < s.Glyphs.Count; i++)
        {
            Assert.True(T.SameBytes(OwnedBitmap(s, s.Glyphs[i]), want[i]),
                $"glyph {i} shows another bitmap from the scene's own atlas");
        }
        Assert.True(s.Glyphs[0].U == s.Glyphs[3].U && s.Glyphs[0].V == s.Glyphs[3].V,
            "a bitmap two glyphs show was copied twice");
        // No larger than they need: 31×6 and 10×12 padded, in 32 columns.
        Assert.True(o.Mask!.W == 32 && o.Mask!.H <= 24 && o.Color!.W == 16 && o.Color!.H <= 16,
            $"atlases of {o.Mask!.W}×{o.Mask!.H} and {o.Color!.W}×{o.Color!.H}");

        // Painted again with other glyphs of those sizes, the same atlas holds
        // those, as another generation of it.
        ulong gen = o.Mask.Generation();
        s.MaskAtlas = mask;
        s.ColorAtlas = color;
        (ushort du, ushort dv) = Put(mask, 9, 11, 120);
        (ushort eu, ushort ev) = Put(mask, 30, 5, 150);
        s.Glyphs.Clear();
        s.Glyphs.AddRange([new Glyph { U = du, V = dv, UW = 9, VH = 11 }, new Glyph { U = eu, V = ev, UW = 30, VH = 5 }]);
        Atlas kept = o.Mask;
        Assert.True(s.Own(o) && ReferenceEquals(s.MaskAtlas, kept) && kept.Generation() != gen,
            $"drawn again: the atlas reused {ReferenceEquals(s.MaskAtlas, kept)}, at generation {kept.Generation()} after {gen}");
        Assert.True(ReferenceEquals(s.ColorAtlas, color), "a scene without color glyphs took a color atlas of its own");
        Assert.True(T.SameBytes(OwnedBitmap(s, s.Glyphs[1]), new List<byte>(T.Repeat(150, 150))),
            "drawn again, it shows another bitmap");
    }

    /// <summary>
    /// TestOwnTooLarge checks that a scene whose bitmaps fit no atlas keeps the
    /// atlases it was painted with, its glyphs where they were.
    /// </summary>
    public static void TestOwnTooLarge()
    {
        Atlas mask = new Atlas { BPP = 1, W = 2 * Atlas.MaxAtlasSize, H = 4, Pix = new byte[2 * Atlas.MaxAtlasSize * 4] };
        var s = new Scene { MaskAtlas = mask };
        s.Glyphs.Add(new Glyph { U = 3, V = 1, UW = Atlas.MaxAtlasSize, VH = 2 });
        var o = new Owned();
        Assert.False(s.Own(o), "a bitmap wider than the largest atlas: owned");
        Assert.True(ReferenceEquals(s.MaskAtlas, mask) && s.Glyphs[0].U == 3 && s.Glyphs[0].V == 1,
            $"a bitmap wider than the largest atlas: owned, glyph at {s.Glyphs[0].U},{s.Glyphs[0].V}");
    }

    /// <summary>
    /// TestOwnStrayGlyph checks that a glyph beyond the atlas it names shows
    /// nothing, while the others keep their bitmaps.
    /// </summary>
    public static void TestOwnStrayGlyph()
    {
        Atlas mask = new Atlas(1, 16, 16);
        mask.Put(2, 3, 4, 4, T.Repeat(7, 16), 4);
        var s = new Scene { MaskAtlas = mask };
        s.Glyphs.AddRange(
        [
            new Glyph { U = 10, V = 10, UW = 8, VH = 8 },
            new Glyph { U = 2, V = 3, UW = 4, VH = 4 },
            new Glyph { U = 1, V = 1, UW = 2, VH = 2, Colored = true },
        ]);
        var o = new Owned();
        Assert.True(s.Own(o) && ReferenceEquals(s.MaskAtlas, o.Mask),
            "a glyph beyond its atlas kept the others from atlases of their own");
        Assert.True(s.Glyphs[0].UW == 0 && s.Glyphs[0].VH == 0,
            $"the glyph beyond its atlas shows {s.Glyphs[0].UW}×{s.Glyphs[0].VH} pixels");
        Assert.True(T.SameBytes(OwnedBitmap(s, s.Glyphs[1]), new List<byte>(T.Repeat(7, 16))),
            "the glyph within its atlas shows another bitmap");
        Assert.True(s.Glyphs[2].UW == 0 && s.ColorAtlas == null, "a glyph of an atlas the scene has not shows pixels");
    }

    /// <summary>
    /// TestOwnAgain checks that a scene painted again and again keeps its atlas
    /// while its bitmaps fit it and take a quarter of it or more, and takes
    /// another, with room to grow, when they do not.
    /// </summary>
    public static void TestOwnAgain()
    {
        Atlas mask = new Atlas(1, 256, 256);
        var all = new List<Glyph>();
        for (int i = 0; i < 40; i++)
        {
            (int x, int y, bool ok) = mask.Alloc(10, 10);
            Assert.True(ok, "no room");
            mask.Put(x, y, 10, 10, T.Repeat((byte)(i + 1), 100), 10);
            all.Add(new Glyph { U = (ushort)x, V = (ushort)y, UW = 10, VH = 10 });
        }
        var s = new Scene();
        var o = new Owned();
        Atlas Own(int n)
        {
            s.MaskAtlas = mask;
            s.Glyphs.Clear();
            s.Glyphs.AddRange(all.GetRange(0, n));
            Assert.True(s.Own(o), $"{n} bitmaps did not fit an atlas");
            for (int i = 0; i < s.Glyphs.Count; i++)
            {
                Assert.True(T.SameBytes(OwnedBitmap(s, s.Glyphs[i]), new List<byte>(T.Repeat((byte)(i + 1), 100))),
                    $"of {n} bitmaps, glyph {i} shows another");
            }
            return s.MaskAtlas!;
        }
        Atlas first = Own(10);
        Assert.False((first.H & (first.H - 1)) == 0, $"painted once, an atlas {first.H} high: with room it may never use");
        Atlas a = Own(8);
        Assert.True(ReferenceEquals(a, first), "fewer bitmaps, which fit the atlas, took another");
        Atlas grown = Own(40);
        Assert.False(ReferenceEquals(grown, first) || (grown.H & (grown.H - 1)) != 0,
            $"more bitmaps than fit: the same atlas {ReferenceEquals(grown, first)}, now {grown.W}×{grown.H}");
        a = Own(30);
        Assert.True(ReferenceEquals(a, grown), "fewer bitmaps, most of the atlas, took another");
        ulong gen = grown.Generation();
        a = Own(30);
        Assert.True(ReferenceEquals(a, grown) && a.Generation() != gen, "painted again, the atlas is not another generation of the same");
        a = Own(2);
        Assert.False(ReferenceEquals(a, grown) || a.W * a.H >= grown.W * grown.H, $"two bitmaps keep an atlas of {grown.W}×{grown.H}");
    }
}
