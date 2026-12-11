// Ported from MyGo (MIT), internal/scene/atlas.go.

using System.Collections.Generic;
using Luno.Core;

namespace Luno.Scene;

internal struct AtlasChange
{
    internal ulong Version;
    internal IntRect R;

    internal AtlasChange(ulong version, IntRect r) { Version = version; R = r; }
}

internal struct Shelf
{
    internal int Y;
    internal int H;
    internal int X;
}

/// <summary>
/// Atlas packs small bitmaps, such as rasterized glyphs, into one larger
/// bitmap that renderers keep as a texture. It records which rectangles
/// changed so that renderers upload only those. Main thread only.
///
/// Lasting bitmaps fill shelves down from the top. Bitmaps a single frame
/// draws, such as the masks of animated shapes, fill shelves up from the
/// bottom, and ResetTransient frees them all at once, so that they never
/// crowd out the lasting ones.
/// </summary>
public class Atlas
{
    /// <summary>
    /// MaxAtlasSize is the largest width and height an Atlas grows to.
    /// </summary>
    public const int MaxAtlasSize = 4096;

    /// <summary>
    /// BPP is the number of bytes per pixel: 1 for coverage masks, 4 for
    /// premultiplied RGBA.
    /// </summary>
    public int BPP;

    /// <summary>W and H are the size in pixels; Pix holds rows of W*BPP bytes.</summary>
    public int W;
    public int H;
    public byte[] Pix = [];

    internal ulong Gen;
    internal ulong _version;
    internal readonly List<AtlasChange> Log = [];

    // Lasting shelves span rows [0, bottom), transient ones [top, H).
    internal List<Shelf> Shelves = [];
    internal List<Shelf> Transient = [];
    internal int Bottom;
    internal int Top;

    /// <summary>NewAtlas returns an empty w×h atlas of bpp bytes per pixel.</summary>
    public Atlas(int bpp, int w, int h)
    {
        BPP = bpp;
        W = w;
        H = h;
        Pix = new byte[w * h * bpp];
        Gen = 1;
        Top = h;
    }

    /// <summary>An atlas with its fields set by hand, as Go's Atlas{} literal.</summary>
    public Atlas() { }

    // atlasLog is how many changes an atlas remembers; a renderer further
    // behind uploads the whole atlas.
    const int AtlasLog = 512;

    /// <summary>
    /// Generation changes when the atlas is resized, reset or repacked, which
    /// makes renderers create a new texture and upload all of it.
    /// </summary>
    public ulong Generation() => Gen;

    /// <summary>Version increases with every change.</summary>
    public ulong Version() => _version;

    /// <summary>
    /// Changes returns the rectangles changed since version, or full when the
    /// renderer, which last uploaded version of generation gen, must upload
    /// everything.
    /// </summary>
    public (List<IntRect>? Rects, bool Full) Changes(ulong gen, ulong version)
    {
        if (gen != Gen)
        {
            return (null, true);
        }
        if (version == _version)
        {
            return (null, false);
        }
        if (Log.Count == 0 || Log[0].Version > version + 1)
        {
            return (null, true);
        }
        IntRect union = default;
        List<IntRect>? rects = null;
        foreach (AtlasChange c in Log)
        {
            if (c.Version > version)
            {
                rects ??= [];
                rects.Add(c.R);
                union = union.Union(c.R);
            }
        }
        // Many small uploads cost more than one larger one.
        if (rects != null && rects.Count > 32)
        {
            return ([union], false);
        }
        return (rects, false);
    }

    /// <summary>
    /// Alloc reserves a lasting w×h rectangle, keeping a pixel of padding to its
    /// right and below it so that filtering never reads a neighbor. It reports
    /// false when the atlas is full; the caller then repacks, grows or resets
    /// it.
    /// </summary>
    public (int X, int Y, bool Ok) Alloc(int w, int h) => AllocSlot(Shelves, false, w, h);

    /// <summary>AllocTransient is Alloc for a rectangle needed until ResetTransient.</summary>
    public (int X, int Y, bool Ok) AllocTransient(int w, int h) => AllocSlot(Transient, true, w, h);

    (int X, int Y, bool Ok) AllocSlot(List<Shelf> shelves, bool up, int w, int h)
    {
        int pw = w + 1, ph = h + 1;
        if (pw > W || ph > H)
        {
            return (0, 0, false);
        }
        int best = -1;
        for (int i = 0; i < shelves.Count; i++)
        {
            Shelf s = shelves[i];
            if (s.H >= ph && s.H <= ph + ph / 4 + 2 && W - s.X >= pw && (best < 0 || s.H < shelves[best].H))
            {
                best = i;
            }
        }
        if (best < 0)
        {
            if (Bottom + ph > Top)
            {
                return (0, 0, false);
            }
            // A shelf a little taller than its first bitmap takes the next
            // ones, which are often a little taller (larger text, shapes).
            int step = Math.Max(4, ph / 8);
            int sh = Math.Min((ph + step - 1) / step * step, Top - Bottom);
            int y = Bottom;
            if (up)
            {
                Top -= sh;
                y = Top;
            }
            else
            {
                Bottom += sh;
            }
            shelves.Add(new Shelf { Y = y, H = sh });
            best = shelves.Count - 1;
        }
        ref Shelf slot = ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(shelves)[best];
        int x = slot.X, sy = slot.Y;
        slot.X += pw;
        return (x, sy, true);
    }

    /// <summary>ResetTransient frees the rectangles AllocTransient reserved.</summary>
    public void ResetTransient()
    {
        Transient.Clear();
        Top = H;
    }

    /// <summary>
    /// Put copies a w×h bitmap with rows of stride bytes to (x, y), and clears
    /// the padding after it, which may hold an earlier bitmap's pixels.
    /// </summary>
    public void Put(int x, int y, int w, int h, ReadOnlySpan<byte> src, int stride)
    {
        int bpp = BPP;
        int row = w * bpp;
        for (int j = 0; j < h; j++)
        {
            int i = ((y + j) * W + x) * bpp;
            src.Slice(j * stride, row).CopyTo(Pix.AsSpan(i, row));
            if (x + w < W)
            {
                Pix.AsSpan(i + row, bpp).Clear();
            }
        }
        IntRect r = IntRect.Rect(x, y, Math.Min(x + w + 1, W), Math.Min(y + h + 1, H));
        if (y + h < H)
        {
            int i = ((y + h) * W + x) * bpp;
            Pix.AsSpan(i, r.Dx() * bpp).Clear();
        }
        _version++;
        Log.Add(new AtlasChange(_version, r));
        if (Log.Count > AtlasLog)
        {
            Log.RemoveRange(0, Log.Count - AtlasLog / 2);
        }
    }

    /// <summary>
    /// Grow doubles the atlas up to MaxAtlasSize, keeping its lasting bitmaps
    /// where they are; it frees the transient ones. It reports false when the
    /// atlas is already at its largest.
    /// </summary>
    public bool Grow()
    {
        if (W >= MaxAtlasSize && H >= MaxAtlasSize)
        {
            return false;
        }
        int w = Math.Min(W * 2, MaxAtlasSize), h = Math.Min(H * 2, MaxAtlasSize);
        byte[] pix = new byte[w * h * BPP];
        for (int j = 0; j < Bottom; j++)
        {
            Array.Copy(Pix, j * W * BPP, pix, j * w * BPP, W * BPP);
        }
        W = w;
        H = h;
        Pix = pix;
        ResetTransient();
        ChangedAll();
        return true;
    }

    /// <summary>
    /// Repack frees the atlas and allocates rects, lasting rectangles of it,
    /// again, tallest first, moving their pixels along. It returns where each
    /// went, or false, changing nothing, when they do not fit.
    /// </summary>
    public (IntPoint[]? Pos, bool Ok) Repack(List<IntRect> rects)
    {
        int[] order = new int[rects.Count];
        for (int i = 0; i < rects.Count; i++)
        {
            order[i] = i;
        }
        // Tallest first, then widest: Go's cmp.Or(cmp.Compare(rects[j].Dy(),
        // rects[i].Dy()), cmp.Compare(rects[j].Dx(), rects[i].Dx())).
        Array.Sort(order, (i, j) =>
        {
            int c = rects[j].Dy().CompareTo(rects[i].Dy());
            if (c != 0)
            {
                return c;
            }
            return rects[j].Dx().CompareTo(rects[i].Dx());
        });
        Atlas plan = new Atlas { W = W, H = H, Top = H };
        IntPoint[] pos = new IntPoint[rects.Count];
        foreach (int i in order)
        {
            (int x, int y, bool ok) = plan.Alloc(rects[i].Dx(), rects[i].Dy());
            if (!ok)
            {
                return (null, false);
            }
            pos[i] = IntPoint.Pt(x, y);
        }
        byte[][] saved = new byte[rects.Count][];
        for (int i = 0; i < rects.Count; i++)
        {
            IntRect r = rects[i];
            int row = r.Dx() * BPP;
            byte[] b = new byte[row * r.Dy()];
            for (int j = 0; j < r.Dy(); j++)
            {
                Array.Copy(Pix, ((r.Min.Y + j) * W + r.Min.X) * BPP, b, j * row, row);
            }
            saved[i] = b;
        }
        Array.Clear(Pix);
        for (int i = 0; i < rects.Count; i++)
        {
            IntRect r = rects[i];
            int row = r.Dx() * BPP;
            for (int j = 0; j < r.Dy(); j++)
            {
                Array.Copy(saved[i], j * row, Pix, ((pos[i].Y + j) * W + pos[i].X) * BPP, row);
            }
        }
        Shelves = plan.Shelves;
        Bottom = plan.Bottom;
        ResetTransient();
        ChangedAll();
        return (pos, true);
    }

    /// <summary>Reset empties the atlas: every allocation becomes invalid.</summary>
    public void Reset()
    {
        Array.Clear(Pix);
        Shelves.Clear();
        Bottom = 0;
        ResetTransient();
        ChangedAll();
    }

    /// <summary>changedAll makes renderers upload the whole atlas.</summary>
    void ChangedAll()
    {
        Gen++;
        _version++;
        Log.Clear();
    }
}
