// Ported from MyGo (MIT), internal/scene/kept.go.

using System.Collections.Generic;
using System.Runtime.InteropServices;
using Luno.Core;

namespace Luno.Scene;

public partial class Scene
{
    /// <summary>
    /// KeepSame adds to the Kept runs of s the ops it painted anew that are
    /// the same as the ones of prev, the scene painted before it, they took
    /// the place of: between two runs of ops copied, the ops of each scene
    /// there are compared as a Differ compares scenes, from both ends, and in
    /// place when there are as many. A node painted anew because something of
    /// it changed (a field's text, a button's color) paints its other ops as
    /// they were, which then count as kept, so that only what changed is
    /// damaged. prev must still hold what it held as s copied from it.
    ///
    /// Ops are compared by what they hold, glyphs, stops, effects and wide
    /// colors included; what lies outside the scenes (the pixels of images and
    /// atlases, and whether a clip holds a reshaped op) is the Differ's to
    /// compare.
    /// </summary>
    public void KeepSame(Scene? prev)
    {
        if (KeptFrom == 0 || prev == null || prev.Frame != KeptFrom)
        {
            Kept.Clear();
            return;
        }
        List<KeptRun> runs = ValidKept(prev.Ops.Count);
        List<KeptRun> outRuns = keptSpare;
        int at = 0, from = 0;
        KeptRun end = new KeptRun { At = Ops.Count, From = prev.Ops.Count };
        for (int k = 0; k <= runs.Count; k++)
        {
            KeptRun r = k < runs.Count ? runs[k] : end;
            // The gap before the run: ops at to r.At here, from to r.From in
            // prev.
            int n = r.From - from, m = r.At - at;
            int pre = 0;
            while (pre < n && pre < m && SameContent(prev, from + pre, this, at + pre))
            {
                pre++;
            }
            KeepRun(outRuns, at, from, pre);
            int suf = 0;
            while (suf < n - pre && suf < m - pre && SameContent(prev, r.From - 1 - suf, this, r.At - 1 - suf))
            {
                suf++;
            }
            if (n == m)
            {
                for (int i = pre; i < n - suf; i++)
                {
                    if (SameContent(prev, from + i, this, at + i))
                    {
                        KeepRun(outRuns, at + i, from + i, 1);
                    }
                }
            }
            KeepRun(outRuns, r.At - suf, r.From - suf, suf);
            KeepRun(outRuns, r.At, r.From, r.N);
            at = r.At + r.N;
            from = r.From + r.N;
        }
        keptSpare = Kept;
        Kept = outRuns;
    }

    /// <summary>keep, Go's closure in KeepSame: the run before joined when
    /// this continues it.</summary>
    static void KeepRun(List<KeptRun> outRuns, int at, int from, int n)
    {
        if (n <= 0)
        {
            return;
        }
        if (outRuns.Count > 0)
        {
            ref KeptRun last = ref CollectionsMarshal.AsSpan(outRuns)[outRuns.Count - 1];
            if (last.At + last.N == at && last.From + last.N == from)
            {
                last.N += n;
                return;
            }
        }
        outRuns.Add(new KeptRun(at, from, n));
    }

    /// <summary>
    /// validKept returns the runs of s.Kept that are in order both in s and in
    /// the scene of prevOps ops they were copied from, within both: a run out
    /// of order (as rows a list reordered) counts as painted anew.
    /// </summary>
    List<KeptRun> ValidKept(int prevOps)
    {
        int runsCount = 0;
        int at = 0, from = 0;
        Span<KeptRun> kept = CollectionsMarshal.AsSpan(Kept);
        for (int i = 0; i < kept.Length; i++)
        {
            KeptRun r = kept[i];
            if (r.N <= 0 || r.At < at || r.From < from || r.At + r.N > Ops.Count || r.From + r.N > prevOps)
            {
                continue;
            }
            kept[runsCount++] = r;
            at = r.At + r.N;
            from = r.From + r.N;
        }
        Kept.RemoveRange(runsCount, Kept.Count - runsCount);
        return Kept;
    }

    /// <summary>
    /// sameContent reports whether op i of a holds what op j of b does: its
    /// fields, but for where its glyphs, stops, effect and wide colors are in
    /// its scene's lists, and those.
    /// </summary>
    internal static bool SameContent(Scene a, int i, Scene b, int j)
    {
        // Most ops painted anew differ in their kind, box or color: told
        // apart before copying them.
        {
            Op p = a.Ops[i], q = b.Ops[j];
            if (p.Kind != q.Kind || p.Rect != q.Rect || p.Color != q.Color)
            {
                return false;
            }
        }
        Op x = a.Ops[i], y = b.Ops[j];
        int gxStart = 0, gxCount = 0, gyStart = 0, gyCount = 0;
        if (x.Kind == OpKind.Glyphs)
        {
            if (!InRange(x.Start, x.End, a.Glyphs.Count) || !InRange(y.Start, y.End, b.Glyphs.Count))
            {
                return false;
            }
            gxStart = x.Start;
            gxCount = x.End - x.Start;
            gyStart = y.Start;
            gyCount = y.End - y.Start;
        }
        else if (x.Kind == OpKind.Effect)
        {
            if (x.Start >= a.Effects.Count || y.Start >= b.Effects.Count || x.Start < 0 || y.Start < 0)
            {
                return false;
            }
            ref EffectOp ex = ref CollectionsMarshal.AsSpan(a.Effects)[x.Start];
            ref EffectOp ey = ref CollectionsMarshal.AsSpan(b.Effects)[y.Start];
            if (!ex.Same(in ey))
            {
                return false;
            }
            if (!InRange(ex.Glyphs.X, ex.Glyphs.Y, a.Glyphs.Count) || !InRange(ey.Glyphs.X, ey.Glyphs.Y, b.Glyphs.Count))
            {
                return false;
            }
            gxStart = ex.Glyphs.X;
            gxCount = ex.Glyphs.Y - ex.Glyphs.X;
            gyStart = ey.Glyphs.X;
            gyCount = ey.Glyphs.Y - ey.Glyphs.X;
        }
        if (!SameStops(a.Stops, x.Stops, b.Stops, y.Stops) || !SameWideIn(a, x.Wide, b, y.Wide))
        {
            return false;
        }
        x.Start = 0;
        x.End = 0;
        y.Start = 0;
        y.End = 0;
        x.Stops = default;
        y.Stops = default;
        x.Wide = 0;
        y.Wide = 0;
        if (x != y || gxCount != gyCount)
        {
            return false;
        }
        for (int k = 0; k < gxCount; k++)
        {
            Glyph g = a.Glyphs[gxStart + k], h = b.Glyphs[gyStart + k];
            if (!SameWideIn(a, g.Wide, b, h.Wide))
            {
                return false;
            }
            g.Wide = 0;
            h.Wide = 0;
            if (g != h)
            {
                return false;
            }
        }
        return true;
    }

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

    static bool InRange(int start, int end, int n) => start >= 0 && start <= end && end <= n;

    /// <summary>
    /// sameWideIn reports whether the colors outside the sRGB gamut that wa
    /// points at in a's list are those wb points at in b's.
    /// </summary>
    static bool SameWideIn(Scene a, ushort wa, Scene b, ushort wb)
    {
        if (wa == 0 || wb == 0)
        {
            return wa == wb;
        }
        if (wa > a.Wide.Count || wb > b.Wide.Count)
        {
            return false;
        }
        return a.Wide[wa - 1] == b.Wide[wb - 1];
    }
}
