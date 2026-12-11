// Ported from MyGo (MIT), internal/scene/own.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;

namespace Luno.Scene;

/// <summary>
/// Owned are the atlases of a scene that keeps the bitmaps of its glyphs
/// (Scene.Own), and what making them again reuses.
/// </summary>
public class Owned
{
    /// <summary>
    /// Mask and Color are the scene's atlases, each nil until the scene
    /// draws a glyph from one.
    /// </summary>
    public Atlas? Mask;
    public Atlas? Color;

    internal Dictionary<OwnedRect, IntPoint>? At;
    internal List<OwnedRect>[] Rects = [new List<OwnedRect>(), new List<OwnedRect>()];
    internal readonly List<Shelf> Shelves = [];
}

/// <summary>
/// ownedRect is a rectangle of an atlas a glyph shows: of the color atlas,
/// or of the mask atlas.
/// </summary>
internal readonly record struct OwnedRect(bool Color, ushort U, ushort V, ushort W, ushort H);

public partial class Scene
{
    /// <summary>
    /// Own has s draw its glyphs from atlases of its own, o's, holding the
    /// bitmaps they show and no other, copied from the atlases it was painted
    /// with. Those are every window's: what a frame does not draw moves or
    /// goes as one makes room in them (text.System.MakeRoom), and the masks a
    /// frame drew for itself alone go as the next begins. A scene drawn after
    /// the frame that painted it, as a canvas's by a renderer that has not its
    /// texture, then draws what it was painted with.
    ///
    /// An atlas none of the glyphs shows stays the scene's as it is, and a
    /// glyph showing what its atlas does not hold shows nothing, rather than
    /// what the scene's own holds there. A scene painted again keeps the atlas
    /// it has while its bitmaps fit it and take a quarter of its height or
    /// more: one drawn every frame makes none in most.
    ///
    /// It reports false, leaving s as it is, when the bitmaps of an atlas do
    /// not fit one of the largest size.
    /// </summary>
    public bool Own(Owned o)
    {
        o.At ??= new Dictionary<OwnedRect, IntPoint>();
        o.At.Clear();
        Atlas?[] src = [MaskAtlas, ColorAtlas];
        List<OwnedRect>[] rects = [o.Rects[0], o.Rects[1]];
        rects[0].Clear();
        rects[1].Clear();
        for (int i = 0; i < Glyphs.Count; i++)
        {
            (OwnedRect k, int n) = OwnedOf(Glyphs[i]);
            if (!OwnedIn(k, src[n]))
            {
                continue;
            }
            if (o.At.ContainsKey(k))
            {
                continue;
            }
            o.At[k] = default;
            rects[n].Add(k);
        }
        o.Rects = rects;
        IntPoint[] sizes = new IntPoint[2];
        for (int n = 0; n < 2; n++)
        {
            List<OwnedRect> rs = rects[n];
            if (rs.Count == 0)
            {
                continue;
            }
            // Tallest first, as Repack: shelves waste the least.
            rs.Sort(static (a, b) =>
            {
                int c = b.H.CompareTo(a.H);
                if (c != 0)
                {
                    return c;
                }
                c = b.W.CompareTo(a.W);
                if (c != 0)
                {
                    return c;
                }
                c = a.V.CompareTo(b.V);
                if (c != 0)
                {
                    return c;
                }
                return a.U.CompareTo(b.U);
            });
            Atlas? a = n == 0 ? o.Mask : o.Color;
            if (a != null && a.BPP == src[n]!.BPP && ShelfHeight(rs, a.W, o) is (int h, true) && h <= a.H && 4 * h >= a.H)
            {
                sizes[n] = IntPoint.Pt(a.W, a.H);
                continue;
            }
            if (!TrySize(rs, o, out IntPoint size))
            {
                return false;
            }
            if (a != null)
            {
                // Painted again, it may be painted again: with room for a
                // little more than it draws now.
                int y = size.Y - 1;
                size = IntPoint.Pt(size.X, Math.Min(y == 0 ? 1 : 1 << (BitOperations.Log2((uint)y) + 1), Atlas.MaxAtlasSize));
            }
            sizes[n] = size;
        }
        for (int n = 0; n < 2; n++)
        {
            List<OwnedRect> rs = rects[n];
            if (rs.Count == 0)
            {
                continue;
            }
            Atlas from = src[n]!;
            Atlas? a = n == 0 ? o.Mask : o.Color;
            if (a == null || a.BPP != from.BPP || a.W != sizes[n].X || a.H != sizes[n].Y)
            {
                a = new Atlas(from.BPP, sizes[n].X, sizes[n].Y);
                if (n == 0)
                {
                    o.Mask = a;
                }
                else
                {
                    o.Color = a;
                }
            }
            else
            {
                a.Reset();
            }
            foreach (OwnedRect k in rs)
            {
                (int x, int y, _) = a.Alloc(k.W, k.H);
                a.Put(x, y, k.W, k.H, from.Pix.AsSpan(((int)k.V * from.W + (int)k.U) * from.BPP), from.W * from.BPP);
                o.At[k] = IntPoint.Pt(x, y);
            }
        }
        var glyphs = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Glyphs);
        for (int i = 0; i < glyphs.Length; i++)
        {
            (OwnedRect k, _) = OwnedOf(glyphs[i]);
            if (o.At.TryGetValue(k, out IntPoint at))
            {
                glyphs[i].U = (ushort)at.X;
                glyphs[i].V = (ushort)at.Y;
            }
            else
            {
                glyphs[i].U = 0;
                glyphs[i].V = 0;
                glyphs[i].UW = 0;
                glyphs[i].VH = 0;
            }
        }
        if (rects[0].Count > 0)
        {
            MaskAtlas = o.Mask;
        }
        if (rects[1].Count > 0)
        {
            ColorAtlas = o.Color;
        }
        return true;
    }

    /// <summary>
    /// ownedOf returns the rectangle a glyph shows, and the index of its atlas:
    /// 0 for the mask atlas, 1 for the color atlas.
    /// </summary>
    static (OwnedRect Rect, int Atlas) OwnedOf(Glyph g)
    {
        OwnedRect k = new OwnedRect(g.Colored || g.Subpixel, g.U, g.V, g.UW, g.VH);
        return k.Color ? (k, 1) : (k, 0);
    }

    /// <summary>ownedIn reports whether k is a rectangle of a, with pixels.</summary>
    static bool OwnedIn(OwnedRect k, Atlas? a) =>
        a != null && k.W > 0 && k.H > 0 && k.U + k.W <= a.W && k.V + k.H <= a.H;

    /// <summary>
    /// size returns the size of the smallest atlas, of a width that is a power
    /// of two, about as wide as high, that rects fit allocated in their order,
    /// or false when none does.
    /// </summary>
    static bool TrySize(List<OwnedRect> rects, Owned o, out IntPoint size)
    {
        int area = 0, widest = 0;
        foreach (OwnedRect k in rects)
        {
            // As Alloc pads them.
            area += (k.W + 1) * (k.H + 1);
            widest = Math.Max(widest, k.W + 1);
        }
        int w = 16;
        while (w < widest || w * w < area)
        {
            w *= 2;
        }
        for (; w <= Atlas.MaxAtlasSize; w *= 2)
        {
            // Only as high as its shelves: a wide mask alone takes its own
            // size, not a square of its width.
            if (ShelfHeight(rects, w, o) is (int h, true))
            {
                size = IntPoint.Pt(w, h);
                return true;
            }
        }
        size = default;
        return false;
    }

    /// <summary>
    /// height returns how high an atlas w wide is with rects allocated in
    /// their order, or false when they do not fit the highest. One that high
    /// or higher gives them the same places. It plans into o.shelves, which
    /// Go reuses through a defer.
    /// </summary>
    static (int H, bool Ok) ShelfHeight(List<OwnedRect> rects, int w, Owned o)
    {
        Atlas plan = new Atlas { W = w, H = Atlas.MaxAtlasSize, Top = Atlas.MaxAtlasSize, Shelves = o.Shelves };
        plan.Shelves.Clear();
        foreach (OwnedRect k in rects)
        {
            if (!plan.Alloc(k.W, k.H).Ok)
            {
                return (0, false);
            }
        }
        return (plan.Bottom, true);
    }
}
