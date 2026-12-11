// Ported in spirit from MyGo (MIT), internal/text/layout.go, caret.go & edit.go.
// Laid-out lines with caret positioning, hit testing, selection rectangles,
// and grapheme/word cursor navigation.

using System.Globalization;
using Luno.Core;

namespace Luno.Text;

/// <summary>Position and height of a text caret in DIPs relative to the layout's top-left.</summary>
public readonly record struct CaretInfo(float X, float Y, float Height, int LineIndex);

/// <summary>One laid-out visual line with vertical metrics and horizontal alignment offset.</summary>
public sealed class LayoutLine
{
    /// <summary>Start index in the full layout string (UTF-16 index).</summary>
    public int Start { get; }
    /// <summary>End index in the full layout string (UTF-16 index, excluding line break).</summary>
    public int End { get; }
    public float OffsetX { get; }
    public float Top { get; }
    public float Baseline { get; }
    public float Height { get; }
    /// <summary>Optically balanced top Y (in DIPs) for selection highlights and carets on this line.</summary>
    public float SelectionTop { get; }
    /// <summary>Optically balanced height (in DIPs) for selection highlights and carets on this line.</summary>
    public float SelectionHeight { get; }
    public float Width { get; }
    public ShapedRun[] Runs { get; }

    public LayoutLine(
        int start,
        int end,
        float offsetX,
        float top,
        float baseline,
        float height,
        float width,
        ShapedRun[] runs,
        float selectionTop = float.NaN,
        float selectionHeight = float.NaN)
    {
        Start = start;
        End = end;
        OffsetX = offsetX;
        Top = top;
        Baseline = baseline;
        Height = height;
        SelectionTop = float.IsNaN(selectionTop) ? top : selectionTop;
        SelectionHeight = float.IsNaN(selectionHeight) ? height : selectionHeight;
        Width = width;
        Runs = runs;
    }
}

/// <summary>An immutable laid-out block of text supporting painting, hit testing, carets, and selection.</summary>
public sealed class TextLayout
{
    public string Text { get; }
    public TextStyle Style { get; }
    public TextSpan[] Spans { get; }
    public LayoutLine[] Lines { get; }
    public float Width { get; }
    public float Height { get; }
    public bool IsTruncated { get; }

    internal TextLayout(string text, TextStyle style, TextSpan[] spans, LayoutLine[] lines, float width, float height, bool isTruncated)
    {
        Text = text;
        Style = style;
        Spans = spans;
        Lines = lines;
        Width = width;
        Height = height;
        IsTruncated = isTruncated;
    }

    /// <summary>Returns the caret geometry at UTF-16 string offset <paramref name="index"/>.</summary>
    public CaretInfo CaretAt(int index)
    {
        index = Math.Clamp(index, 0, Text.Length);
        if (Lines.Length == 0)
        {
            return new CaretInfo(0, 0, Style.Size, 0);
        }

        int lineIdx = FindLineForIndex(index);
        LayoutLine line = Lines[lineIdx];
        float x = XForIndexInLine(line, index);
        return new CaretInfo(x, line.SelectionTop, line.SelectionHeight, lineIdx);
    }

    /// <summary>Returns the UTF-16 string offset closest to point (<paramref name="x"/>, <paramref name="y"/>) in DIPs.</summary>
    public int HitTest(float x, float y)
    {
        if (Lines.Length == 0)
        {
            return 0;
        }
        int lineIdx = 0;
        if (y >= Lines[^1].Top + Lines[^1].Height)
        {
            lineIdx = Lines.Length - 1;
        }
        else if (y > Lines[0].Top)
        {
            for (int i = 0; i < Lines.Length; i++)
            {
                if (y < Lines[i].Top + Lines[i].Height)
                {
                    lineIdx = i;
                    break;
                }
            }
        }

        LayoutLine line = Lines[lineIdx];
        float localX = x - line.OffsetX;
        if (localX <= 0f || line.Runs.Length == 0)
        {
            return line.Start;
        }

        int bestIndex = line.End;
        float bestDist = MathF.Abs(localX - line.Width);

        foreach (ShapedRun run in line.Runs)
        {
            ShapedGlyph[] glyphs = run.Glyphs;
            for (int i = 0; i < glyphs.Length; i++)
            {
                ShapedGlyph g = glyphs[i];
                float left = g.X;
                float right = g.X + g.Advance;
                int clusterStart = g.Cluster;
                int clusterEnd = NextClusterInText(clusterStart, line.End);

                if (localX >= left && localX <= right)
                {
                    float mid = (left + right) * 0.5f;
                    bool trailing = localX >= mid;
                    return g.IsRtl ? (trailing ? clusterStart : clusterEnd) : (trailing ? clusterEnd : clusterStart);
                }

                float dLeft = MathF.Abs(localX - left);
                if (dLeft < bestDist)
                {
                    bestDist = dLeft;
                    bestIndex = g.IsRtl ? clusterEnd : clusterStart;
                }
                float dRight = MathF.Abs(localX - right);
                if (dRight < bestDist)
                {
                    bestDist = dRight;
                    bestIndex = g.IsRtl ? clusterStart : clusterEnd;
                }
            }
        }
        return Math.Clamp(bestIndex, line.Start, line.End);
    }

    /// <summary>Computes per-line highlight rectangles in DIPs for the selection range [start, end).</summary>
    public Rect[] SelectionRects(int start, int end)
    {
        if (start > end) (start, end) = (end, start);
        start = Math.Clamp(start, 0, Text.Length);
        end = Math.Clamp(end, 0, Text.Length);
        if (start == end || Lines.Length == 0)
        {
            return [];
        }

        var rects = new List<Rect>();
        for (int i = 0; i < Lines.Length; i++)
        {
            LayoutLine line = Lines[i];
            int lineMax = line.End;
            if (end <= line.Start && !(start == line.Start && end > line.Start))
            {
                break;
            }
            if (start > lineMax)
            {
                continue;
            }
            int s = Math.Max(start, line.Start);
            int e = Math.Min(end, lineMax);
            if (s == e && end > lineMax && i + 1 < Lines.Length)
            {
                // Represent selected newline at end of empty or wrapped line with a thin highlight.
                float x = XForIndexInLine(line, lineMax);
                rects.Add(new Rect(x, line.SelectionTop, MathF.Max(4f, Style.Size * 0.3f), line.SelectionHeight));
                continue;
            }
            if (e <= s)
            {
                continue;
            }

            float x0 = XForIndexInLine(line, s);
            float x1 = XForIndexInLine(line, e);
            if (x1 < x0) (x0, x1) = (x1, x0);
            if (x1 > x0)
            {
                rects.Add(new Rect(x0, line.SelectionTop, x1 - x0, line.SelectionHeight));
            }
        }
        return rects.ToArray();
    }

    /// <summary>Moves <paramref name="index"/> backward by one grapheme cluster (handling surrogate pairs & combining marks).</summary>
    public int MovePrevCluster(int index)
    {
        index = Math.Clamp(index, 0, Text.Length);
        if (index == 0) return 0;
        int[] elements = StringInfo.ParseCombiningCharacters(Text);
        int prev = 0;
        for (int i = 0; i < elements.Length; i++)
        {
            if (elements[i] >= index) break;
            prev = elements[i];
        }
        return prev;
    }

    /// <summary>Moves <paramref name="index"/> forward by one grapheme cluster.</summary>
    public int MoveNextCluster(int index)
    {
        index = Math.Clamp(index, 0, Text.Length);
        if (index >= Text.Length) return Text.Length;
        return NextClusterInText(index, Text.Length);
    }

    /// <summary>Moves <paramref name="index"/> backward to the start of the previous word.</summary>
    public int MovePrevWord(int index)
    {
        index = Math.Clamp(index, 0, Text.Length);
        if (index == 0) return 0;
        int i = MovePrevCluster(index);
        while (i > 0 && char.IsWhiteSpace(Text[i]))
        {
            i = MovePrevCluster(i);
        }
        if (i == 0) return 0;
        bool isWord = IsWordChar(Text, i);
        while (i > 0)
        {
            int prev = MovePrevCluster(i);
            if (char.IsWhiteSpace(Text[prev]) || IsWordChar(Text, prev) != isWord)
            {
                break;
            }
            i = prev;
        }
        return i;
    }

    /// <summary>Moves <paramref name="index"/> forward to the end of the next word.</summary>
    public int MoveNextWord(int index)
    {
        index = Math.Clamp(index, 0, Text.Length);
        if (index >= Text.Length) return Text.Length;
        int i = index;
        while (i < Text.Length && char.IsWhiteSpace(Text[i]))
        {
            i = MoveNextCluster(i);
        }
        if (i >= Text.Length) return Text.Length;
        bool isWord = IsWordChar(Text, i);
        while (i < Text.Length)
        {
            int next = MoveNextCluster(i);
            if (next >= Text.Length || char.IsWhiteSpace(Text[next]) || IsWordChar(Text, next) != isWord)
            {
                return next;
            }
            i = next;
        }
        return Text.Length;
    }

    private int FindLineForIndex(int index)
    {
        for (int i = 0; i < Lines.Length; i++)
        {
            LayoutLine line = Lines[i];
            if (index >= line.Start && index <= line.End)
            {
                // If index sits at a soft wrap boundary, prefer the line that starts with it when not at end of paragraph.
                if (index == line.End && i + 1 < Lines.Length && Lines[i + 1].Start == index)
                {
                    continue;
                }
                return i;
            }
            if (index < line.Start)
            {
                return Math.Max(0, i - 1);
            }
        }
        return Lines.Length - 1;
    }

    private float XForIndexInLine(LayoutLine line, int index)
    {
        if (index <= line.Start || line.Runs.Length == 0)
        {
            return line.OffsetX;
        }
        if (index >= line.End)
        {
            return line.OffsetX + line.Width;
        }
        foreach (ShapedRun run in line.Runs)
        {
            ShapedGlyph[] glyphs = run.Glyphs;
            int i = 0;
            while (i < glyphs.Length)
            {
                int cluster = glyphs[i].Cluster;
                bool isRtl = glyphs[i].IsRtl;
                float minX = glyphs[i].X;
                float maxX = glyphs[i].X + glyphs[i].Advance;
                int j = i + 1;
                while (j < glyphs.Length && glyphs[j].Cluster == cluster)
                {
                    if (glyphs[j].X < minX) minX = glyphs[j].X;
                    float right = glyphs[j].X + glyphs[j].Advance;
                    if (right > maxX) maxX = right;
                    j++;
                }

                if (cluster == index)
                {
                    return line.OffsetX + (isRtl ? maxX : minX);
                }

                int clusterEnd = j < glyphs.Length
                    ? Math.Clamp(glyphs[j].Cluster, cluster + 1, line.End)
                    : Math.Clamp(run.End, NextClusterInText(cluster, line.End), line.End);
                if (clusterEnd <= cluster)
                {
                    clusterEnd = NextClusterInText(cluster, line.End);
                }

                if (index > cluster && index < clusterEnd)
                {
                    float frac = (float)(index - cluster) / (clusterEnd - cluster);
                    float spanW = maxX - minX;
                    return line.OffsetX + (isRtl ? maxX - spanW * frac : minX + spanW * frac);
                }

                i = j;
            }
        }
        return line.OffsetX + line.Width;
    }

    private int NextClusterInText(int index, int limit)
    {
        if (index >= limit) return limit;
        int len = StringInfo.GetNextTextElementLength(Text, index);
        return Math.Min(limit, index + Math.Max(1, len));
    }

    private static bool IsWordChar(string s, int index)
    {
        char c = s[index];
        return char.IsLetterOrDigit(c) || c == '_';
    }
}
