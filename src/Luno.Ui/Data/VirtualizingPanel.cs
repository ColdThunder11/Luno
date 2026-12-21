using Luno.Core;
using Luno.Reactive;
using static Luno.Ui.Views;

namespace Luno.Ui;

/// <summary>One controller per viewport. Offsets and extents are in DIPs.</summary>
public sealed class ScrollController
{
    private readonly Signal<(float X, float Y)> _offset = State((0f, 0f)).OwnedWrite();
    public float X => _offset.Get().X;
    public float Y => _offset.Get().Y;
    private readonly Signal<(float View, float Content)> _widths = State((0f, 0f)).OwnedWrite();
    public float ViewWidth => _widths.Get().View;
    public float ViewHeight { get; private set; }
    public float ContentWidth => _widths.Get().Content;
    public float ContentHeight { get; private set; }
    public int Columns { get; internal set; } = 1;
    internal float RowHeight = 1;
    internal float CellWidth;

    internal void Resize(float width, float height, float contentWidth, float contentHeight)
    {
        _widths.Set((width, contentWidth));
        ViewHeight = height;
        ContentHeight = contentHeight;
        ScrollBy(0, 0);
    }

    public bool ScrollTo(float x, float y)
    {
        var next = (Math.Clamp(x, 0, Math.Max(0, ContentWidth - ViewWidth)),
                    Math.Clamp(y, 0, Math.Max(0, ContentHeight - ViewHeight)));
        if (next == _offset.Peek()) return false;
        _offset.Set(next);
        return true;
    }

    public bool ScrollBy(float dx, float dy) => ScrollTo(_offset.Peek().X + dx, _offset.Peek().Y + dy);

    public void ScrollIntoView(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        float top = index / Columns * RowHeight;
        float y = _offset.Peek().Y;
        ScrollTo(_offset.Peek().X, Math.Min(top, Math.Max(y, top + RowHeight - ViewHeight)));
    }
}

/// <summary>Fixed-height rows, optionally wrapping into responsive columns. Only visible cells
/// and overscan are mounted. Keys must be unique within a snapshot.</summary>
public static class VirtualizingPanel
{
    private readonly record struct Cell<T>(T Item, int Index);

    public static Element Create<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<T, int, Element> render, float rowHeight, ScrollController? scroll = null,
        float minCellWidth = 0, int overscan = 2, Func<float>? contentWidth = null) where TKey : notnull =>
        Build(items, (value, _) => key(value), render, rowHeight, scroll, minCellWidth, overscan, contentWidth);

    internal static Element Build<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, int, TKey> key,
        Func<T, int, Element> render, float rowHeight, ScrollController? scroll,
        float minCellWidth, int overscan, Func<float>? contentWidth) where TKey : notnull
    {
        if (!float.IsFinite(minCellWidth) || minCellWidth < 0) throw new ArgumentOutOfRangeException(nameof(minCellWidth));
        if (!float.IsFinite(rowHeight) || rowHeight <= 0) throw new ArgumentOutOfRangeException(nameof(rowHeight));
        ArgumentOutOfRangeException.ThrowIfNegative(overscan);
        var controller = scroll ?? new ScrollController();
        controller.RowHeight = rowHeight;
        var size = State((Width: 0f, Height: 0f));
        var viewport = Box().Overflow(Overflow.Hidden);
        viewport.Arranging = (w, h) =>
        {
            size.Set((w, h));
            viewport.ScrollContentWidth = controller.ContentWidth;
            viewport.ScrollContentHeight = controller.ContentHeight;
        };
        var geometry = State((Columns: 1, Width: 0f)).OwnedWrite();

        IReadOnlyList<Cell<T>> Visible()
        {
            var list = items();
            var (width, height) = size.Get();
            if (width <= 0 || height <= 0) return [];
            int Columns(float w) => minCellWidth > 0 ? Math.Max(1, (int)(w / minCellWidth)) : 1;
            float Height(int count) => MathF.Ceiling(list.Count / (float)count) * rowHeight;
            if (Height(Columns(width)) > height) width = Math.Max(1, width - 14);
            int columns = Columns(width);
            float fullWidth = Math.Max(width, contentWidth?.Invoke() ?? 0);
            controller.Columns = columns;
            controller.CellWidth = fullWidth / columns;
            controller.Resize(width, height, fullWidth, Height(columns));
            if (viewport.ScrollY != controller.Y || viewport.ScrollX != controller.X)
            {
                viewport.ScrollY = controller.Y;
                viewport.ScrollX = controller.X;
                viewport.MarkPaintDirty();
            }
            geometry.Set((columns, controller.CellWidth));
            int first = Math.Max(0, (int)(controller.Y / rowHeight) - overscan) * columns;
            int end = Math.Min(list.Count, ((int)MathF.Ceiling((controller.Y + height) / rowHeight) + overscan) * columns);
            var cells = new Cell<T>[Math.Max(0, end - first)];
            for (int i = first; i < end; i++) cells[i - first] = new(list[i], i);
            return cells;
        }

        var content = ForEach<Cell<T>, TKey>(Visible, c => key(c.Item, c.Index), c =>
            render(c.Item, c.Index).Height(rowHeight).BindStyle(el =>
            {
                var (columns, width) = geometry.Get();
                el.Width(width).Absolute(c.Index % columns * width - controller.X,
                    c.Index / columns * rowHeight - controller.Y);
            })).Absolute(0, 0, 0, 0);
        viewport.Add(content);
        viewport.ScrollbarMetricsProvider = () => (controller.ContentHeight, controller.ViewHeight, controller.Y);
        viewport.ScrollToYHandler = y => controller.ScrollTo(controller.X, y);
        viewport.ScrollWheelHandler = controller.ScrollBy;
        return viewport;
    }
}
