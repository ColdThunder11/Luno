// Coordinates text layout, glyph rasterization into Scene atlases, and painting
// glyphs into a Scene.

using System.Globalization;
using System.Numerics;
using Luno.Core;
using Luno.Scene;

namespace Luno.Text;

/// <summary>High-level text layout, glyph atlas cache, and Scene painter backed by an <see cref="ITextEngine"/>.</summary>
public sealed class TextSystem : IDisposable
{
    private const int ShortLayoutCacheCapacity = 256;
    private const int ShortLayoutMaxLength = 64;

    private readonly ITextEngine _engine;
    private readonly Dictionary<GlyphKey, CachedGlyph> _cache = [];
    private readonly Dictionary<ShortLayoutKey, LinkedListNode<(ShortLayoutKey Key, TextLayout Layout)>> _layoutCache = [];
    private readonly LinkedList<(ShortLayoutKey Key, TextLayout Layout)> _layoutLru = new();
    private ulong _maskEpoch = 1;
    private ulong _colorEpoch = 1;

    public Atlas MaskAtlas { get; }
    public Atlas ColorAtlas { get; }

    public TextSystem(ITextEngine engine, int initialAtlasSize = 512)
    {
        _engine = engine;
        MaskAtlas = new Atlas(1, initialAtlasSize, initialAtlasSize);
        ColorAtlas = new Atlas(4, initialAtlasSize, initialAtlasSize);
    }

    /// <summary>Lays out <paramref name="text"/> with multi-paragraph support, wrapping, alignment, and optional max-lines truncation.</summary>
    public TextLayout Layout(
        string text,
        in TextStyle style,
        float maxWidth = 0f,
        TextAlign align = TextAlign.Start,
        int maxLines = 0,
        bool ellipsis = false,
        ReadOnlySpan<TextSpan> spans = default,
        bool rtl = false,
        bool noWrap = false)
    {
        text ??= string.Empty;

        bool cacheable = spans.IsEmpty && text.Length <= ShortLayoutMaxLength;
        ShortLayoutKey cacheKey = default;
        if (cacheable)
        {
            cacheKey = new ShortLayoutKey(
                text, style, BitConverter.SingleToInt32Bits(maxWidth), align, maxLines, ellipsis, rtl, noWrap);
            if (_layoutCache.TryGetValue(cacheKey, out var cachedNode))
            {
                if (!ReferenceEquals(_layoutLru.First, cachedNode))
                {
                    _layoutLru.Remove(cachedNode);
                    _layoutLru.AddFirst(cachedNode);
                }
                return cachedNode.Value.Layout;
            }
        }

        Font primaryFont = _engine.ResolveFont(in style);
        float lineHeight = style.LineHeight > 0f ? style.LineHeight : primaryFont.DefaultLineHeight;
        if (lineHeight <= 0f) lineHeight = style.Size * 1.2f;

        // Split into paragraphs while tracking exact UTF-16 offsets.
        var rawLines = new List<(int Start, int End, ShapedRun[] Runs, float Width)>();
        bool truncated = false;

        int pos = 0;
        while (pos <= text.Length)
        {
            int nl = FindLineBreak(text, pos, out int breakLen);
            string para = (pos == 0 && nl == text.Length) ? text : text[pos..nl];
            TextSpan[] paraSpans = spans.IsEmpty ? [] : SliceSpans(spans, pos, nl);

            float shapeWidth = (noWrap && ellipsis && maxWidth > 0f) ? 0f : maxWidth;
            ShapedLine[] shaped = _engine.ShapeParagraph(para, in style, paraSpans, shapeWidth, rtl);
            if (shaped.Length == 0)
            {
                rawLines.Add((pos, pos, [], 0f));
            }
            else
            {
                foreach (ShapedLine sl in shaped)
                {
                    ShapedRun[] offsetRuns = OffsetRuns(sl.Runs, pos);
                    rawLines.Add((pos + sl.Start, pos + sl.End, offsetRuns, sl.Width));
                }
            }

            if (breakLen == 0)
            {
                break;
            }
            pos = nl + breakLen;
        }

        if (maxLines > 0 && rawLines.Count > maxLines)
        {
            rawLines.RemoveRange(maxLines, rawLines.Count - maxLines);
            truncated = true;

            if (ellipsis && rawLines.Count > 0)
            {
                var last = rawLines[^1];
                rawLines[^1] = ApplyEllipsis(text, last, in style, maxWidth, rtl);
            }
        }
        else if (ellipsis && maxWidth > 0f && rawLines.Count > 0 && rawLines[^1].Width > maxWidth + 0.5f)
        {
            truncated = true;
            var last = rawLines[^1];
            rawLines[^1] = ApplyEllipsis(text, last, in style, maxWidth, rtl);
        }

        float layoutWidth = 0f;
        foreach (var rl in rawLines)
        {
            if (rl.Width > layoutWidth) layoutWidth = rl.Width;
        }
        float alignBox = maxWidth > 0f ? maxWidth : layoutWidth;

        var finalLines = new LayoutLine[rawLines.Count];
        float y = 0f;
        for (int i = 0; i < rawLines.Count; i++)
        {
            var rl = rawLines[i];
            float maxAscent = primaryFont.Ascent;
            float maxDescent = primaryFont.Descent;
            float maxCapHeight = primaryFont.CapHeight;
            float maxFontSize = primaryFont.Size;
            foreach (ShapedRun run in rl.Runs)
            {
                if (run.Font.Ascent > maxAscent) maxAscent = run.Font.Ascent;
                if (run.Font.Descent > maxDescent) maxDescent = run.Font.Descent;
                if (run.Font.CapHeight > maxCapHeight) maxCapHeight = run.Font.CapHeight;
                if (run.Font.Size > maxFontSize) maxFontSize = run.Font.Size;
            }
            float actualLineH = MathF.Max(lineHeight, maxAscent + maxDescent);
            float leading = (actualLineH - (maxAscent + maxDescent)) * 0.5f;
            float baseline = y + leading + maxAscent;

            // Compute optical selection/caret vertical bounds tightly wrapped around actual glyph
            // ink rather than inflated WinAscent internal leading (e.g. Segoe UI's 1.08*em ascent)
            // or generous lineHeight half-leading, clamped cleanly inside [y, y + actualLineH].
            float opticalAscent = maxCapHeight > 0f
                ? MathF.Min(maxAscent, MathF.Max(maxCapHeight * 1.08f, maxFontSize * 0.78f))
                : MathF.Min(maxAscent, maxFontSize * 0.85f);
            float opticalDescent = MathF.Min(maxDescent, maxFontSize * 0.28f);
            float padTop = MathF.Max(1.5f, maxFontSize * 0.14f);
            float padBottom = MathF.Max(0.4f, maxFontSize * 0.03f);
            float selTop = MathF.Max(y, baseline - (opticalAscent + padTop));
            float selBottom = MathF.Min(y + actualLineH, baseline + opticalDescent + padBottom);
            float selHeight = selBottom > selTop ? selBottom - selTop : actualLineH;

            float offsetX = align switch
            {
                TextAlign.Center => MathF.Max(0f, (alignBox - rl.Width) * 0.5f),
                TextAlign.End => MathF.Max(0f, alignBox - rl.Width),
                _ => 0f,
            };

            finalLines[i] = new LayoutLine(rl.Start, rl.End, offsetX, y, baseline, actualLineH, rl.Width, rl.Runs, selTop, selHeight);
            y += actualLineH;
        }

        var layout = new TextLayout(text, style, spans.IsEmpty ? [] : spans.ToArray(), finalLines, layoutWidth, y, truncated);
        if (cacheable)
        {
            var node = _layoutLru.AddFirst((cacheKey, layout));
            _layoutCache[cacheKey] = node;
            if (_layoutCache.Count > ShortLayoutCacheCapacity && _layoutLru.Last is { } oldest)
            {
                _layoutLru.RemoveLast();
                _layoutCache.Remove(oldest.Value.Key);
            }
        }
        return layout;
    }

    /// <summary>
    /// Incrementally updates a plain-text <see cref="TextLayout"/> when <paramref name="nextText"/> appends
    /// onto <paramref name="previous"/> (preserving unchanged prefix paragraphs without re-shaping them).
    /// Falls back to full <see cref="Layout"/> whenever spans, truncation, or non-append edits apply.
    /// </summary>
    public TextLayout LayoutAppend(
        TextLayout previous,
        string nextText,
        in TextStyle style,
        float maxWidth = 0f,
        TextAlign align = TextAlign.Start,
        bool rtl = false)
    {
        nextText ??= string.Empty;
        string prevText = previous.Text;
        if (previous.Spans.Length > 0
            || previous.IsTruncated
            || previous.Style != style
            || align != TextAlign.Start
            || prevText.Length == 0
            || nextText.Length <= prevText.Length
            || !nextText.AsSpan().StartsWith(prevText.AsSpan()))
        {
            return Layout(nextText, in style, maxWidth, align, rtl: rtl);
        }

        // Back up to the start of the last paragraph in previous (and avoid splitting a CRLF pair).
        int searchEnd = prevText[^1] == '\r' ? prevText.Length - 1 : prevText.Length;
        int lastLf = searchEnd > 0 ? prevText.LastIndexOf('\n', searchEnd - 1) : -1;
        int lastCr = searchEnd > 0 ? prevText.LastIndexOf('\r', searchEnd - 1) : -1;
        int tailStart = Math.Max(lastLf, lastCr) + 1;
        if (tailStart <= 0)
        {
            return Layout(nextText, in style, maxWidth, align, rtl: rtl);
        }

        LayoutLine[] prevLines = previous.Lines;
        int keepCount = 0;
        float prefixY = 0f;
        float maxW = 0f;
        while (keepCount < prevLines.Length && prevLines[keepCount].Start < tailStart)
        {
            LayoutLine ln = prevLines[keepCount];
            prefixY = ln.Top + ln.Height;
            if (ln.Width > maxW) maxW = ln.Width;
            keepCount++;
        }
        if (keepCount == 0)
        {
            return Layout(nextText, in style, maxWidth, align, rtl: rtl);
        }

        string tailStr = nextText[tailStart..];
        TextLayout tailLayout = Layout(tailStr, in style, maxWidth, align, rtl: rtl);
        LayoutLine[] tailLines = tailLayout.Lines;

        var combined = new LayoutLine[keepCount + tailLines.Length];
        Array.Copy(prevLines, 0, combined, 0, keepCount);
        for (int i = 0; i < tailLines.Length; i++)
        {
            LayoutLine tl = tailLines[i];
            ShapedRun[] offsetRuns = OffsetRuns(tl.Runs, tailStart);
            combined[keepCount + i] = new LayoutLine(
                tl.Start + tailStart,
                tl.End + tailStart,
                tl.OffsetX,
                tl.Top + prefixY,
                tl.Baseline + prefixY,
                tl.Height,
                tl.Width,
                offsetRuns,
                tl.SelectionTop + prefixY,
                tl.SelectionHeight);
            if (tl.Width > maxW) maxW = tl.Width;
        }

        return new TextLayout(nextText, style, [], combined, maxW, prefixY + tailLayout.Height, isTruncated: false);
    }

    /// <summary>Paints <paramref name="layout"/> into <paramref name="scene"/> at (<paramref name="xDip"/>, <paramref name="yDip"/>) DIPs
    /// using <paramref name="scale"/> device pixels per DIP.</summary>
    public void Paint(
        Scene.Scene scene,
        TextLayout layout,
        float xDip,
        float yDip,
        float scale,
        Color color,
        bool allowSubpixel = false,
        float clipTopDip = float.NegativeInfinity,
        float clipBottomDip = float.PositiveInfinity)
    {
        if (layout.Lines.Length == 0 || scale <= 0f)
        {
            return;
        }

        (TextParams textParams, bool engineSubpixel) = _engine.GetTextParams();
        bool useSubpixel = allowSubpixel && engineSubpixel;
        scene.Text = textParams;
        scene.MaskAtlas = MaskAtlas;
        scene.ColorAtlas = ColorAtlas;

        int glyphStart = scene.Glyphs.Count;
        int scaleKey = (int)MathF.Round(scale * 64f);

        foreach (LayoutLine line in layout.Lines)
        {
            float lineTopDip = yDip + line.Top;
            if (lineTopDip + line.Height < clipTopDip) continue;
            if (lineTopDip > clipBottomDip) break;

            float baseX = (xDip + line.OffsetX) * scale;
            float baseY = _engine.SnapBaseline((yDip + line.Baseline) * scale);

            foreach (ShapedRun run in line.Runs)
            {
                foreach (ShapedGlyph sg in run.Glyphs)
                {
                    Font font = sg.Font;
                    bool subpixel = useSubpixel && !font.IsColor;
                    int bins = Math.Max(1, _engine.SubpixelBins(font, scale, subpixel));
                    float gx = baseX + sg.X * scale;
                    float gy = baseY + sg.Y * scale;

                    float floored = MathF.Floor(gx);
                    int bin = (int)MathF.Floor((gx - floored) * bins + 0.5f);
                    if (bin >= bins)
                    {
                        floored += 1f;
                        bin = 0;
                    }
                    float dx = (float)bin / bins;

                    CachedGlyph entry = GetOrRasterize(font, sg.GlyphId, scale, scaleKey, bin, dx, subpixel);
                    if (entry.UW == 0 || entry.VH == 0)
                    {
                        continue;
                    }

                    Color glyphColor = ResolveSpanColor(layout.Spans, sg.Cluster, color);
                    if (color.A < 255 && glyphColor != color)
                    {
                        glyphColor = new Color(glyphColor.R, glyphColor.G, glyphColor.B, (byte)(glyphColor.A * color.A / 255));
                    }
                    scene.Glyphs.Add(new Glyph
                    {
                        X = floored + entry.Left,
                        Y = MathF.Round(gy) + entry.Top,
                        W = entry.UW,
                        H = entry.VH,
                        U = entry.U,
                        V = entry.V,
                        UW = entry.UW,
                        VH = entry.VH,
                        Color = glyphColor,
                        Colored = entry.IsColor,
                        Subpixel = entry.IsSubpixel,
                        Thin = font.IsThin,
                    });
                }
            }
        }

        int glyphEnd = scene.Glyphs.Count;
        if (glyphEnd > glyphStart)
        {
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Glyphs,
                Start = glyphStart,
                End = glyphEnd,
                Color = color,
                Opacity = 1f,
            });
        }
    }

    private CachedGlyph GetOrRasterize(Font font, uint glyphId, float scale, int scaleKey, int bin, float dx, bool subpixel)
    {
        var key = new GlyphKey(font.NativeHandle, font.Size, glyphId, scaleKey, bin, subpixel);
        if (_cache.TryGetValue(key, out CachedGlyph cached))
        {
            if (cached.UW == 0 || cached.VH == 0)
            {
                return cached;
            }
            ulong epoch = cached.IsColor || cached.IsSubpixel ? _colorEpoch : _maskEpoch;
            if (epoch == cached.Generation)
            {
                return cached;
            }
        }

        GlyphBitmap bmp = _engine.RasterizeGlyph(font, glyphId, scale, dx, subpixel);
        if (bmp.IsEmpty)
        {
            var empty = default(CachedGlyph);
            _cache[key] = empty;
            return empty;
        }

        bool isColorAtlas = bmp.IsColor || bmp.IsSubpixel;
        Atlas atlas = isColorAtlas ? ColorAtlas : MaskAtlas;
        int bpp = atlas.BPP;
        (int ax, int ay, bool ok) = atlas.Alloc(bmp.Width, bmp.Height);
        if (!ok)
        {
            if (!atlas.Grow())
            {
                atlas.Reset();
                if (isColorAtlas) _colorEpoch++; else _maskEpoch++;
            }
            (ax, ay, ok) = atlas.Alloc(bmp.Width, bmp.Height);
            if (!ok)
            {
                return default;
            }
        }

        atlas.Put(ax, ay, bmp.Width, bmp.Height, bmp.Pixels, bmp.Width * bpp);
        ulong curEpoch = isColorAtlas ? _colorEpoch : _maskEpoch;
        var entry = new CachedGlyph(
            (ushort)ax, (ushort)ay, (ushort)bmp.Width, (ushort)bmp.Height,
            bmp.Left, bmp.Top, bmp.IsColor, bmp.IsSubpixel, curEpoch);
        _cache[key] = entry;
        return entry;
    }

    private (int Start, int End, ShapedRun[] Runs, float Width) ApplyEllipsis(
        string fullText,
        (int Start, int End, ShapedRun[] Runs, float Width) line,
        in TextStyle style,
        float maxWidth,
        bool rtl)
    {
        ShapedLine[] ellLines = _engine.ShapeParagraph("…", in style, ReadOnlySpan<TextSpan>.Empty, 0f, rtl);
        if (ellLines.Length == 0 || ellLines[0].Runs.Length == 0)
        {
            return line;
        }
        float ellWidth = ellLines[0].Width;
        float budget = maxWidth > 0f ? MathF.Max(0f, maxWidth - ellWidth) : line.Width;

        // Trim glyphs from the right of the line until the ellipsis fits.
        var keptRuns = new List<ShapedRun>();
        float pen = 0f;
        int endIndex = line.Start;
        bool trimmed = false;
        foreach (ShapedRun run in line.Runs)
        {
            var keptGlyphs = new List<ShapedGlyph>();
            foreach (ShapedGlyph g in run.Glyphs)
            {
                if (g.X + g.Advance > budget && (keptGlyphs.Count > 0 || keptRuns.Count > 0))
                {
                    trimmed = true;
                    break;
                }
                keptGlyphs.Add(g);
                pen = MathF.Max(pen, g.X + g.Advance);
                int clusterEnd = g.Cluster < fullText.Length
                    ? Math.Min(line.End, g.Cluster + Math.Max(1, StringInfo.GetNextTextElementLength(fullText, g.Cluster)))
                    : line.End;
                endIndex = Math.Max(endIndex, clusterEnd);
            }
            if (keptGlyphs.Count > 0)
            {
                keptRuns.Add(new ShapedRun(run.Font, run.Start, Math.Min(run.End, endIndex), keptGlyphs.ToArray()));
            }
            if (trimmed || pen >= budget)
            {
                break;
            }
        }

        // Append ellipsis run shifted to pen.
        foreach (ShapedRun er in ellLines[0].Runs)
        {
            var shifted = new ShapedGlyph[er.Glyphs.Length];
            for (int i = 0; i < er.Glyphs.Length; i++)
            {
                ShapedGlyph g = er.Glyphs[i];
                g.X += pen;
                g.Cluster = endIndex;
                shifted[i] = g;
            }
            keptRuns.Add(new ShapedRun(er.Font, endIndex, endIndex, shifted));
        }

        return (line.Start, endIndex, keptRuns.ToArray(), pen + ellWidth);
    }

    private static int FindLineBreak(string text, int start, out int breakLen)
    {
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                breakLen = (i + 1 < text.Length && text[i + 1] == '\n') ? 2 : 1;
                return i;
            }
            if (c == '\n')
            {
                breakLen = 1;
                return i;
            }
        }
        breakLen = 0;
        return text.Length;
    }

    private static TextSpan[] SliceSpans(ReadOnlySpan<TextSpan> spans, int paraStart, int paraEnd)
    {
        if (spans.IsEmpty) return [];
        var list = new List<TextSpan>();
        int prev = 0;
        foreach (TextSpan sp in spans)
        {
            int from = prev;
            int to = sp.End;
            prev = to;
            if (to <= paraStart || from >= paraEnd) continue;
            int localEnd = Math.Min(to, paraEnd) - paraStart;
            list.Add(sp with { End = localEnd });
        }
        return list.ToArray();
    }

    private static ShapedRun[] OffsetRuns(ShapedRun[] runs, int baseOffset)
    {
        if (baseOffset == 0 || runs.Length == 0) return runs;
        var result = new ShapedRun[runs.Length];
        for (int i = 0; i < runs.Length; i++)
        {
            ShapedRun r = runs[i];
            var glyphs = new ShapedGlyph[r.Glyphs.Length];
            for (int g = 0; g < glyphs.Length; g++)
            {
                glyphs[g] = r.Glyphs[g];
                glyphs[g].Cluster += baseOffset;
            }
            result[i] = new ShapedRun(r.Font, r.Start + baseOffset, r.End + baseOffset, glyphs);
        }
        return result;
    }

    private static Color ResolveSpanColor(TextSpan[] spans, int index, Color defaultColor)
    {
        if (spans.Length == 0 || index < 0) return defaultColor;
        // Spans are sorted by ascending exclusive End: binary search for the first span with End > index.
        int lo = 0, hi = spans.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (index < spans[mid].End) hi = mid - 1;
            else lo = mid + 1;
        }
        return lo < spans.Length ? (spans[lo].Color ?? defaultColor) : defaultColor;
    }

    public void Dispose()
    {
        _cache.Clear();
        _layoutCache.Clear();
        _layoutLru.Clear();
        _engine.Dispose();
    }

    private readonly record struct ShortLayoutKey(
        string Text, TextStyle Style, int MaxWidthBits, TextAlign Align,
        int MaxLines, bool Ellipsis, bool Rtl, bool NoWrap);

    private readonly record struct GlyphKey(nint FontHandle, float FontSize, uint GlyphId, int ScaleKey, int Bin, bool Subpixel);

    private readonly record struct CachedGlyph(
        ushort U, ushort V, ushort UW, ushort VH,
        int Left, int Top, bool IsColor, bool IsSubpixel, ulong Generation);
}
