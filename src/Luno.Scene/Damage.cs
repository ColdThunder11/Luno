using System.Collections.Generic;
using System.Runtime.InteropServices;
using Luno.Core;

namespace Luno.Scene;

// atlasMark is the state of an atlas a scene drew from.

internal struct AtlasMark
{
    internal Atlas? Marked;
    internal ulong Gen;
    internal ulong Version;

    /// <summary>
    /// changes returns the rectangles of a that changed since the mark, or
    /// false when everything may have.
    /// </summary>
    internal (List<IntRect>? Rects, bool Ok) Changes(Atlas? a)
    {
        if (a == null || Marked == null)
        {
            return (null, a == Marked);
        }
        if (!ReferenceEquals(a, Marked))
        {
            return (null, false);
        }
        (List<IntRect>? rects, bool full) = a.Changes(Gen, Version);
        return (rects, !full);
    }

    internal void Set(Atlas? a)
    {
        Marked = a;
        if (a != null)
        {
            Gen = a.Generation();
            Version = a.Version();
        }
    }
}

/// <summary>
/// A Differ finds where the successive scenes of a window differ, so that a
/// renderer redraws only there: a blinking caret, a ticking clock or a
/// button under the pointer redraws only itself.
///
/// It compares the operations of two scenes from both ends, so a change in
/// the middle of the display list damages the boxes of the operations that
/// changed, clipped as they draw, where they drew before and where they
/// draw now. Glyphs whose pixels changed in an atlas, and images whose
/// pixels changed, count as changed.
/// </summary>
public partial class Differ
{
    /// <summary>
    /// Reach is how far, in pixels, a renderer draws beyond the geometry of
    /// an operation: its antialiased edge, a pixel for the CPU's. Three more
    /// are added under a transform, whose quads the GPU's renderers grow by
    /// a pixel or two.
    /// </summary>
    public float Reach;

    /// <summary>
    /// Wide compares the colors outside the sRGB gamut (Scene.Wide) too, for
    /// a renderer that draws them; others draw their nearest sRGB colors,
    /// which the operations hold.
    /// </summary>
    public bool Wide;

    // valid tells that the last scene, of w×h pixels, is remembered to
    // compare the next with.
    internal bool Valid;
    internal int W, H;
    internal Color Clear;
    internal TextParams Text;
    internal readonly List<Op> Ops = [];
    internal readonly List<Glyph> Glyphs = [];
    internal readonly List<Stop> Stops = [];
    internal readonly List<EffectOp> Effects = [];
    internal readonly List<WideColors> WideTable = [];
    internal readonly List<uint> Words = [];

    // bounds is where each operation of the last scene drew, next where
    // those of the scene Diff was given draw; versions has the versions of
    // the last scene's images.
    internal List<IntRect> BoundsRects = [];
    internal List<IntRect> NextRects = [];

    // encloses and encloses2 tell, for each clip of the last scene and of
    // the one Diff was given, that it holds an op drawn under a transform
    // that does more than move it, or a clip reaching into rounded corners
    // (see opBounds).
    internal List<bool> Encloses = [];
    internal List<bool> Encloses2 = [];
    internal readonly List<int> Pushes = [];
    internal ClipCorners Corners = new();
    internal readonly List<ulong> Versions = [];
    internal AtlasMark MaskMark;
    internal AtlasMark ColorMark;
    internal List<IntRect> Damage = [];
    internal List<IntRect> Clips = [];

    // pre and suf are how many ops the scenes Diff compared last share at
    // their starts and ends, n and m how many each has (see Match); kept
    // tells, for each op between, that it is the same as the last scene's
    // in its place, when the scenes have as many (see Unchanged).
    internal int Pre, Suf, N, M;
    internal List<bool> KeptFlags = [];

    // diffs and remembers count the calls of Diff and Remember (Counts).
    internal ulong Diffs;
    internal ulong Remembers;

    // frame is the Frame of the last scene, count how many ops it has,
    // and stored tells that its ops are kept to compare the next scene's
    // with: a scene with a Frame is compared by its Kept runs instead
    // (diffKept), which needs none of them. raw and rawNext are where the
    // ops of the last scene and of the one Diff was given draw, before
    // the clips around them.
    internal ulong Frame;
    internal int Count;
    internal bool Stored;
    internal List<IntRect> Raw = [];
    internal List<IntRect> RawNext = [];

    // keptMode tells that Diff compared the scene by its Kept runs: from
    // holds, for each of its ops, the op of the last scene it is a copy
    // of, -1 for none, unchanged whether Diff found it as it was, and used
    // marks the ops of the last scene an unchanged op is a copy of.
    internal bool KeptMode;
    internal List<int> From = [];
    internal List<bool> UnchangedFlags = [];
    internal List<bool> Used = [];

    /// <summary>Invalidate makes the next Diff find that everything changed.</summary>
    public void Invalidate() { Valid = false; }

    /// <summary>
    /// Diff compares s with the last scene Remember kept, and returns the
    /// rectangles where they differ, at most eight, apart from each other, or
    /// false when everything may have: none is kept, s is of another size, or
    /// starts with another color, or its atlases were reset. It finds where
    /// each operation of s draws as it goes (Bounds). The rectangles are valid
    /// until the next Diff.
    /// </summary>
    public (List<IntRect> Damage, bool Ok) Diff(Scene s)
    {
        Diffs++;
        // A scene painted from the last one is compared by its Kept runs, and
        // the last scene itself, given again (a frame held, as a video's), op
        // for op in place: the Frame of a scene changes with what it holds.
        bool again = s.Frame != 0 && s.Frame == Frame && s.Ops.Count == Count;
        KeptMode = Valid && s.Frame != 0 && ((s.KeptFrom != 0 && s.KeptFrom == Frame) || again) && Raw.Count == Count;
        if (KeptMode)
        {
            MapKept(s, again);
        }
        OpBounds(s);
        Pre = 0;
        Suf = 0;
        N = 0;
        M = s.Ops.Count;
        KeptFlags.Clear();
        if (!Valid || s.Width != W || s.Height != H || s.Clear != Clear || s.Text != Text)
        {
            KeptMode = false;
            return (Damage, false);
        }
        (List<IntRect>? maskRects, bool maskOk) = MaskMark.Changes(s.MaskAtlas);
        if (!maskOk)
        {
            KeptMode = false;
            return (Damage, false);
        }
        (List<IntRect>? colorRects, bool colorOk) = ColorMark.Changes(s.ColorAtlas);
        if (!colorOk)
        {
            KeptMode = false;
            return (Damage, false);
        }
        if (KeptMode)
        {
            DiffKept(s, maskRects, colorRects);
            return (Damage, true);
        }
        if (!Stored)
        {
            // The last scene was compared by its Kept runs, and not kept.
            return (Damage, false);
        }
        int n = Ops.Count, m = s.Ops.Count;
        int pre = 0;
        while (pre < n && pre < m && Same(pre, s, pre, maskRects, colorRects))
        {
            pre++;
        }
        int suf = 0;
        while (suf < n - pre && suf < m - pre && Same(n - 1 - suf, s, m - 1 - suf, maskRects, colorRects))
        {
            suf++;
        }
        Pre = pre;
        Suf = suf;
        N = n;
        M = m;
        Damage.Clear();
        if (n == m)
        {
            for (int k = pre; k < n - suf; k++)
            {
                bool kept = Same(k, s, k, maskRects, colorRects);
                KeptFlags.Add(kept);
                if (!kept)
                {
                    AddRect(Damage, BoundsRects[k]);
                    AddRect(Damage, NextRects[k]);
                }
            }
        }
        else
        {
            for (int i = pre; i < n - suf; i++)
            {
                AddRect(Damage, BoundsRects[i]);
            }
            for (int j = pre; j < m - suf; j++)
            {
                AddRect(Damage, NextRects[j]);
            }
        }
        return (Damage, true);
    }

    /// <summary>
    /// Match returns the op of the last scene that op j of the scene Diff was
    /// given last stands for, and false for none: the rest of the ops in the
    /// same place, when the scenes have as many, that Diff found the same, and
    /// those it compared as changed, whose places are in the damage already.
    /// A renderer drawing an op that Match finds differently from the last
    /// frame (with another pipeline, say) damages its bounds.
    /// </summary>
    public (int Op, bool Ok) Match(int j)
    {
        if (KeptMode)
        {
            if (j < 0 || j >= From.Count || From[j] < 0)
            {
                return (0, false);
            }
            return (From[j], true);
        }
        if (j < Pre)
        {
            return (j, true);
        }
        if (j >= M - Suf && j < M)
        {
            return (j - M + N, true);
        }
        if (N == M && j < M)
        {
            return (j, true);
        }
        return (0, false);
    }

    /// <summary>
    /// Unchanged returns the op of the last scene that op j of the scene Diff
    /// was given last is the same as, and false for none: as Match, but only
    /// the ops Diff found the same, which a renderer may draw as it drew them
    /// in the last frame.
    /// </summary>
    public (int Op, bool Ok) Unchanged(int j)
    {
        if (KeptMode)
        {
            if (j < 0 || j >= From.Count || From[j] < 0)
            {
                return (0, false);
            }
            return (From[j], UnchangedFlags[j]);
        }
        if (j < Pre)
        {
            return (j, true);
        }
        if (j >= M - Suf && j < M)
        {
            return (j - M + N, true);
        }
        if (N == M && j < M && j - Pre < KeptFlags.Count)
        {
            return (j, KeptFlags[j - Pre]);
        }
        return (0, false);
    }

    /// <summary>
    /// ByKept reports whether the last Diff compared its scene by its Kept
    /// runs (Scene.Kept), rather than op by op.
    /// </summary>
    public bool ByKept() => KeptMode;

    /// <summary>
    /// Reports whether the remembered frame already has the same <see cref="Scene.Frame"/>
    /// as <paramref name="s"/> (for example after a zero-damage identity DiffKept).
    /// </summary>
    public bool MatchesLastFrame(Scene s) => Valid && s.Frame != 0 && Frame == s.Frame;

    /// <summary>
    /// Counts returns how many times Diff and Remember were called, which tell
    /// whether the scene Diff was given last follows the one remembered as a
    /// renderer drew it.
    /// </summary>
    public (ulong Diffs, ulong Remembers) Counts() => (Diffs, Remembers);

    /// <summary>
    /// Bounds returns where each operation of the scene Diff was given last
    /// draws, within the clips around it.
    /// </summary>
    public List<IntRect> Bounds() => NextRects;

    /// <summary>
    /// AddBackdrops adds to damage, rectangles to redraw in s after Diff, the
    /// effects of s that read their backdrops it meets, with those backdrops,
    /// and returns it: an effect reads its backdrop after drawing the
    /// operations before it within the area drawn, which must hold all of it
    /// for the backdrop to hold none of what the frame drew before. So the
    /// damage becomes rectangles apart from each other.
    /// </summary>
    public List<IntRect> AddBackdrops(Scene s, List<IntRect> damage)
    {
        if (s.Effects.Count == 0 || damage.Count == 0)
        {
            return damage;
        }
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < s.Ops.Count; i++)
            {
                Op op = s.Ops[i];
                if (op.Kind != OpKind.Effect || op.Start >= s.Effects.Count || NextRects[i].Empty())
                {
                    continue;
                }
                EffectOp fx = s.Effects[op.Start];
                if (fx.Effect == null || !fx.Effect.Backdrop)
                {
                    continue;
                }
                IntRect need = s.BackdropOf(op.Transform.Bounds(op.Rect), MathF.Max(fx.Blur, 1f), s.Width, s.Height).Area.Union(NextRects[i]);
                // Visit only the original regions. AddRect may append more.
                int have = damage.Count;
                for (int j = 0; j < have; j++)
                {
                    if (damage[j].Overlaps(need) && !need.In(damage[j]))
                    {
                        AddRect(damage, need);
                        changed = true;
                        break;
                    }
                }
            }
            // Rectangles that overlap become one.
            for (int i = 0; i < damage.Count; i++)
            {
                for (int j = i + 1; j < damage.Count; j++)
                {
                    if (damage[i].Overlaps(damage[j]))
                    {
                        damage[i] = damage[i].Union(damage[j]);
                        damage.RemoveAt(j);
                        changed = true;
                        j = i;
                    }
                }
            }
        }
        return damage;
    }

    /// <summary>
    /// same reports whether operation i of the last scene draws what operation
    /// j of s does.
    /// </summary>
    bool Same(int i, Scene s, int j, List<IntRect>? maskRects, List<IntRect>? colorRects)
    {
        Op a = Ops[i], b = s.Ops[j];
        // Glyphs and effects are compared by what Start and End point at.
        int sa = a.Start, sb = b.Start;
        int gaStart = 0, gaCount = 0, gbStart = 0, gbCount = 0;
        if (a.Kind == OpKind.Glyphs && b.Kind == OpKind.Glyphs)
        {
            gaStart = a.Start;
            gaCount = a.End - a.Start;
            gbStart = b.Start;
            gbCount = b.End - b.Start;
        }
        else if (a.Kind == OpKind.Effect && b.Kind == OpKind.Effect && sa < Effects.Count && sb < s.Effects.Count)
        {
            // A shader's effect filling mask glyphs.
            IntPoint x = Effects[sa].Glyphs, y = s.Effects[sb].Glyphs;
            gaStart = x.X;
            gaCount = x.Y - x.X;
            gbStart = y.X;
            gbCount = y.Y - y.X;
        }
        a.Start = 0;
        a.End = 0;
        b.Start = 0;
        b.End = 0;
        if (a.Kind == OpKind.PushClip && Encloses[i] != Encloses2[j])
        {
            return false;
        }
        // Gradients' stops are compared by what Stops point at.
        if (!SameStops(Stops, a.Stops, s.Stops, b.Stops))
        {
            return false;
        }
        a.Stops = default;
        b.Stops = default;
        // The colors outside the sRGB gamut are compared by what Wide points
        // at in each scene's own table.
        ushort wa = a.Wide, wb = b.Wide;
        a.Wide = 0;
        b.Wide = 0;
        if (a != b || !SameWide(wa, s, wb))
        {
            return false;
        }
        if (!SameGlyphs(Glyphs, gaStart, gaCount, s, s.Glyphs, gbStart, gbCount, maskRects, colorRects))
        {
            return false;
        }
        switch (b.Kind)
        {
            case OpKind.Image or OpKind.PushClip:
                // A clip's image masks it.
                if (b.Image != null && b.Image.Version() != Versions[i])
                {
                    return false;
                }
                break;
            case OpKind.Effect:
                if (sa >= Effects.Count || sb >= s.Effects.Count ||
                    !CollectionsMarshal.AsSpan(Effects)[sa].Same(in CollectionsMarshal.AsSpan(s.Effects)[sb]))
                {
                    return false;
                }
                break;
        }
        return true;
    }

    /// <summary>
    /// sameWide reports whether the colors outside the sRGB gamut that wa
    /// points at in the last scene are those wb does in s, when they are drawn.
    /// </summary>
    bool SameWide(ushort wa, Scene s, ushort wb)
    {
        if (!Wide || (wa == 0 && wb == 0))
        {
            return true;
        }
        if (wa == 0 || wb == 0 || wa > WideTable.Count || wb > s.Wide.Count)
        {
            return false;
        }
        return WideTable[wa - 1] == s.Wide[wb - 1];
    }

    /// <summary>
    /// sameStops reports whether stops sa[a.X] to sa[a.Y] of the last scene are
    /// those sb[b.X] to sb[b.Y] of the new one.
    /// </summary>
    static bool SameStops(List<Stop> sa, IntPoint a, List<Stop> sb, IntPoint b)
    {
        if (a.Y - a.X != b.Y - b.X)
        {
            return false;
        }
        if (a.Y <= a.X)
        {
            return true;
        }
        if (a.Y > sa.Count || b.Y > sb.Count || a.X < 0 || b.X < 0)
        {
            return false;
        }
        for (int i = a.X; i < a.Y; i++)
        {
            if (sa[i] != sb[b.X + i - a.X])
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// sameGlyphs reports whether glyphs ga of the last scene draw what gb of
    /// s do, none of them in an area of the atlases that changed.
    /// </summary>
    bool SameGlyphs(List<Glyph> ga, int gaStart, int gaCount, Scene s, List<Glyph> gb, int gbStart, int gbCount,
        List<IntRect>? maskRects, List<IntRect>? colorRects)
    {
        if (gaCount != gbCount)
        {
            return false;
        }
        for (int k = 0; k < gbCount; k++)
        {
            Glyph g = gb[gbStart + k];
            Glyph x = ga[gaStart + k];
            if (x != g)
            {
                ushort wa = x.Wide;
                x.Wide = g.Wide;
                if (x != g || !SameWide(wa, s, g.Wide))
                {
                    return false;
                }
            }
            else if (Wide && g.Wide != 0 && !SameWide(g.Wide, s, g.Wide))
            {
                return false;
            }
            List<IntRect>? rects = maskRects;
            if (g.Colored || g.Subpixel)
            {
                rects = colorRects;
            }
            if (rects == null)
            {
                continue;
            }
            IntRect at = IntRect.Rect(g.U, g.V, g.U + g.UW, g.V + g.VH);
            foreach (IntRect c in rects)
            {
                if (c.Overlaps(at))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>
    /// addRect adds a rectangle to damage, merged with one it touches.
    /// </summary>
    internal static void AddRect(List<IntRect> damage, IntRect b)
    {
        if (b.Empty())
        {
            return;
        }
        for (int i = 0; i < damage.Count; i++)
        {
            if (damage[i].Inset(-8).Overlaps(b))
            {
                damage[i] = damage[i].Union(b);
                return;
            }
        }
        damage.Add(b);
        if (damage.Count > 8)
        {
            IntRect u = damage[0];
            for (int i = 1; i < damage.Count; i++)
            {
                u = u.Union(damage[i]);
            }
            damage.Clear();
            damage.Add(u);
        }
    }

    /// <summary>
    /// opBounds fills d.next with where each operation of s draws, within the
    /// clips around it, and d.rawNext with where they draw before the clips.
    /// </summary>
    void OpBounds(Scene s)
    {
        IntRect clip = IntRect.Rect(0, 0, s.Width, s.Height);
        Clips.Clear();
        Pushes.Clear();
        Corners.Reset();
        CollectionsMarshal.SetCount(Encloses2, s.Ops.Count);
        CollectionsMarshal.AsSpan(Encloses2).Fill(false);
        NextRects.Clear();
        RawNext.Clear();
        Span<Op> ops = CollectionsMarshal.AsSpan(s.Ops);
        for (int i = 0; i < ops.Length; i++)
        {
            ref Op op = ref ops[i];
            IntRect b = default;
            bool corners = false;
            switch (op.Kind)
            {
                case OpKind.Fill or OpKind.Image or OpKind.Effect or OpKind.Hole:
                    b = Outset(op.Transform.Bounds(op.Rect), ReachOf(op.Transform));
                    break;
                case OpKind.Shadow:
                    if (op.Inset)
                    {
                        b = Outset(op.Transform.Bounds(op.Cast), ReachOf(op.Transform));
                    }
                    else
                    {
                        float e = 1.5f * op.Blur + 1;
                        Rect box = new Rect(op.Rect.X - e, op.Rect.Y - e, op.Rect.W + 2 * e, op.Rect.H + 2 * e);
                        b = Outset(op.Transform.Bounds(box), ReachOf(op.Transform));
                    }
                    break;
                case OpKind.Glyphs:
                {
                    if (KeptMode && From[i] >= 0)
                    {
                        // A copy of an op of the last scene, glyphs and all: its
                        // box is that one's.
                        b = Raw[From[i]];
                        break;
                    }
                    // The glyphs without transforms of their own as one box, which
                    // the op's transform maps, the others each.
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = -float.MaxValue, y1 = -float.MaxValue;
                    bool plain = false;
                    for (int gi = op.Start; gi < op.End; gi++)
                    {
                        Glyph g = s.Glyphs[gi];
                        // The GPU's renderers draw the bitmap's own size, at a
                        // whole pixel.
                        float w = MathF.Max(g.W, g.UW), h = MathF.Max(g.H, g.VH);
                        if (!g.Transform.Set)
                        {
                            plain = true;
                            x0 = MathF.Min(x0, g.X);
                            y0 = MathF.Min(y0, g.Y);
                            x1 = MathF.Max(x1, g.X + w);
                            y1 = MathF.Max(y1, g.Y + h);
                            continue;
                        }
                        Affine m = op.Transform.Mul(g.Transform);
                        b = b.Union(Outset(m.Bounds(new Rect(g.X, g.Y, w, h)), ReachOf(m)));
                    }
                    if (!plain)
                    {
                        // No glyphs without transforms of their own.
                    }
                    else if (op.Transform.Set)
                    {
                        b = b.Union(Outset(op.Transform.Bounds(new Rect(x0, y0, x1 - x0, y1 - y0)), ReachOf(op.Transform)));
                    }
                    else
                    {
                        b = b.Union(OutsetEdges(x0, y0, x1, y1, Reach));
                    }
                    break;
                }
                case OpKind.PushClip:
                {
                    // A clip that changes changes everything it cuts.
                    b = Outset(op.Transform.Bounds(op.Rect), ReachOf(op.Transform));
                    Clips.Add(clip);
                    Pushes.Add(i);
                    clip = clip.Intersect(b);
                    corners = Corners.Push(in op) >= 0;
                    break;
                }
                case OpKind.PopClip:
                    if (Clips.Count > 0)
                    {
                        clip = Clips[Clips.Count - 1];
                        Clips.RemoveAt(Clips.Count - 1);
                        Pushes.RemoveAt(Pushes.Count - 1);
                        Corners.Pop();
                    }
                    break;
            }
            // The GPU's renderers cut what a clip holds with a mask once an op
            // in it is drawn under a transform that does more than move it
            // (Reshaped), and in the shader otherwise, which differ at its
            // edge by a unit in the last place: a clip that starts or stops
            // holding one changes all it cuts. A clip pushed under such a
            // transform is one for the clips around it, not for itself, which
            // it was pushed onto already (as gpu.Builder.markEnclosing has it).
            // So does a clip that starts or stops holding one that reaches
            // into its rounded corners, or those of a clip it is in
            // (ClipCorners).
            int j = Pushes.Count - 1;
            if (op.Kind == OpKind.PushClip)
            {
                j--;
            }
            if (j >= 0 && !Encloses2[Pushes[j]] && (corners || (op.Kind != OpKind.PopClip && Scene.Reshaped(s, in op))))
            {
                for (; j >= 0 && !Encloses2[Pushes[j]]; j--)
                {
                    Encloses2[Pushes[j]] = true;
                }
            }
            RawNext.Add(b);
            NextRects.Add(b.Intersect(clip));
        }
    }

    float ReachOf(Affine m) => m.Set ? Reach + 3 : Reach;

    /// <summary>
    /// mapKept sets d.from, from the Kept runs of s, the scene Diff is given,
    /// or each op to itself for the last scene given again.
    /// </summary>
    void MapKept(Scene s, bool again)
    {
        int m = s.Ops.Count;
        CollectionsMarshal.SetCount(From, m);
        if (again)
        {
            for (int j = 0; j < m; j++)
            {
                From[j] = j;
            }
            return;
        }
        for (int j = 0; j < m; j++)
        {
            From[j] = -1;
        }
        int at = 0, from = 0;
        foreach (KeptRun r in s.Kept)
        {
            // A run out of order counts as painted anew, as do its ops.
            if (r.N <= 0 || r.At < at || r.From < from || r.At + r.N > m || r.From + r.N > Count)
            {
                continue;
            }
            for (int k = 0; k < r.N; k++)
            {
                From[r.At + k] = r.From + k;
            }
            at = r.At + r.N;
            from = r.From + r.N;
        }
    }

    /// <summary>
    /// diffKept returns where s, whose Kept runs tell which of its ops are the
    /// last scene's, differs from it: where the ops not kept draw, and the ops
    /// of the last scene no op kept is, drew; and the kept ops whose pixels
    /// changed nonetheless (their clip, a clip's holding a reshaped op, their
    /// image's or atlas's pixels). A scene the same as the last, op for op in
    /// place, becomes the last, which its renderer need not remember: the
    /// next scene's runs point at its ops, as at the last one's.
    /// </summary>
    void DiffKept(Scene s, List<IntRect>? maskRects, List<IntRect>? colorRects)
    {
        int m = s.Ops.Count;
        CollectionsMarshal.SetCount(UnchangedFlags, m);
        CollectionsMarshal.SetCount(Used, Count);
        CollectionsMarshal.AsSpan(Used).Fill(false);
        Damage.Clear();
        bool identity = m == Count;
        for (int j = 0; j < m; j++)
        {
            int i = From[j];
            bool ok = i >= 0 && NextRects[j] == BoundsRects[i] && KeptSame(s, j, i, maskRects, colorRects);
            UnchangedFlags[j] = ok;
            if (ok)
            {
                Used[i] = true;
            }
            else
            {
                AddRect(Damage, NextRects[j]);
            }
            identity = identity && ok && i == j;
        }
        for (int i = 0; i < Used.Count; i++)
        {
            if (!Used[i])
            {
                AddRect(Damage, BoundsRects[i]);
            }
        }
        if (identity)
        {
            Frame = s.Frame;
        }
    }

    /// <summary>
    /// keptSame reports whether op j of s, a copy of op i of the last scene,
    /// draws what that did, as far as what lies outside the scenes goes.
    /// </summary>
    bool KeptSame(Scene s, int j, int i, List<IntRect>? maskRects, List<IntRect>? colorRects)
    {
        ref Op op = ref CollectionsMarshal.AsSpan(s.Ops)[j];
        switch (op.Kind)
        {
            case OpKind.PushClip:
                if (Encloses[i] != Encloses2[j])
                {
                    return false;
                }
                if (op.Image != null && op.Image.Version() != Versions[i])
                {
                    return false;
                }
                break;
            case OpKind.Image:
                if (op.Image != null && op.Image.Version() != Versions[i])
                {
                    return false;
                }
                break;
            case OpKind.Glyphs:
                if ((maskRects?.Count ?? 0) + (colorRects?.Count ?? 0) > 0 &&
                    !GlyphsUntouched(CollectionsMarshal.AsSpan(s.Glyphs), op.Start, op.End, maskRects, colorRects))
                {
                    return false;
                }
                break;
            case OpKind.Effect:
                if ((maskRects?.Count ?? 0) + (colorRects?.Count ?? 0) > 0 && op.Start < s.Effects.Count)
                {
                    IntPoint g = s.Effects[op.Start].Glyphs;
                    if (g.Y > g.X && !GlyphsUntouched(CollectionsMarshal.AsSpan(s.Glyphs), g.X, g.Y, maskRects, colorRects))
                    {
                        return false;
                    }
                }
                break;
        }
        return true;
    }

    /// <summary>
    /// glyphsUntouched reports whether none of glyphs lies where their atlas
    /// changed (maskRects, or colorRects for colored glyphs).
    /// </summary>
    static bool GlyphsUntouched(ReadOnlySpan<Glyph> glyphs, int start, int end, List<IntRect>? maskRects, List<IntRect>? colorRects)
    {
        for (int k = start; k < end; k++)
        {
            Glyph g = glyphs[k];
            List<IntRect>? rects = maskRects;
            if (g.Colored || g.Subpixel)
            {
                rects = colorRects;
            }
            if (rects == null)
            {
                continue;
            }
            IntRect at = IntRect.Rect(g.U, g.V, g.U + g.UW, g.V + g.VH);
            foreach (IntRect c in rects)
            {
                if (c.Overlaps(at))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>
    /// outsetEdges returns the pixels the box from x0, y0 to x1, y1 grown by d
    /// touches.
    /// </summary>
    internal static IntRect OutsetEdges(float x0, float y0, float x1, float y1, float d) =>
        IntRect.Rect((int)Math.Floor(x0 - d), (int)Math.Floor(y0 - d), (int)Math.Ceiling(x1 + d), (int)Math.Ceiling(y1 + d));

    internal static IntRect Outset(Rect rc, float d) =>
        IntRect.Rect((int)Math.Floor(rc.X - d), (int)Math.Floor(rc.Y - d), (int)Math.Ceiling(rc.X + rc.W + d), (int)Math.Ceiling(rc.Y + rc.H + d));

    /// <summary>Remember keeps what Diff needs of s, which Diff was given last,
    /// to compare the next scene with.</summary>
    public void Remember(Scene s)
    {
        Remembers++;
        Valid = true;
        W = s.Width;
        H = s.Height;
        Clear = s.Clear;
        Text = s.Text;
        Frame = s.Frame;
        Count = s.Ops.Count;
        (Raw, RawNext) = (RawNext, Raw);
        // A scene painted from the last one (KeptFrom) is followed by one
        // painted from it, as a window paints, which is compared by its Kept
        // runs: no op of it needs keeping, but where they draw (bounds, raw),
        // whether its clips hold reshaped ops (encloses) and its images'
        // versions. A scene painted whole, as a Recorder's are, is kept to
        // compare op by op.
        Stored = s.Frame == 0 || s.KeptFrom == 0;
        if (!Stored)
        {
            Ops.Clear();
            Effects.Clear();
            Glyphs.Clear();
            Stops.Clear();
            WideTable.Clear();
            Words.Clear();
            (BoundsRects, NextRects) = (NextRects, BoundsRects);
            (Encloses, Encloses2) = (Encloses2, Encloses);
            RememberVersions(s);
            MaskMark.Set(s.MaskAtlas);
            ColorMark.Set(s.ColorAtlas);
            return;
        }
        // Clear releases references to entries beyond the new list length.
        Ops.Clear();
        Ops.AddRange(s.Ops);
        Glyphs.Clear();
        Glyphs.AddRange(s.Glyphs);
        Stops.Clear();
        Stops.AddRange(s.Stops);
        WideTable.Clear();
        if (Wide)
        {
            WideTable.AddRange(s.Wide);
        }
        Effects.Clear();
        Effects.AddRange(s.Effects);
        // The uniforms' and the quads' words, which the scene reuses next
        // frame (Words), kept apart.
        Words.Clear();
        for (int i = 0; i < Effects.Count; i++)
        {
            PushWords(Effects[i].Uniforms);
            PushWords(Effects[i].WideUniforms);
            PushWords(Effects[i].Instances);
        }
        int at = 0;
        for (int i = 0; i < Effects.Count; i++)
        {
            ref EffectOp fx = ref CollectionsMarshal.AsSpan(Effects)[i];
            int n = fx.Uniforms.Count, w = fx.WideUniforms.Count, q = fx.Instances.Count;
            fx.Uniforms = new ListSlice<uint>(Words, at, n);
            if (fx.WideUniforms.List != null)
            {
                fx.WideUniforms = new ListSlice<uint>(Words, at + n, w);
            }
            if (fx.Instances.List != null)
            {
                fx.Instances = new ListSlice<uint>(Words, at + n + w, q);
            }
            at += n + w + q;
        }
        (BoundsRects, NextRects) = (NextRects, BoundsRects);
        (Encloses, Encloses2) = (Encloses2, Encloses);
        RememberVersions(s);
        MaskMark.Set(s.MaskAtlas);
        ColorMark.Set(s.ColorAtlas);
    }

    void PushWords(ListSlice<uint> src)
    {
        for (int i = 0; i < src.Count; i++)
        {
            Words.Add(src[i]);
        }
    }

    /// <summary>rememberVersions keeps the versions of the images of the ops of s.</summary>
    void RememberVersions(Scene s)
    {
        Versions.Clear();
        for (int i = 0; i < s.Ops.Count; i++)
        {
            ulong v = 0;
            var img = s.Ops[i].Image;
            if (img != null)
            {
                v = img.Version();
            }
            Versions.Add(v);
        }
    }

    /// <summary>Release forgets the last scene and lets go of what it kept.</summary>
    public void Release()
    {
        float reach = Reach;
        bool wide = Wide;
        ulong diffs = Diffs, remembers = Remembers;
        Valid = false;
        W = 0;
        H = 0;
        Clear = default;
        Text = default;
        Ops.Clear();
        Glyphs.Clear();
        Stops.Clear();
        Effects.Clear();
        WideTable.Clear();
        Words.Clear();
        BoundsRects = [];
        NextRects = [];
        Encloses = [];
        Encloses2 = [];
        Pushes.Clear();
        Corners = new ClipCorners();
        Versions.Clear();
        MaskMark = default;
        ColorMark = default;
        Damage = [];
        Clips = [];
        Pre = 0;
        Suf = 0;
        N = 0;
        M = 0;
        KeptFlags.Clear();
        Frame = 0;
        Count = 0;
        Stored = false;
        Raw = [];
        RawNext = [];
        KeptMode = false;
        From = [];
        UnchangedFlags = [];
        Used = [];
        Reach = reach;
        Wide = wide;
        Diffs = diffs + 1;
        Remembers = remembers + 1;
    }
}
