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

    private readonly record struct VisibleWindow<T>(IReadOnlyList<T>? Source, ulong Version, int First, int End);

    public static Element Create<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<T, int, Element> render, float rowHeight, ScrollController? scroll = null,
        float minCellWidth = 0, int overscan = 2, Func<float>? contentWidth = null) where TKey : notnull =>
        Build(items, (value, _) => key(value), render, rowHeight, scroll, minCellWidth, overscan, contentWidth);

    /// <summary>Index-independent variant: unchanged items that merely shift position reuse their retained
    /// <see cref="Element"/> subtree and update only their absolute coordinates (no row teardown/rebuild).</summary>
    internal static Element BuildLiveIndex<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<T, Func<int>, Element> render, float rowHeight, ScrollController? scroll,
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
        var windowFirst = State(0).OwnedWrite();
        var window = State(new VisibleWindow<T>(null, 0, 0, 0)).OwnedWrite();
        var visibleItems = new List<T>();

        IReadOnlyList<T> Visible()
        {
            var win = window.Get();
            visibleItems.Clear();
            if (win.Source is null || win.End <= win.First) return visibleItems;
            int count = win.End - win.First;
            if (visibleItems.Capacity < count) visibleItems.Capacity = count;
            for (int i = win.First; i < win.End; i++)
            {
                visibleItems.Add(win.Source[i]);
            }
            return visibleItems;
        }

        var content = ForEach<T, TKey>(Visible, key, (item, localIndex) =>
            render(item, () => windowFirst.Peek() + localIndex.Peek()).Height(rowHeight).BindStyle(el =>
            {
                var (columns, width) = geometry.Get();
                int idx = windowFirst.Get() + localIndex.Get();
                el.Width(width).Absolute(idx % columns * width, idx / columns * rowHeight);
            })).Absolute(0, 0);

        viewport.RunInScope(_ =>
        {
            ulong dataVersion = 0;
            var dataSnap = Reactive.Reactive.NewMemoFunc(
                () => (List: items(), Version: ++dataVersion),
                static (a, b) => a.Version == b.Version);

            Reactive.Reactive.NewEffect(() =>
            {
                var (list, version) = dataSnap.Get();
                var (width, height) = size.Get();
                float sx = controller.X;
                float sy = controller.Y;
                if (width <= 0 || height <= 0)
                {
                    Reactive.Reactive.Batch(() =>
                    {
                        windowFirst.Set(0);
                        window.Set(new VisibleWindow<T>(null, version, 0, 0));
                    });
                    return;
                }
                int Columns(float w) => minCellWidth > 0 ? Math.Max(1, (int)(w / minCellWidth)) : 1;
                float Height(int count) => MathF.Ceiling(list.Count / (float)count) * rowHeight;
                if (Height(Columns(width)) > height) width = Math.Max(1, width - 14);
                int columns = Columns(width);
                float fullWidth = Math.Max(width, contentWidth?.Invoke() ?? 0);
                float totalHeight = Height(columns);
                controller.Columns = columns;
                controller.CellWidth = fullWidth / columns;
                controller.Resize(width, height, fullWidth, totalHeight);
                sx = controller.X;
                sy = controller.Y;
                if (viewport.ScrollY != sy || viewport.ScrollX != sx)
                {
                    viewport.ScrollY = sy;
                    viewport.ScrollX = sx;
                    viewport.MarkPaintDirty();
                }
                content.Size(fullWidth, MathF.Max(height, totalHeight)).Absolute(-sx, -sy);
                int first = Math.Max(0, (int)(sy / rowHeight) - overscan) * columns;
                int end = Math.Min(list.Count, ((int)MathF.Ceiling((sy + height) / rowHeight) + overscan) * columns);
                Reactive.Reactive.Batch(() =>
                {
                    geometry.Set((columns, controller.CellWidth));
                    windowFirst.Set(first);
                    window.Set(new VisibleWindow<T>(list, version, first, end));
                });
            });
        });

        viewport.Add(content);
        viewport.ScrollbarMetricsProvider = () => (controller.ContentHeight, controller.ViewHeight, controller.Y);
        viewport.ScrollToYHandler = y => controller.ScrollTo(controller.X, y);
        viewport.ScrollWheelHandler = controller.ScrollBy;
        return viewport;
    }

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
        var window = State(new VisibleWindow<T>(null, 0, 0, 0)).OwnedWrite();
        var visibleCells = new List<Cell<T>>();

        IReadOnlyList<Cell<T>> Visible()
        {
            var win = window.Get();
            visibleCells.Clear();
            if (win.Source is null || win.End <= win.First) return visibleCells;
            int count = win.End - win.First;
            if (visibleCells.Capacity < count) visibleCells.Capacity = count;
            for (int i = win.First; i < win.End; i++)
            {
                visibleCells.Add(new Cell<T>(win.Source[i], i));
            }
            return visibleCells;
        }

        // Scroll offset is applied once on the content container so sub-row scrolling never fires
        // per-row BindStyle effects or re-runs ForEach reconciliation until [first, end) changes.
        var content = ForEach<Cell<T>, TKey>(Visible, c => key(c.Item, c.Index), c =>
            render(c.Item, c.Index).Height(rowHeight).BindStyle(el =>
            {
                var (columns, width) = geometry.Get();
                el.Width(width).Absolute(c.Index % columns * width, c.Index / columns * rowHeight);
            })).Absolute(0, 0);

        viewport.RunInScope(_ =>
        {
            // Track source changes independently so pure scroll updates never re-invoke items()
            // while in-place/reused list mutations still bump Version and refresh visible rows.
            ulong dataVersion = 0;
            var dataSnap = Reactive.Reactive.NewMemoFunc(
                () => (List: items(), Version: ++dataVersion),
                static (a, b) => a.Version == b.Version);

            Reactive.Reactive.NewEffect(() =>
            {
                var (list, version) = dataSnap.Get();
                var (width, height) = size.Get();
                float sx = controller.X;
                float sy = controller.Y;
                if (width <= 0 || height <= 0)
                {
                    window.Set(new VisibleWindow<T>(null, version, 0, 0));
                    return;
                }
                int Columns(float w) => minCellWidth > 0 ? Math.Max(1, (int)(w / minCellWidth)) : 1;
                float Height(int count) => MathF.Ceiling(list.Count / (float)count) * rowHeight;
                if (Height(Columns(width)) > height) width = Math.Max(1, width - 14);
                int columns = Columns(width);
                float fullWidth = Math.Max(width, contentWidth?.Invoke() ?? 0);
                float totalHeight = Height(columns);
                controller.Columns = columns;
                controller.CellWidth = fullWidth / columns;
                controller.Resize(width, height, fullWidth, totalHeight);
                sx = controller.X;
                sy = controller.Y;
                if (viewport.ScrollY != sy || viewport.ScrollX != sx)
                {
                    viewport.ScrollY = sy;
                    viewport.ScrollX = sx;
                    viewport.MarkPaintDirty();
                }
                geometry.Set((columns, controller.CellWidth));
                content.Size(fullWidth, MathF.Max(height, totalHeight)).Absolute(-sx, -sy);
                int first = Math.Max(0, (int)(sy / rowHeight) - overscan) * columns;
                int end = Math.Min(list.Count, ((int)MathF.Ceiling((sy + height) / rowHeight) + overscan) * columns);
                window.Set(new VisibleWindow<T>(list, version, first, end));
            });
        });

        viewport.Add(content);
        viewport.ScrollbarMetricsProvider = () => (controller.ContentHeight, controller.ViewHeight, controller.Y);
        viewport.ScrollToYHandler = y => controller.ScrollTo(controller.X, y);
        viewport.ScrollWheelHandler = controller.ScrollBy;
        return viewport;
    }
}
