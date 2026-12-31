// Two-phase Flexbox (Column/Row) layout engine for Luno.Ui in DIP coordinates.
// Integrates Luno.Text for intrinsic and width-constrained text measurement.

using System;
using System.Buffers;
using Luno.Core;
using Luno.Text;

namespace Luno.Ui;

internal readonly record struct InheritedText(
    string Family,
    float Size,
    FontWeight Weight,
    bool Italic,
    float LineHeight,
    Color Color)
{
    public static readonly InheritedText Default = new(
        "system-ui",
        14f,
        FontWeight.Regular,
        false,
        0f,
        new Color(242, 246, 255, 255));

    public InheritedText Resolve(Style style) => new(
        style.FontFamily ?? Family,
        style.FontSize ?? Size,
        style.FontWeight ?? Weight,
        style.Italic ?? Italic,
        style.LineHeight ?? LineHeight,
        style.TextColor ?? Color);

    public TextStyle ToTextStyle() => new(Family, Size, Weight, Italic, LineHeight);
}

internal sealed class LayoutEngine(TextSystem textSystem)
{
    private const float Unbounded = 1e6f;
    internal const float VerticalScrollbarGutter = 12f;

    internal int MeasureCacheHits { get; private set; }
    internal int ArrangeCacheHits { get; private set; }
    internal int MinSizeCacheHits { get; private set; }
    internal ulong LayoutVersion { get; private set; }
    internal void ResetStats() { MeasureCacheHits = 0; ArrangeCacheHits = 0; MinSizeCacheHits = 0; }

    public void Layout(Element root, float viewportWidth, float viewportHeight, InheritedText rootText)
    {
        Measure(root, viewportWidth, viewportHeight, rootText);
        Arrange(root, new Rect(0f, 0f, viewportWidth, viewportHeight), rootText);
        LayoutVersion++;
    }

    public (float Width, float Height) Measure(Element el, float availW, float availH, InheritedText inherited)
    {
        if (!el.IsVisible)
        {
            el.MeasuredSize = (0f, 0f);
            el.HasMeasureCache = true;
            el.CachedAvailW = availW;
            el.CachedAvailH = availH;
            el.CachedMeasureText = inherited;
            return (0f, 0f);
        }

        Style s = el.Style;
        InheritedText textProps = inherited.Resolve(s);
        float maxW = ClampUpper(s.Width ?? availW, s.MaxWidth);
        float maxH = ClampUpper(s.Height ?? availH, s.MaxHeight);

        if ((el.Dirty & (DirtyFlags.Layout | DirtyFlags.SubtreeLayout)) == 0
            && el.HasMeasureCache
            && SameFloat(el.CachedAvailW, maxW)
            && SameFloat(el.CachedAvailH, maxH)
            && el.CachedMeasureText == textProps)
        {
            MeasureCacheHits++;
            return el.MeasuredSize;
        }

        Edges pad = s.Padding ?? Edges.Zero;
        float border = (s.BorderWidth ?? 0f) * 2f;
        float chromeW = pad.Horizontal + border;
        float chromeH = pad.Vertical + border;

        float innerAvailW = MathF.Max(0f, maxW - chromeW);
        float innerAvailH = MathF.Max(0f, maxH - chromeH);

        float contentW = 0f;
        float contentH = 0f;

        if (el.Kind == ElementKind.Text)
        {
            TextLayout tl = EnsureTextLayout(el, textProps, s, innerAvailW);
            contentW = tl.Width;
            contentH = tl.Height;
        }
        else if (el.Kind == ElementKind.Box && el.Children.Count > 0)
        {
            bool isRow = (s.Direction ?? Direction.Column) == Direction.Row;
            bool isWrap = isRow && (s.FlexWrap ?? false);
            bool isScroll = (s.Overflow ?? Overflow.Visible) == Overflow.Scroll;
            float gap = s.Gap ?? 0f;
            int visibleCount = 0;

            float mainSum = 0f;
            float crossMax = 0f;

            if (el.IsStack || el.GridColumns > 0)
            {
                (contentW, contentH) = MeasureCells(el, innerAvailW, innerAvailH, gap, textProps);
                el.ScrollContentWidth = contentW;
                el.ScrollContentHeight = contentH;
            }
            else if (isWrap)
            {
                float lineW = 0f;
                float lineH = 0f;
                float totalH = 0f;
                float maxLineW = 0f;
                bool anyOnLine = false;

                for (int i = 0; i < el.Children.Count; i++)
                {
                    Element child = el.Children[i];
                    if (!child.IsVisible || child.IsExiting) continue;
                    if (child.Style.Position == PositionMode.Absolute)
                    {
                        Measure(child, innerAvailW, innerAvailH, textProps);
                        continue;
                    }
                    Edges cm = child.Style.Margin ?? Edges.Zero;
                    (float cw, float ch) = Measure(child, MathF.Max(0f, innerAvailW - cm.Horizontal), MathF.Max(0f, innerAvailH - cm.Vertical), textProps);
                    float outerW = cw + cm.Horizontal;
                    float outerH = ch + cm.Vertical;

                    if (anyOnLine && lineW + gap + outerW > innerAvailW + 0.5f)
                    {
                        if (lineW > maxLineW) maxLineW = lineW;
                        totalH += lineH + gap;
                        lineW = outerW;
                        lineH = outerH;
                    }
                    else
                    {
                        lineW = anyOnLine ? lineW + gap + outerW : outerW;
                        if (outerH > lineH) lineH = outerH;
                        anyOnLine = true;
                    }
                }
                if (anyOnLine)
                {
                    if (lineW > maxLineW) maxLineW = lineW;
                    totalH += lineH;
                }
                contentW = maxLineW;
                contentH = totalH;
                el.ScrollContentWidth = contentW;
                el.ScrollContentHeight = contentH;
            }
            else
            {
                // Pass 1: measure non-growing children first to determine remaining main space for flex-grow children.
                float totalGrow = 0f;
                for (int i = 0; i < el.Children.Count; i++)
                {
                    Element child = el.Children[i];
                    if (!child.IsVisible || child.IsExiting) continue;
                    if (child.Style.Position == PositionMode.Absolute)
                    {
                        Measure(child, innerAvailW, innerAvailH, textProps);
                        continue;
                    }
                    visibleCount++;
                    totalGrow += child.Style.FlexGrow ?? 0f;
                }
                float totalGap = visibleCount > 1 ? gap * (visibleCount - 1) : 0f;
                float remainingMain = isScroll ? Unbounded : MathF.Max(0f, (isRow ? innerAvailW : innerAvailH) - totalGap);

                // Pass 1a: measure non-shrinking (fixed/NoShrink) non-grow children first so they reserve
                // their non-negotiable space from remainingMain without starving shrinkable siblings.
                for (int i = 0; i < el.Children.Count; i++)
                {
                    Element child = el.Children[i];
                    if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                    if ((child.Style.FlexGrow ?? 0f) > 0f && !isScroll && totalGrow > 0f) continue;
                    bool childNoShrink = (child.Style.FlexShrink ?? 1f) == 0f || (child.Style.NoEllipsis ?? false);
                    if (!childNoShrink) continue;

                    Edges cm = child.Style.Margin ?? Edges.Zero;
                    float childAvailW = isRow ? Unbounded : MathF.Max(0f, innerAvailW - cm.Horizontal);
                    float childAvailH = isScroll && !isRow ? Unbounded : MathF.Max(0f, innerAvailH - cm.Vertical);

                    (float cw, float ch) = Measure(child, childAvailW, childAvailH, textProps);
                    float outerW = cw + cm.Horizontal;
                    float outerH = ch + cm.Vertical;
                    if (isRow)
                    {
                        mainSum += outerW;
                        if (outerH > crossMax) crossMax = outerH;
                        if (!isScroll) remainingMain = MathF.Max(0f, remainingMain - outerW);
                    }
                    else
                    {
                        mainSum += outerH;
                        if (outerW > crossMax) crossMax = outerW;
                        if (!isScroll) remainingMain = MathF.Max(0f, remainingMain - outerH);
                    }
                }

                // Pass 1b: measure shrinkable non-grow children against the same post-fixed remainingMain
                // so earlier siblings do not starve later siblings; Arrange shares any overflow proportionally.
                float shrinkAvailMain = remainingMain;
                for (int i = 0; i < el.Children.Count; i++)
                {
                    Element child = el.Children[i];
                    if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                    if ((child.Style.FlexGrow ?? 0f) > 0f && !isScroll && totalGrow > 0f) continue;
                    bool childNoShrink = (child.Style.FlexShrink ?? 1f) == 0f || (child.Style.NoEllipsis ?? false);
                    if (childNoShrink) continue;

                    Edges cm = child.Style.Margin ?? Edges.Zero;
                    float childAvailW = isScroll && isRow ? Unbounded : MathF.Max(0f, innerAvailW - cm.Horizontal);
                    float childAvailH = isScroll && !isRow ? Unbounded : MathF.Max(0f, innerAvailH - cm.Vertical);
                    if (!isScroll && isRow)
                    {
                        childAvailW = MathF.Min(childAvailW, MathF.Max(0f, shrinkAvailMain - cm.Horizontal));
                    }
                    else if (!isScroll && !isRow)
                    {
                        childAvailH = MathF.Min(childAvailH, MathF.Max(0f, shrinkAvailMain - cm.Vertical));
                    }

                    (float cw, float ch) = Measure(child, childAvailW, childAvailH, textProps);
                    float outerW = cw + cm.Horizontal;
                    float outerH = ch + cm.Vertical;
                    if (isRow)
                    {
                        mainSum += outerW;
                        if (outerH > crossMax) crossMax = outerH;
                    }
                    else
                    {
                        mainSum += outerH;
                        if (outerW > crossMax) crossMax = outerW;
                    }
                }

                // Pass 1c: when shrinkable children in a bounded Row overflow innerAvailW, Arrange will shrink
                // their widths proportionally. Re-measure each shrunk child at its post-shrink width so wrapping
                // text updates its multi-line height and never overflows into subsequent Column siblings.
                if (isRow && !isScroll && innerAvailW < Unbounded * 0.5f && mainSum + totalGap > innerAvailW + 0.5f)
                {
                    float deficit = (mainSum + totalGap) - innerAvailW;
                    float totalWeight = 0f;
                    for (int i = 0; i < el.Children.Count; i++)
                    {
                        Element child = el.Children[i];
                        if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                        if ((child.Style.FlexGrow ?? 0f) > 0f && totalGrow > 0f) continue;
                        float shrink = (child.Style.NoEllipsis ?? false) ? 0f : (child.Style.FlexShrink ?? 1f);
                        if (shrink > 0f && child.MeasuredSize.Width > 0f)
                        {
                            totalWeight += shrink * MathF.Max(child.MeasuredSize.Width, 1f);
                        }
                    }
                    if (totalWeight > 0f)
                    {
                        float recomputedMain = 0f;
                        for (int i = 0; i < el.Children.Count; i++)
                        {
                            Element child = el.Children[i];
                            if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                            if ((child.Style.FlexGrow ?? 0f) > 0f && totalGrow > 0f) continue;
                            Edges cm = child.Style.Margin ?? Edges.Zero;
                            float shrink = (child.Style.NoEllipsis ?? false) ? 0f : (child.Style.FlexShrink ?? 1f);
                            float curW = child.MeasuredSize.Width;
                            if (shrink > 0f && curW > 0f)
                            {
                                float weight = shrink * MathF.Max(curW, 1f);
                                float shrunkW = ClampBounds(MathF.Max(0f, curW - deficit * (weight / totalWeight)),
                                    child.Style.MinWidth, child.Style.MaxWidth);
                                if (shrunkW < curW - 0.5f)
                                {
                                    float childAvailH = MathF.Max(0f, innerAvailH - cm.Vertical);
                                    (float newW, float newH) = Measure(child, shrunkW, childAvailH, textProps);
                                    curW = newW;
                                    float outerH = newH + cm.Vertical;
                                    if (outerH > crossMax) crossMax = outerH;
                                }
                            }
                            recomputedMain += curW + cm.Horizontal;
                        }
                        mainSum = recomputedMain;
                    }
                }

                if (!isScroll)
                {
                    remainingMain = MathF.Max(0f, (isRow ? innerAvailW : innerAvailH) - totalGap - mainSum);
                }

                // Pass 2: measure flex-grow children against their actual remaining main-axis share
                // so wrapping text inside flex-grow columns/rows measures accurate multi-line heights.
                if (totalGrow > 0f && !isScroll)
                {
                    float sharePool = MathF.Max(0f, remainingMain);
                    for (int i = 0; i < el.Children.Count; i++)
                    {
                        Element child = el.Children[i];
                        if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                        float grow = child.Style.FlexGrow ?? 0f;
                        if (grow <= 0f) continue;

                        Edges cm = child.Style.Margin ?? Edges.Zero;
                        float share = sharePool * (grow / totalGrow);
                        float childAvailW = isRow
                            ? MathF.Max(0f, share - cm.Horizontal)
                            : MathF.Max(0f, innerAvailW - cm.Horizontal);
                        float childAvailH = isRow
                            ? MathF.Max(0f, innerAvailH - cm.Vertical)
                            : MathF.Max(0f, share - cm.Vertical);

                        (float cw, float ch) = Measure(child, childAvailW, childAvailH, textProps);
                        float outerW = cw + cm.Horizontal;
                        float outerH = ch + cm.Vertical;
                        if (isRow)
                        {
                            mainSum += outerW;
                            if (outerH > crossMax) crossMax = outerH;
                        }
                        else
                        {
                            mainSum += outerH;
                            if (outerW > crossMax) crossMax = outerW;
                        }
                    }
                }

                mainSum += totalGap;
                contentW = isRow ? mainSum : crossMax;
                contentH = isRow ? crossMax : mainSum;
                el.ScrollContentWidth = contentW;
                el.ScrollContentHeight = contentH;
            }
        }
        else
        {
            el.ScrollContentWidth = contentW;
            el.ScrollContentHeight = contentH;
        }

        float w = s.Width ?? (contentW + chromeW);
        float h = s.Height ?? (contentH + chromeH);
        if (el.Kind == ElementKind.Box && (s.Overflow ?? Overflow.Visible) == Overflow.Scroll)
        {
            bool isScrollRow = (s.Direction ?? Direction.Column) == Direction.Row;
            if (!s.Height.HasValue && !isScrollRow && maxH < Unbounded * 0.5f) h = MathF.Min(h, maxH);
            if (!s.Width.HasValue && isScrollRow && maxW < Unbounded * 0.5f) w = MathF.Min(w, maxW);
        }
        w = ClampBounds(w, s.MinWidth, s.MaxWidth);
        h = ClampBounds(h, s.MinHeight, s.MaxHeight);

        el.MeasuredSize = (w, h);
        el.HasMeasureCache = true;
        el.CachedAvailW = maxW;
        el.CachedAvailH = maxH;
        el.CachedMeasureText = textProps;
        return (w, h);
    }

    public void Arrange(Element el, Rect bounds, InheritedText inherited)
    {
        if ((el.Dirty & (DirtyFlags.Layout | DirtyFlags.SubtreeLayout)) == 0
            && el.HasArrangeCache
            && el.Arranging is null
            && SameRect(el.CachedArrangeRect, bounds)
            && el.CachedArrangeText == inherited)
        {
            ArrangeCacheHits++;
            return;
        }

        if (!SameRect(el.LayoutRect, bounds))
        {
            el.MarkPaintDirtyFromLayout();
        }
        el.LayoutRect = bounds;
        el.Dirty &= ~(DirtyFlags.Layout | DirtyFlags.SubtreeLayout);
        el.HasArrangeCache = true;
        el.CachedArrangeRect = bounds;
        el.CachedArrangeText = inherited;

        if (!el.IsVisible)
        {
            return;
        }

        Style s = el.Style;
        InheritedText textProps = inherited.Resolve(s);
        Edges pad = s.Padding ?? Edges.Zero;
        float border = s.BorderWidth ?? 0f;
        float innerX = bounds.X + pad.Left + border;
        float innerY = bounds.Y + pad.Top + border;
        float innerW = MathF.Max(0f, bounds.W - pad.Horizontal - border * 2f);
        float innerH = MathF.Max(0f, bounds.H - pad.Vertical - border * 2f);

        if (el.Kind == ElementKind.Text)
        {
            EnsureTextLayout(el, textProps, s, innerW);
            return;
        }

        if (el.Arranging is { } resize)
        {
            float arrangeW = innerW;
            if (el.ScrollbarMetricsProvider is { } provider)
            {
                (float ch, float vh, _) = provider();
                if (ch > vh + 0.5f)
                {
                    float gutter = MathF.Max(0f, VerticalScrollbarGutter - pad.Right);
                    if (gutter > 0f && arrangeW > gutter + 1f) arrangeW -= gutter;
                }
            }
            resize(arrangeW, innerH);
            // Virtualized children can mount after measurement on the first frame or resize.
            if ((el.Dirty & (DirtyFlags.Layout | DirtyFlags.SubtreeLayout)) != 0)
            {
                foreach (var child in el.Children) Measure(child, arrangeW, innerH, textProps);
                el.Dirty &= ~(DirtyFlags.Layout | DirtyFlags.SubtreeLayout);
            }
        }
        int count = el.Children.Count;
        if (count == 0) return;

        bool isRow = (s.Direction ?? Direction.Column) == Direction.Row;
        bool isWrap = isRow && (s.FlexWrap ?? false);
        bool isScroll = (s.Overflow ?? Overflow.Visible) == Overflow.Scroll;
        float gap = s.Gap ?? 0f;
        Align defaultAlign = s.AlignItems ?? Align.Stretch;
        Justify justify = s.JustifyContent ?? Justify.Start;

        float mainAvail = isRow ? innerW : innerH;
        float crossAvail = isRow ? innerH : innerW;

        int[]? rentedVisIdx = count > 64 ? ArrayPool<int>.Shared.Rent(count) : null;
        Span<int> visIdx = rentedVisIdx is not null ? rentedVisIdx.AsSpan(0, count) : stackalloc int[count];
        float[]? rentedMainSizes = null;
        try
        {
        int visCount = 0;
        for (int i = 0; i < count; i++)
        {
            Element ch = el.Children[i];
            if (!ch.IsVisible)
            {
                if (!SameRect(ch.LayoutRect, default))
                {
                    ch.MarkPaintDirtyFromLayout();
                }
                ch.LayoutRect = default;
            }
            else if (ch.IsExiting)
            {
                // Keep ghost element at its last laid-out rect while exiting.
            }
            else if (ch.Style.Position == PositionMode.Absolute)
            {
                ArrangeAbsolute(ch, innerX, innerY, innerW, innerH, textProps);
            }
            else
            {
                visIdx[visCount++] = i;
            }
        }
        if (visCount == 0)
        {
            if (el.ScrollbarMetricsProvider == null) el.ScrollX = el.ScrollY = 0f;
            return;
        }

        if (el.IsStack || el.GridColumns > 0)
        {
            float cellsW = innerW;
            if (isScroll && el.ScrollContentHeight > innerH + 0.5f)
            {
                float gutter = MathF.Max(0f, VerticalScrollbarGutter - pad.Right);
                if (gutter > 0f && cellsW > gutter + 1f) cellsW -= gutter;
            }
            ArrangeCells(el, visIdx[..visCount], innerX, innerY, cellsW, innerH, gap, textProps);
            return;
        }

        if (isWrap)
        {
            float wrapW = innerW;
            if (isScroll && el.ScrollContentHeight > innerH + 0.5f)
            {
                float gutter = MathF.Max(0f, VerticalScrollbarGutter - pad.Right);
                if (gutter > 0f && wrapW > gutter + 1f) wrapW -= gutter;
            }
            ArrangeWrappedRow(el, visIdx[..visCount], innerX, innerY, wrapW, gap, defaultAlign, isScroll, textProps);
            return;
        }

        if (visCount > 64) rentedMainSizes = ArrayPool<float>.Shared.Rent(visCount);
        Span<float> mainSizes = rentedMainSizes is not null ? rentedMainSizes.AsSpan(0, visCount) : stackalloc float[visCount];
        float totalGap = visCount > 1 ? gap * (visCount - 1) : 0f;
        float usedMain = totalGap;
        float totalGrow = 0f;
        float totalShrinkWeight = 0f;

        for (int vi = 0; vi < visCount; vi++)
        {
            Element child = el.Children[visIdx[vi]];
            Edges cm = child.Style.Margin ?? Edges.Zero;
            float baseMain = isRow ? child.MeasuredSize.Width : child.MeasuredSize.Height;
            mainSizes[vi] = baseMain;
            usedMain += baseMain + (isRow ? cm.Horizontal : cm.Vertical);
            totalGrow += child.Style.FlexGrow ?? 0f;
            float shrink = (child.Style.NoEllipsis ?? false) ? 0f : (child.Style.FlexShrink ?? 1f);
            totalShrinkWeight += shrink * MathF.Max(baseMain, 1f);
        }

        if (isScroll)
        {
            if (isRow) el.ScrollContentWidth = usedMain;
            else el.ScrollContentHeight = usedMain;
            bool reservedGutter = false;
            float gutter = MathF.Max(0f, VerticalScrollbarGutter - pad.Right);
            if (!isRow && el.ScrollContentHeight > innerH + 0.5f && gutter > 0f && innerW > gutter + 1f)
            {
                // Reserve space on the right for the vertical scrollbar thumb so it never covers controls.
                innerW -= gutter;
                crossAvail = innerW;
                reservedGutter = true;
            }
            // Re-measure wrapped vertical scroll children at the final innerW (including scrollbar gutter)
            // BEFORE clamping ScrollY so bottom items are never cut off by an underestimated pre-wrap height.
            if (!isRow)
            {
                for (int wrapPass = 0; wrapPass < 2; wrapPass++)
                {
                    float recomputedMain = totalGap;
                    for (int vi = 0; vi < visCount; vi++)
                    {
                        Element child = el.Children[visIdx[vi]];
                        Style cs = child.Style;
                        Edges cm = cs.Margin ?? Edges.Zero;
                        Align align = cs.AlignSelf ?? defaultAlign;
                        bool hasExplicitCross = cs.Width.HasValue;
                        float childCross = (align == Align.Stretch && !hasExplicitCross)
                            ? ClampBounds(MathF.Max(0f, crossAvail - cm.Horizontal), cs.MinWidth, cs.MaxWidth)
                            : (cs.Width.HasValue ? child.MeasuredSize.Width : MathF.Min(child.MeasuredSize.Width, MathF.Max(0f, crossAvail - cm.Horizontal)));
                        if ((cs.FlexGrow ?? 0f) <= 0f && !cs.Height.HasValue
                            && (MathF.Abs(childCross - child.MeasuredSize.Width) > 0.5f || MathF.Abs(childCross - child.CachedAvailW) > 0.5f)
                            && (child.Kind == ElementKind.Text || child.Kind == ElementKind.Box))
                        {
                            (_, float newH) = Measure(child, childCross, Unbounded, textProps);
                            mainSizes[vi] = newH;
                        }
                        recomputedMain += mainSizes[vi] + cm.Vertical;
                    }
                    el.ScrollContentHeight = recomputedMain;
                    if (!reservedGutter && el.ScrollContentHeight > innerH + 0.5f && gutter > 0f && innerW > gutter + 1f)
                    {
                        // Wrapping pushed content past viewport height: reserve scrollbar gutter and re-wrap once.
                        innerW -= gutter;
                        crossAvail = innerW;
                        reservedGutter = true;
                        continue;
                    }
                    break;
                }
            }
            el.ScrollX = Math.Clamp(el.ScrollX, 0f, MathF.Max(0f, el.ScrollContentWidth - innerW));
            el.ScrollY = Math.Clamp(el.ScrollY, 0f, MathF.Max(0f, el.ScrollContentHeight - innerH));
        }

        float freeSpace = isScroll ? 0f : mainAvail - usedMain;
        if (freeSpace > 0f && totalGrow > 0f)
        {
            bool[]? rentedFrozen = visCount > 64 ? ArrayPool<bool>.Shared.Rent(visCount) : null;
            Span<bool> frozen = rentedFrozen is not null ? rentedFrozen.AsSpan(0, visCount) : stackalloc bool[visCount];
            if (rentedFrozen is not null) frozen.Clear();
            try
            {
            float remaining = freeSpace;
            for (int pass = 0; pass < visCount && remaining > 0.01f; pass++)
            {
                float activeGrow = 0f;
                for (int vi = 0; vi < visCount; vi++)
                {
                    if (frozen[vi]) continue;
                    float g = el.Children[visIdx[vi]].Style.FlexGrow ?? 0f;
                    if (g > 0f) activeGrow += g;
                    else frozen[vi] = true;
                }
                if (activeGrow <= 0f) break;

                bool anyClamped = false;
                float distributed = 0f;
                for (int vi = 0; vi < visCount; vi++)
                {
                    if (frozen[vi]) continue;
                    Element child = el.Children[visIdx[vi]];
                    float grow = child.Style.FlexGrow ?? 0f;
                    float share = remaining * (grow / activeGrow);
                    float unclamped = mainSizes[vi] + share;
                    float clamped = isRow
                        ? ClampBounds(unclamped, child.Style.MinWidth, child.Style.MaxWidth)
                        : ClampBounds(unclamped, child.Style.MinHeight, child.Style.MaxHeight);
                    distributed += clamped - mainSizes[vi];
                    mainSizes[vi] = clamped;
                    if (MathF.Abs(clamped - unclamped) > 0.01f)
                    {
                        frozen[vi] = true;
                        anyClamped = true;
                    }
                }
                remaining = MathF.Max(0f, remaining - distributed);
                if (!anyClamped) break;
            }
            usedMain = totalGap;
            for (int vi = 0; vi < visCount; vi++)
            {
                Edges cm = el.Children[visIdx[vi]].Style.Margin ?? Edges.Zero;
                usedMain += mainSizes[vi] + (isRow ? cm.Horizontal : cm.Vertical);
            }
            freeSpace = MathF.Max(0f, mainAvail - usedMain);
            }
            finally
            {
                if (rentedFrozen is not null) ArrayPool<bool>.Shared.Return(rentedFrozen);
            }
        }
        else if (freeSpace < 0f && totalShrinkWeight > 0f)
        {
            bool[]? rentedFrozen = visCount > 64 ? ArrayPool<bool>.Shared.Rent(visCount) : null;
            Span<bool> frozen = rentedFrozen is not null ? rentedFrozen.AsSpan(0, visCount) : stackalloc bool[visCount];
            if (rentedFrozen is not null) frozen.Clear();
            try
            {
            float deficit = -freeSpace;
            for (int pass = 0; pass < visCount && deficit > 0.01f; pass++)
            {
                float activeWeight = 0f;
                for (int vi = 0; vi < visCount; vi++)
                {
                    if (frozen[vi]) continue;
                    Element child = el.Children[visIdx[vi]];
                    float shrink = (child.Style.NoEllipsis ?? false) ? 0f : (child.Style.FlexShrink ?? 1f);
                    if (shrink > 0f && mainSizes[vi] > 0f) activeWeight += shrink * MathF.Max(mainSizes[vi], 1f);
                    else frozen[vi] = true;
                }
                if (activeWeight <= 0f) break;

                bool anyClamped = false;
                float reclaimed = 0f;
                for (int vi = 0; vi < visCount; vi++)
                {
                    if (frozen[vi]) continue;
                    Element child = el.Children[visIdx[vi]];
                    float shrink = (child.Style.NoEllipsis ?? false) ? 0f : (child.Style.FlexShrink ?? 1f);
                    float w = shrink * MathF.Max(mainSizes[vi], 1f);
                    float unclamped = mainSizes[vi] - deficit * (w / activeWeight);
                    float nonNeg = MathF.Max(0f, unclamped);
                    float clamped = isRow
                        ? ClampBounds(nonNeg, child.Style.MinWidth, child.Style.MaxWidth)
                        : ClampBounds(nonNeg, child.Style.MinHeight, child.Style.MaxHeight);
                    float delta = mainSizes[vi] - clamped;
                    if (delta > 0f) reclaimed += delta;
                    mainSizes[vi] = clamped;
                    if (MathF.Abs(clamped - unclamped) > 0.01f || clamped <= 0f)
                    {
                        frozen[vi] = true;
                        anyClamped = true;
                    }
                }
                deficit = MathF.Max(0f, deficit - reclaimed);
                if (!anyClamped || reclaimed <= 0.01f) break;
            }
            freeSpace = 0f;
            }
            finally
            {
                if (rentedFrozen is not null) ArrayPool<bool>.Shared.Return(rentedFrozen);
            }
        }

        float startOffset = 0f;
        float extraGap = 0f;
        if (freeSpace > 0f)
        {
            switch (justify)
            {
                case Justify.Center:
                    startOffset = freeSpace * 0.5f;
                    break;
                case Justify.End:
                    startOffset = freeSpace;
                    break;
                case Justify.SpaceBetween when visCount > 1:
                    extraGap = freeSpace / (visCount - 1);
                    break;
                case Justify.SpaceAround:
                    extraGap = freeSpace / visCount;
                    startOffset = extraGap * 0.5f;
                    break;
                case Justify.SpaceEvenly:
                    extraGap = freeSpace / (visCount + 1);
                    startOffset = extraGap;
                    break;
            }
        }

        float scrollOffX = isScroll ? el.ScrollX : 0f;
        float scrollOffY = isScroll ? el.ScrollY : 0f;

        float cursor = startOffset;
        for (int vi = 0; vi < visCount; vi++)
        {
            Element child = el.Children[visIdx[vi]];
            Style cs = child.Style;
            Edges cm = cs.Margin ?? Edges.Zero;
            Align align = cs.AlignSelf ?? defaultAlign;

            float childMain = mainSizes[vi];
            float childCross;
            if (isRow)
            {
                float crossMargin = cm.Vertical;
                bool hasExplicitCross = cs.Height.HasValue;
                if (align == Align.Stretch && !hasExplicitCross)
                {
                    childCross = ClampBounds(MathF.Max(0f, crossAvail - crossMargin), cs.MinHeight, cs.MaxHeight);
                }
                else
                {
                    if (MathF.Abs(childMain - child.MeasuredSize.Width) > 0.5f)
                    {
                        (_, childCross) = Measure(child, childMain, MathF.Max(0f, crossAvail - crossMargin), textProps);
                    }
                    else
                    {
                        childCross = child.MeasuredSize.Height;
                    }
                }
                float crossOffset = ComputeCrossOffset(align, crossAvail, childCross, cm.Top, cm.Bottom);
                var rect = new Rect(innerX + cursor + cm.Left - scrollOffX, innerY + crossOffset - scrollOffY, childMain, childCross);
                Arrange(child, rect, textProps);
                cursor += cm.Left + childMain + cm.Right + gap + extraGap;
            }
            else
            {
                float crossMargin = cm.Horizontal;
                bool hasExplicitCross = cs.Width.HasValue;
                if (align == Align.Stretch && !hasExplicitCross)
                {
                    childCross = ClampBounds(MathF.Max(0f, crossAvail - crossMargin), cs.MinWidth, cs.MaxWidth);
                }
                else
                {
                    childCross = MathF.Min(child.MeasuredSize.Width, MathF.Max(0f, crossAvail - crossMargin));
                    if (cs.Width.HasValue) childCross = child.MeasuredSize.Width;
                }
                if ((cs.FlexGrow ?? 0f) <= 0f && !cs.Height.HasValue
                    && (MathF.Abs(childCross - child.MeasuredSize.Width) > 0.5f || MathF.Abs(childCross - child.CachedAvailW) > 0.5f)
                    && (child.Kind == ElementKind.Text || child.Kind == ElementKind.Box))
                {
                    (_, childMain) = Measure(child, childCross, Unbounded, textProps);
                }
                float crossOffset = ComputeCrossOffset(align, crossAvail, childCross, cm.Left, cm.Right);
                var rect = new Rect(innerX + crossOffset - scrollOffX, innerY + cursor + cm.Top - scrollOffY, childCross, childMain);
                Arrange(child, rect, textProps);
                cursor += cm.Top + childMain + cm.Bottom + gap + extraGap;
            }
        }

        if (isScroll)
        {
            float finalMain = visCount > 0 ? MathF.Max(0f, cursor - gap - extraGap) : 0f;
            if (isRow)
            {
                el.ScrollContentWidth = finalMain;
                el.ScrollX = Math.Clamp(el.ScrollX, 0f, MathF.Max(0f, el.ScrollContentWidth - innerW));
            }
            else
            {
                el.ScrollContentHeight = finalMain;
                el.ScrollY = Math.Clamp(el.ScrollY, 0f, MathF.Max(0f, el.ScrollContentHeight - innerH));
            }
        }
        }
        finally
        {
            if (rentedMainSizes is not null) ArrayPool<float>.Shared.Return(rentedMainSizes);
            if (rentedVisIdx is not null) ArrayPool<int>.Shared.Return(rentedVisIdx);
        }
    }

    internal TextLayout EnsureTextLayout(Element el, InheritedText textProps, Style style, float availW)
    {
        TextStyle ts = textProps.ToTextStyle();
        TextAlign align = style.TextAlign ?? TextAlign.Start;
        int maxLines = style.MaxLines ?? 0;
        bool noEllipsis = style.NoEllipsis ?? false;
        bool ellipsis = !noEllipsis && (style.Ellipsis ?? false);
        bool noWrap = noEllipsis || (style.NoWrap ?? false);
        float wrapW = (noWrap && !ellipsis) || availW >= Unbounded * 0.5f ? 0f : MathF.Max(1f, availW);

        if (el.CachedTextLayout is not null
            && el.CachedTextString == el.TextContent
            && el.CachedTextStyle == ts
            && el.CachedTextAlign == align
            && el.CachedMaxLines == maxLines
            && el.CachedEllipsis == ellipsis
            && el.CachedNoWrap == noWrap
            && MathF.Abs(el.CachedMaxWidth - wrapW) < 0.25f)
        {
            return el.CachedTextLayout;
        }

        TextLayout tl = textSystem.Layout(el.TextContent, in ts, wrapW, align, maxLines, ellipsis, noWrap: noWrap);
        el.CachedTextLayout = tl;
        el.CachedTextString = el.TextContent;
        el.CachedTextStyle = ts;
        el.CachedTextAlign = align;
        el.CachedMaxLines = maxLines;
        el.CachedEllipsis = ellipsis;
        el.CachedNoWrap = noWrap;
        el.CachedMaxWidth = wrapW;
        return tl;
    }

    private static float ComputeCrossOffset(Align align, float crossAvail, float childCross, float marginStart, float marginEnd) =>
        align switch
        {
            Align.Center => marginStart + MathF.Max(0f, (crossAvail - marginStart - marginEnd - childCross) * 0.5f),
            Align.End => MathF.Max(marginStart, crossAvail - marginEnd - childCross),
            _ => marginStart,
        };

    private static float CellWidth(int columns, float width, float gap) =>
        columns == 0 ? width : MathF.Max(0, (width - (columns - 1) * gap) / columns);

    private (float Width, float Height) MeasureCells(Element el, float width, float height, float gap, InheritedText text)
    {
        float cellWidth = CellWidth(el.GridColumns, width, gap);
        float widest = 0, rowHeight = 0, total = 0;
        int count = 0;
        foreach (var child in el.Children)
        {
            if (!child.IsVisible || child.IsExiting) continue;
            if (child.Style.Position == PositionMode.Absolute)
            {
                Measure(child, width, height, text);
                continue;
            }
            if (!el.IsStack && count > 0 && count % el.GridColumns == 0)
            {
                total += rowHeight + gap;
                rowHeight = 0;
            }
            var m = child.Style.Margin ?? Edges.Zero;
            var size = Measure(child, MathF.Max(0, cellWidth - m.Horizontal), MathF.Max(0, height - m.Vertical), text);
            widest = MathF.Max(widest, size.Width + m.Horizontal);
            rowHeight = MathF.Max(rowHeight, size.Height + m.Vertical);
            count++;
        }
        if (el.IsStack || count == 0) return (widest, rowHeight);
        float gridWidth = width >= Unbounded ? widest * el.GridColumns + gap * (el.GridColumns - 1) : width;
        return (gridWidth, total + rowHeight);
    }

    private void ArrangeCells(Element el, ReadOnlySpan<int> indices, float x, float y, float width, float height,
        float gap, InheritedText text)
    {
        int columns = el.IsStack ? indices.Length : el.GridColumns;
        float cellWidth = CellWidth(el.GridColumns, width, gap);
        el.ScrollY = Math.Clamp(el.ScrollY, 0, MathF.Max(0, el.ScrollContentHeight - height));
        y -= el.ScrollY;
        for (int first = 0; first < indices.Length; )
        {
            int end = first + Math.Min(columns, indices.Length - first);
            float rowHeight = height;
            if (!el.IsStack)
            {
                rowHeight = 0;
                for (int i = first; i < end; i++)
                {
                    var child = el.Children[indices[i]];
                    rowHeight = MathF.Max(rowHeight, child.MeasuredSize.Height + (child.Style.Margin?.Vertical ?? 0));
                }
            }
            for (int i = first; i < end; i++)
            {
                var child = el.Children[indices[i]];
                var style = child.Style;
                var margin = style.Margin ?? Edges.Zero;
                float left = x + margin.Left + (el.IsStack ? 0 : (i - first) * (cellWidth + gap));
                float w = ClampBounds(style.Width ?? MathF.Max(0, cellWidth - margin.Horizontal), style.MinWidth, style.MaxWidth);
                float h = ClampBounds(style.Height ?? MathF.Max(0, rowHeight - margin.Vertical), style.MinHeight, style.MaxHeight);
                Arrange(child, new Rect(left, y + margin.Top, w, h), text);
            }
            first = end;
            y += rowHeight + gap;
        }
    }

    private void ArrangeAbsolute(Element child, float parentX, float parentY, float parentW, float parentH, InheritedText inherited)
    {
        Style cs = child.Style;
        float w = cs.Width ?? (cs.Left.HasValue && cs.Right.HasValue
            ? MathF.Max(0f, parentW - cs.Left.Value - cs.Right.Value)
            : child.MeasuredSize.Width);
        float h = cs.Height ?? (cs.Top.HasValue && cs.Bottom.HasValue
            ? MathF.Max(0f, parentH - cs.Top.Value - cs.Bottom.Value)
            : child.MeasuredSize.Height);
        w = ClampBounds(w, cs.MinWidth, cs.MaxWidth);
        h = ClampBounds(h, cs.MinHeight, cs.MaxHeight);

        float x = cs.Left.HasValue ? parentX + cs.Left.Value
            : cs.Right.HasValue ? parentX + parentW - cs.Right.Value - w
            : parentX;
        float y = cs.Top.HasValue ? parentY + cs.Top.Value
            : cs.Bottom.HasValue ? parentY + parentH - cs.Bottom.Value - h
            : parentY;

        Arrange(child, new Rect(x, y, w, h), inherited);
    }

    private void ArrangeWrappedRow(
        Element el,
        ReadOnlySpan<int> visIdx,
        float innerX, float innerY, float innerW,
        float gap, Align defaultAlign, bool isScroll,
        InheritedText textProps)
    {
        float scrollOffX = isScroll ? el.ScrollX : 0f;
        float scrollOffY = isScroll ? el.ScrollY : 0f;
        float lineY = 0f;
        int lineStart = 0;

        while (lineStart < visIdx.Length)
        {
            float lineW = 0f;
            float lineH = 0f;
            int lineEnd = lineStart;

            while (lineEnd < visIdx.Length)
            {
                Element ch = el.Children[visIdx[lineEnd]];
                Edges cm = ch.Style.Margin ?? Edges.Zero;
                float ow = ch.MeasuredSize.Width + cm.Horizontal;
                float oh = ch.MeasuredSize.Height + cm.Vertical;
                if (lineEnd > lineStart && lineW + gap + ow > innerW + 0.5f)
                {
                    break;
                }
                lineW = lineEnd > lineStart ? lineW + gap + ow : ow;
                if (oh > lineH) lineH = oh;
                lineEnd++;
            }

            float cursorX = 0f;
            for (int i = lineStart; i < lineEnd; i++)
            {
                Element ch = el.Children[visIdx[i]];
                Edges cm = ch.Style.Margin ?? Edges.Zero;
                Align align = ch.Style.AlignSelf ?? defaultAlign;
                float cw = ch.MeasuredSize.Width;
                float chH = align == Align.Stretch && !ch.Style.Height.HasValue
                    ? MathF.Max(0f, lineH - cm.Vertical)
                    : ch.MeasuredSize.Height;
                float cy = ComputeCrossOffset(align, lineH, chH, cm.Top, cm.Bottom);
                Arrange(ch, new Rect(innerX + cursorX + cm.Left - scrollOffX, innerY + lineY + cy - scrollOffY, cw, chH), textProps);
                cursorX += cw + cm.Horizontal + gap;
            }

            lineY += lineH + gap;
            lineStart = lineEnd;
        }

        if (isScroll)
        {
            el.ScrollContentHeight = MathF.Max(0f, lineY - gap);
        }
    }

    /// <summary>
    /// Computes the minimum intrinsic content size (in DIPs) required to display all non-ellipsizable,
    /// fixed, and non-shrinking flow controls without truncation or overlap. Sets
    /// <paramref name="hasNoEllipsis"/> when any visible node in the tree opts into <see cref="Style.NoEllipsis"/>.
    /// </summary>
    public (float Width, float Height) ComputeMinContentSize(Element root, InheritedText rootText, out bool hasNoEllipsis)
    {
        hasNoEllipsis = false;
        return ComputeNodeMinSize(root, rootText, forceFullContent: false, ref hasNoEllipsis);
    }

    private (float Width, float Height) ComputeNodeMinSize(
        Element el,
        InheritedText inherited,
        bool forceFullContent,
        ref bool hasNoEllipsis)
    {
        if (!el.IsVisible || el.IsExiting) return (0f, 0f);

        Style s = el.Style;
        InheritedText textProps = inherited.Resolve(s);
        if (el.HasMinSizeCache
            && el.CachedMinSizeForceFull == forceFullContent
            && el.CachedMinSizeText == textProps)
        {
            MinSizeCacheHits++;
            if (el.CachedMinSizeHasNoEllipsis) hasNoEllipsis = true;
            return el.CachedMinSize;
        }

        bool localHasNoEllipsis = false;
        bool selfNoEllipsis = s.NoEllipsis ?? false;
        if (selfNoEllipsis) localHasNoEllipsis = true;
        bool lockContent = forceFullContent || selfNoEllipsis;

        Edges pad = s.Padding ?? Edges.Zero;
        float border = (s.BorderWidth ?? 0f) * 2f;
        float chromeW = pad.Horizontal + border;
        float chromeH = pad.Vertical + border;

        float contentW = 0f;
        float contentH = 0f;

        if (el.Kind == ElementKind.Text)
        {
            if (lockContent || (s.FlexShrink ?? 1f) == 0f)
            {
                // Measure intrinsic single-line/natural text size without ellipsis truncation (cached per text/style).
                TextStyle ts = textProps.ToTextStyle();
                if (el.CachedIntrinsicTextString == el.TextContent && el.CachedIntrinsicTextStyle == ts)
                {
                    (contentW, contentH) = el.CachedIntrinsicTextSize;
                }
                else
                {
                    TextLayout tl = textSystem.Layout(el.TextContent, in ts, 0f, s.TextAlign ?? TextAlign.Start, maxLines: 0, ellipsis: false);
                    contentW = SafeNonNeg(tl.Width);
                    contentH = SafeNonNeg(tl.Height);
                    el.CachedIntrinsicTextString = el.TextContent;
                    el.CachedIntrinsicTextStyle = ts;
                    el.CachedIntrinsicTextSize = (contentW, contentH);
                }
            }
        }
        else if (el.Kind == ElementKind.Box && el.Children.Count > 0)
        {
            bool isRow = (s.Direction ?? Direction.Column) == Direction.Row;
            bool isWrap = isRow && (s.FlexWrap ?? false);
            bool isScroll = (s.Overflow ?? Overflow.Visible) == Overflow.Scroll;
            float gap = s.Gap ?? 0f;

            if (el.IsStack)
            {
                for (int i = 0; i < el.Children.Count; i++)
                {
                    Element child = el.Children[i];
                    if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                    Edges cm = child.Style.Margin ?? Edges.Zero;
                    (float cw, float ch) = ComputeNodeMinSize(child, textProps, lockContent, ref localHasNoEllipsis);
                    contentW = MathF.Max(contentW, cw + cm.Horizontal);
                    contentH = MathF.Max(contentH, ch + cm.Vertical);
                }
            }
            else if (el.GridColumns > 0)
            {
                float maxCellW = 0f;
                float rowH = 0f;
                int col = 0;
                int rows = 0;
                for (int i = 0; i < el.Children.Count; i++)
                {
                    Element child = el.Children[i];
                    if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                    Edges cm = child.Style.Margin ?? Edges.Zero;
                    (float cw, float ch) = ComputeNodeMinSize(child, textProps, lockContent, ref localHasNoEllipsis);
                    maxCellW = MathF.Max(maxCellW, cw + cm.Horizontal);
                    rowH = MathF.Max(rowH, ch + cm.Vertical);
                    col++;
                    if (col == el.GridColumns)
                    {
                        contentH += rowH;
                        rows++;
                        col = 0;
                        rowH = 0f;
                    }
                }
                if (col > 0) { contentH += rowH; rows++; }
                if (rows > 1) contentH += gap * (rows - 1);
                contentW = rows > 0 ? maxCellW * el.GridColumns + gap * Math.Max(0, el.GridColumns - 1) : 0f;
            }
            else
            {
                int visCount = 0;
                float mainSum = 0f;
                float crossMax = 0f;
                for (int i = 0; i < el.Children.Count; i++)
                {
                    Element child = el.Children[i];
                    if (!child.IsVisible || child.IsExiting || child.Style.Position == PositionMode.Absolute) continue;
                    Edges cm = child.Style.Margin ?? Edges.Zero;
                    (float cw, float ch) = ComputeNodeMinSize(child, textProps, lockContent, ref localHasNoEllipsis);
                    float ow = cw + cm.Horizontal;
                    float oh = ch + cm.Vertical;
                    visCount++;
                    if (isWrap)
                    {
                        contentW = MathF.Max(contentW, ow);
                        contentH = MathF.Max(contentH, oh);
                    }
                    else if (isRow)
                    {
                        mainSum += ow;
                        crossMax = MathF.Max(crossMax, oh);
                    }
                    else
                    {
                        mainSum += oh;
                        crossMax = MathF.Max(crossMax, ow);
                    }
                }
                if (!isWrap)
                {
                    float totalGap = visCount > 1 ? gap * (visCount - 1) : 0f;
                    mainSum += totalGap;
                    contentW = isRow ? mainSum : crossMax;
                    contentH = isRow ? crossMax : mainSum;
                }
            }

            // Scrollable containers can shrink along their scroll axis unless explicitly marked NoEllipsis.
            if (isScroll && !lockContent)
            {
                if (isRow) contentW = 0f;
                else contentH = 0f;
            }
        }

        float minW = SafeNonNeg(contentW + chromeW);
        float minH = SafeNonNeg(contentH + chromeH);

        if (el.MinContentWidthOverride is { } ovW && float.IsFinite(ovW)) minW = MathF.Max(minW, MathF.Max(0f, ovW));
        else if (s.Width is { } fixW && float.IsFinite(fixW)) minW = MathF.Max(minW, MathF.Max(0f, fixW));

        if (el.MinContentHeightOverride is { } ovH && float.IsFinite(ovH)) minH = MathF.Max(minH, MathF.Max(0f, ovH));
        else if (s.Height is { } fixH && float.IsFinite(fixH)) minH = MathF.Max(minH, MathF.Max(0f, fixH));

        if (s.MinWidth is { } mw && float.IsFinite(mw)) minW = MathF.Max(minW, MathF.Max(0f, mw));
        if (s.MinHeight is { } mh && float.IsFinite(mh)) minH = MathF.Max(minH, MathF.Max(0f, mh));
        if (!lockContent && s.MaxWidth is { } maxW && float.IsFinite(maxW)) minW = MathF.Min(minW, MathF.Max(0f, maxW));
        if (!lockContent && s.MaxHeight is { } maxH && float.IsFinite(maxH)) minH = MathF.Min(minH, MathF.Max(0f, maxH));

        el.HasMinSizeCache = true;
        el.CachedMinSizeForceFull = forceFullContent;
        el.CachedMinSizeText = textProps;
        el.CachedMinSize = (minW, minH);
        el.CachedMinSizeHasNoEllipsis = localHasNoEllipsis;
        if (localHasNoEllipsis) hasNoEllipsis = true;
        return (minW, minH);
    }

    private static float SafeNonNeg(float v) => float.IsFinite(v) && v > 0f ? v : 0f;

    private static float ClampUpper(float value, float? max) =>
        max.HasValue ? MathF.Min(value, max.Value) : value;

    private static float ClampBounds(float value, float? min, float? max)
    {
        if (min.HasValue && value < min.Value) value = min.Value;
        if (max.HasValue && value > max.Value) value = max.Value;
        return value;
    }

    private static bool SameFloat(float a, float b) => MathF.Abs(a - b) <= 0.001f;

    private static bool SameRect(in Rect a, in Rect b) =>
        SameFloat(a.X, b.X) && SameFloat(a.Y, b.Y) && SameFloat(a.W, b.W) && SameFloat(a.H, b.H);
}
