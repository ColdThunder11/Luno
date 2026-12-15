// Draggable two-pane SplitView control (horizontal or vertical) with min-size clamping and double-click reset.

using System;
using Luno.Platform;
using Luno.Reactive;

namespace Luno.Ui;

public static partial class Views
{
    /// <summary>
    /// Creates a two-pane split container with a draggable divider.
    /// Double-clicking the divider resets the ratio back to <paramref name="initialRatio"/>.
    /// </summary>
    public static Element SplitView(
        Element first,
        Element second,
        Direction direction = Direction.Row,
        float initialRatio = 0.5f,
        float minFirst = 80f,
        float minSecond = 80f,
        float splitterSize = 6f,
        Signal<float>? ratio = null)
    {
        bool horizontal = direction == Direction.Row;
        float defaultRatio = Math.Clamp(initialRatio, 0.05f, 0.95f);
        Signal<float> splitRatio = ratio ?? State(defaultRatio);
        Signal<float> containerSpan = State(0f);

        float ClampFirstSize(float total, float r)
        {
            float usable = MathF.Max(0f, total - splitterSize);
            if (usable <= 0f) return 0f;
            float lo = MathF.Min(minFirst, usable * 0.5f);
            float hi = MathF.Max(lo, usable - minSecond);
            return Math.Clamp(usable * Math.Clamp(r, 0f, 1f), lo, hi);
        }

        Element paneA = Box(first).Overflow(Overflow.Hidden).NoShrink();
        Element paneB = Box(second).Overflow(Overflow.Hidden).Grow().MinWidth(0f).MinHeight(0f);

        paneA.BindStyle(el =>
        {
            float total = containerSpan.Get();
            float r = splitRatio.Get();
            if (total <= 0f) return;
            float size = ClampFirstSize(total, r);
            if (horizontal) el.Width(size);
            else el.Height(size);
        });

        float dragStart = 0f;
        float dragInitialSize = 0f;
        Element handle = Box()
            .NoShrink()
            .AlignSelf(Align.Stretch)
            .Cursor(horizontal ? Cursor.ResizeColumn : Cursor.ResizeRow)
            .ThemeStyle((el, t) =>
            {
                el.Background(t.BorderSubtle)
                  .Hover(h => h.Background = t.Accent.WithAlpha(0.55f))
                  .Pressed(p => p.Background = t.Accent);
            });
        if (horizontal) handle.Width(splitterSize);
        else handle.Height(splitterSize);

        handle.OnPointerDown(e =>
        {
            if (e.Clicks >= 2)
            {
                splitRatio.Set(defaultRatio);
                return;
            }
            dragStart = horizontal ? e.X : e.Y;
            dragInitialSize = ClampFirstSize(containerSpan.Peek(), splitRatio.Peek());
        });

        handle.OnPointerMove(e =>
        {
            if (!handle.IsPressed) return;
            float total = containerSpan.Peek();
            float usable = MathF.Max(1f, total - splitterSize);
            float delta = (horizontal ? e.X : e.Y) - dragStart;
            float lo = MathF.Min(minFirst, usable * 0.5f);
            float hi = MathF.Max(lo, usable - minSecond);
            float nextSize = Math.Clamp(dragInitialSize + delta, lo, hi);
            splitRatio.Set(nextSize / usable);
        });

        Element container = (horizontal ? Row(paneA, handle, paneB) : Column(paneA, handle, paneB))
            .Overflow(Overflow.Hidden);
        container.Arranging = (w, h) =>
        {
            float span = horizontal ? w : h;
            if (MathF.Abs(span - containerSpan.Peek()) > 0.5f)
            {
                containerSpan.Set(span);
            }
        };
        return container;
    }
}
