// Ported from MyGo (MIT), internal/scene/atlas_test.go.

using System.Collections.Generic;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;

namespace Luno.Scene.Tests;

internal static class AtlasTests
{
    public static void TestAtlasZones()
    {
        var a = new Atlas(1, 128, 128);
        (int lx, int ly, bool ok) = a.Alloc(10, 10);
        Assert.True(ok && lx == 0 && ly == 0, $"lasting at {lx},{ly} {ok}");
        (int tx, int ty, ok) = a.AllocTransient(10, 10);
        Assert.True(ok && tx == 0 && ty == 128 - 12, $"transient at {tx},{ty} {ok}"); // shelves round up to 4 rows
        // The zones share the rows between them and never overlap.
        var lasting = new List<IntRect>();
        var transient = new List<IntRect>();
        while (true)
        {
            (int x, int y, ok) = a.Alloc(20, 20);
            if (!ok)
            {
                break;
            }
            lasting.Add(IntRect.Rect(x, y, x + 21, y + 21));
            (x, y, ok) = a.AllocTransient(20, 20);
            if (!ok)
            {
                break;
            }
            transient.Add(IntRect.Rect(x, y, x + 21, y + 21));
        }
        Assert.True(lasting.Count > 0 && transient.Count > 0, $"{lasting.Count} lasting, {transient.Count} transient");
        foreach (IntRect l in lasting)
        {
            foreach (IntRect r in transient)
            {
                Assert.False(l.Overlaps(r), $"{l} overlaps {r}");
            }
        }
        a.ResetTransient();
        (int x2, int y2, bool ok2) = a.AllocTransient(10, 10);
        Assert.True(ok2 && x2 == tx && y2 == ty, $"after ResetTransient at {x2},{y2} {ok2}, want {tx},{ty}");
    }

    public static void TestAtlasPutClearsPadding()
    {
        var a = new Atlas(1, 16, 16);
        (int x0, int y0, _) = a.AllocTransient(3, 3);
        a.Put(x0, y0, 3, 3, T.Repeat(9, 9), 3);
        a.ResetTransient();
        (int x, int y, _) = a.AllocTransient(2, 2);
        a.Put(x, y, 2, 2, new byte[] { 1, 1, 1, 1 }, 2);
        for (int j = 0; j < 3; j++)
        {
            for (int i = 0; i < 3; i++)
            {
                byte want = i < 2 && j < 2 ? (byte)1 : (byte)0;
                Assert.Equal(want, a.Pix[(y + j) * a.W + x + i], $"pixel {i},{j}");
            }
        }
        (List<IntRect>? rects, bool full) = a.Changes(a.Generation(), a.Version() - 1);
        Assert.False(full, "changes: everything full");
        Assert.True(rects != null && rects.Count == 1 && rects[0] == IntRect.Rect(x, y, x + 3, y + 3),
            $"changes {rects} {full}");
    }

    public static void TestAtlasRepackAndGrow()
    {
        var a = new Atlas(1, 32, 32);
        var rects = new List<IntRect>();
        for (int i = 0; i < 6; i++)
        {
            int w = 4 + i, h = 6 - i / 2;
            (int x, int y, bool took) = a.Alloc(w, h);
            Assert.True(took, "full");
            var pix = new byte[w * h];
            for (int k = 0; k < pix.Length; k++)
            {
                pix[k] = (byte)(10 * i + k % 7);
            }
            a.Put(x, y, w, h, pix, w);
            rects.Add(IntRect.Rect(x, y, x + w, y + h));
        }
        var kept = new List<IntRect> { rects[1], rects[4], rects[5] };
        var want = new List<List<byte>>();
        foreach (IntRect r in kept)
        {
            var row = new List<byte>();
            for (int y = r.Min.Y; y < r.Max.Y; y++)
            {
                for (int x = r.Min.X; x < r.Max.X; x++)
                {
                    row.Add(a.Pix[y * a.W + x]);
                }
            }
            want.Add(row);
        }
        void Check(string what, IntPoint[]? pos)
        {
            Assert.NotNull(pos, what);
            for (int i = 0; i < kept.Count; i++)
            {
                IntRect r = kept[i];
                var got = new List<byte>();
                for (int y = pos![i].Y; y < pos[i].Y + r.Dy(); y++)
                {
                    for (int x = pos[i].X; x < pos[i].X + r.Dx(); x++)
                    {
                        got.Add(a.Pix[y * a.W + x]);
                    }
                }
                Assert.True(T.SameBytes(got, want[i]), $"{what}: rectangle {i} holds {got.Count} bytes, want {want[i].Count}");
            }
        }
        ulong gen = a.Generation();
        (IntPoint[]? pos, bool ok) = a.Repack(kept);
        Assert.True(ok && a.Generation() != gen, $"Repack: {ok}, generation {a.Generation()}");
        Check("repacked", pos);
        (_, ok) = a.Repack(new List<IntRect> { IntRect.Rect(0, 0, 40, 4) });
        Assert.False(ok, "Repack placed a rectangle wider than the atlas");
        Check("after a failed repack", pos);
        Assert.True(a.Grow() && a.W == 64 && a.H == 64, $"Grow: {a.W}x{a.H}");
        Check("grown", pos);
        (_, _, ok) = a.Alloc(40, 40);
        Assert.True(ok, "no room after growing");
    }
}
