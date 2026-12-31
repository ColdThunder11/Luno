using Luno.Platform;
using Luno.Reactive;

namespace Luno.Ui;

public sealed class DataColumn<T>(string title, float width, Func<T, Element> cell,
    Comparison<T>? compare = null, float minWidth = 48, bool defaultDescending = false)
{
    public string Title { get; } = title;
    public Signal<float> Width { get; } = Views.State(Math.Max(width, minWidth));
    public Signal<bool> Visible { get; } = Views.State(true);
    public float MinWidth { get; } = minWidth;
    public bool DefaultDescending { get; } = defaultDescending;
    public Func<T, Element> Cell { get; } = cell;
    public Comparison<T>? Compare { get; } = compare;
}

public sealed class DataGridState<T>
{
    public Signal<IReadOnlyList<DataColumn<T>>> Columns { get; }
    public Signal<IReadOnlyList<(DataColumn<T> Column, bool Descending)>> Order { get; } =
        Views.State<IReadOnlyList<(DataColumn<T>, bool)>>([]);
    public ScrollController Scroll { get; } = new();

    public DataGridState(params DataColumn<T>[] columns) =>
        Columns = Views.State<IReadOnlyList<DataColumn<T>>>(columns);

    public void SortBy(DataColumn<T> column, bool extend = false)
    {
        if (column.Compare == null) return;
        var order = Order.Peek().ToList();
        int index = order.FindIndex(x => x.Column == column);
        bool descending = index >= 0 ? !order[index].Descending : column.DefaultDescending;
        if (!extend) order.Clear();
        else if (index >= 0) order.RemoveAt(index);
        order.Insert(extend && index >= 0 ? index : order.Count, (column, descending));
        Order.Set(order);
    }

    public void Move(DataColumn<T> column, int index)
    {
        var next = Columns.Peek().ToList();
        if (!next.Remove(column)) return;
        next.Insert(Math.Clamp(index, 0, next.Count), column);
        Columns.Set(next);
    }
}

public static partial class Views
{
    private sealed class MultiColumnIndexComparer<T> : IComparer<int>
    {
        private IReadOnlyList<T>? _source;
        private IReadOnlyList<(DataColumn<T> Column, bool Descending)>? _order;

        public void Reset(IReadOnlyList<T> source, IReadOnlyList<(DataColumn<T> Column, bool Descending)> order)
        {
            _source = source;
            _order = order;
        }

        public void Clear()
        {
            _source = null;
            _order = null;
        }

        public int Compare(int x, int y)
        {
            T a = _source![x];
            T b = _source[y];
            IReadOnlyList<(DataColumn<T> Column, bool Descending)> order = _order!;
            for (int i = 0; i < order.Count; i++)
            {
                var (column, descending) = order[i];
                if (column.Compare == null) continue;
                int result = descending ? column.Compare(b, a) : column.Compare(a, b);
                if (result != 0) return result;
            }
            return x.CompareTo(y);
        }
    }

    public static Element DataGrid<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        SelectionModel<TKey> selection, DataGridState<T> state, Action<T>? activate = null,
        float rowHeight = 32, Action<T, float, float>? secondaryClick = null,
        bool externalSort = false) where TKey : notnull
    {
        int[] sortIdxA = [];
        int[] sortIdxB = [];
        bool useSortB = false;
        var sortComparer = new MultiColumnIndexComparer<T>();

        var rows = Computed<IReadOnlyList<T>>(() =>
        {
            var list = items();
            if (externalSort) return list;
            var order = state.Order.Get();
            if (order.Count == 0 || list.Count <= 1) return list;

            int count = list.Count;
            ref int[] buf = ref (useSortB ? ref sortIdxB : ref sortIdxA);
            useSortB = !useSortB;
            if (buf.Length < count) buf = new int[Math.Max(count, buf.Length * 2)];
            for (int i = 0; i < count; i++) buf[i] = i;

            sortComparer.Reset(list, order);
            try
            {
                Array.Sort(buf, 0, count, sortComparer);
            }
            finally
            {
                sortComparer.Clear();
            }
            return new IndexedListView<T>(list, buf, count);
        });

        DataColumn<T>[] lastVisCols = [];
        var columns = Computed<DataColumn<T>[]>(() =>
        {
            var all = state.Columns.Get();
            int visCount = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Visible.Get()) visCount++;
            }
            if (visCount == lastVisCols.Length)
            {
                bool same = true;
                int k = 0;
                for (int i = 0; i < all.Count; i++)
                {
                    if (!all[i].Visible.Peek()) continue;
                    if (!ReferenceEquals(lastVisCols[k++], all[i])) { same = false; break; }
                }
                if (same) return lastVisCols;
            }
            var snap = visCount == 0 ? [] : new DataColumn<T>[visCount];
            int j = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Visible.Peek()) snap[j++] = all[i];
            }
            lastVisCols = snap;
            return snap;
        });

        float Total()
        {
            var cols = columns.Get();
            float sum = 0f;
            for (int i = 0; i < cols.Length; i++) sum += cols[i].Width.Get();
            return sum;
        }
        Element HeaderStrip(Func<DataColumn<T>, Element> build) =>
            ForEach(columns.Get, c => c, col => build(col).Width(col.Width).NoShrink().Overflow(Overflow.Hidden),
                direction: Direction.Row);

        // Lightweight body row strip: avoids per-row nested ForEach (no per-row Dictionaries, Lists,
        // ListRows, or N per-column BindValue effects). One single effect tracks column list changes
        // (via O(1) shared array reference equality) and column width resizes.
        Element RowStrip(T item)
        {
            var strip = Box().Direction(Direction.Row);
            strip.RunInScope(scope =>
            {
                DataColumn<T>[]? builtCols = null;
                Owner? cellsOwner = null;
                Reactive.Reactive.NewEffect(() =>
                {
                    DataColumn<T>[] cols = columns.Get();
                    if (!ReferenceEquals(builtCols, cols))
                    {
                        cellsOwner?.Dispose();
                        cellsOwner = null;
                        if (strip.Children.Count > 0) strip.ClearChildren();
                        var tree = strip.Tree!;
                        cellsOwner = tree.CreateChildOwner(scope);
                        UiBuildScope.Run(tree, strip.Context, () => cellsOwner.Run(() =>
                        {
                            for (int i = 0; i < cols.Length; i++)
                            {
                                DataColumn<T> col = cols[i];
                                strip.Add(Box(col.Cell(item)).Justify(Justify.Center).Padding(0, 8)
                                    .Width(col.Width.Peek()).NoShrink().Overflow(Overflow.Hidden));
                            }
                        }));
                        builtCols = cols;
                    }
                    for (int i = 0; i < cols.Length; i++)
                    {
                        strip.Children[i].Width(cols[i].Width.Get());
                    }
                });
            });
            return strip;
        }

        Element Header(DataColumn<T> column)
        {
            float start = 0, initial = 0;
            var grip = Box().Width(6).AlignSelf(Align.Stretch).Cursor(Cursor.ResizeColumn)
                .BackgroundToken(ThemeColor.BorderSubtle)
                .OnPointerDown(e => { start = e.X; initial = column.Width.Peek(); })
                .OnPointerMove(e => column.Width.Set(Math.Max(column.MinWidth, initial + e.X - start)));
            var label = Label(() =>
            {
                var order = state.Order.Get();
                for (int i = 0; i < order.Count; i++)
                    if (order[i].Column == column)
                        return column.Title + (order[i].Descending ? " ↓" : " ↑") + (order.Count > 1 ? (i + 1).ToString() : "");
                return column.Title;
            }).MaxLines(1).Grow().Padding(0, 8);
            var head = Row(label, grip).Height(32);
            bool extend = false;
            return head.OnPointerDown(e => extend = e.Mods.HasFlag(Modifiers.Shift))
                .OnClick(() => state.SortBy(column, extend))
                .Draggable(() => new(column))
                .DropTarget(e => state.Move((DataColumn<T>)e.Data.Value!, state.Columns.Peek().ToList().IndexOf(column)),
                    e => e.Data.Value is DataColumn<T> other && state.Columns.Peek().Contains(other)
                        ? DropOperation.Move : DropOperation.None);
        }

        var header = Box(HeaderStrip(Header).BindStyle(el => el.Width(Total()).Height(32).Absolute(-state.Scroll.X, 0)))
            .Height(32).NoShrink().Overflow(Overflow.Hidden).BackgroundToken(ThemeColor.Surface);
        header.ScrollWheelHandler = (dx, _) => state.Scroll.ScrollBy(dx, 0);
        var body = ItemsView(rows.Get, key, selection, RowStrip,
            rowHeight, 0, activate, state.Scroll, Total, secondaryClick: secondaryClick);
        return Column(header, body.Grow(), HorizontalTrack(state.Scroll));
    }

    private static Element HorizontalTrack(ScrollController scroll)
    {
        float range = 0, travel = 0, start = 0, offset = 0;
        var thumb = Box().Radius(4).Height(8)
            .ThemeStyle((el, t) => el.Background(t.TextMuted.WithAlpha(0.5f)));
        var track = Box(thumb).Height(11).NoShrink().Overflow(Overflow.Hidden);
        track.BindVisible(() => scroll.ContentWidth > scroll.ViewWidth);
        var length = State(0f);
        track.Arranging = (width, _) => length.Set(width);
        thumb.BindStyle(el =>
        {
            float width = length.Get();
            float size = Math.Max(24, width * scroll.ViewWidth / Math.Max(1, scroll.ContentWidth));
            travel = Math.Max(0, width - size);
            range = Math.Max(0, scroll.ContentWidth - scroll.ViewWidth);
            float position = scroll.X * travel / Math.Max(1, range);
            el.Width(size).Absolute(position, 1);
        });
        thumb.OnPointerDown(e => { start = e.X; offset = scroll.X; })
             .OnPointerMove(e => scroll.ScrollTo(offset + (e.X - start) * range / Math.Max(1, travel), scroll.Y));
        return track.OnPointerDown(e => scroll.ScrollBy(e.X < thumb.LayoutRect.X ? -scroll.ViewWidth : scroll.ViewWidth, 0));
    }
}
