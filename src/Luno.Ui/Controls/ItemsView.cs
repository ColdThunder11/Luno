using Luno.Core;
using Luno.Platform;

namespace Luno.Ui;

public static partial class Views
{
    /// <summary>Responsive virtual grid. The application supplies all cell content.</summary>
    public static Element VirtualGrid<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        SelectionModel<TKey> selection, Func<T, Element> render, float cellWidth = 112, float cellHeight = 108,
        Action<T>? activate = null, ScrollController? scroll = null, int overscan = 2,
        Action<T, float, float>? secondaryClick = null) where TKey : notnull
    {
        if (!float.IsFinite(cellWidth) || cellWidth <= 0) throw new ArgumentOutOfRangeException(nameof(cellWidth));
        return ItemsView(items, key, selection, render, cellHeight, cellWidth, activate,
            scroll ?? new(), overscan: overscan, secondaryClick: secondaryClick);
    }

    private static Element ItemsView<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        SelectionModel<TKey> selection, Func<T, Element> render, float height, float width,
        Action<T>? activate, ScrollController scroll, Func<float>? fullWidth = null,
        Func<KeyEvent, IReadOnlyList<T>, int, bool>? navigate = null, int overscan = 2,
        Action<T, float, float>? secondaryClick = null) where TKey : notnull
    {
        Element viewport = null!;
        Element Cell(T item, Func<int> getIndex)
        {
            TKey id = key(item);
            bool collapseOnRelease = false;
            var content = render(item);
            var cell = Box(content.Grow()).Radius(4).Overflow(Overflow.Hidden)
                .ThemeStyle((el, t) => el.Background(selection.Contains(id) ? t.BadgeBackground : Color.Transparent))
                .OnPointerDown(e =>
                {
                    collapseOnRelease = e.Mods == 0 && selection.Contains(id) && selection.Selected.Count > 1;
                    if (!collapseOnRelease) selection.Choose(items(), getIndex(), key, e.Mods);
                    if (e.Clicks == 2) activate?.Invoke(item);
                    e.Handled = true;
                })
                .OnPointerUp(e =>
                {
                    if (collapseOnRelease) selection.Select(id);
                    collapseOnRelease = false;
                });
            if (secondaryClick != null)
            {
                cell.OnSecondaryClick(e =>
                {
                    if (!selection.Contains(id)) selection.Select(id);
                    secondaryClick(item, e.X, e.Y);
                    e.Handled = true;
                });
            }
            cell.ItemPressed = (target, e) =>
            {
                if (!selection.Contains(id) || e.Mods != 0) selection.Choose(items(), getIndex(), key, e.Mods);
                if (e.Clicks == 2 && target.ClickHandler == null && target.PointerDownHandler == null)
                    activate?.Invoke(item);
            };
            // Padding between tiles remains available for starting a marquee.
            if (width > 0) return Box(cell.Absolute(4, 4, 4, 4));
            return cell;
        }

        viewport = VirtualizingPanel.BuildLiveIndex(items, key, Cell, height, scroll, width, overscan, fullWidth);
        viewport.OnKeyDown(e =>
        {
            var list = items();
            if (list.Count == 0) return;
            int current = selection.CurrentIndex(list, key);
            if (navigate?.Invoke(e, list, current) == true) { e.Handled = true; return; }
            if (e.Key == Key.A && (e.Mods & (Modifiers.Super | Modifiers.Ctrl)) != 0)
                selection.SelectAll(list.Select(key));
            else if (e.Key == Key.Escape) selection.Clear();
            else if (e.Key == Key.Enter && current >= 0 && activate != null)
            {
                if (!e.Repeat) activate(list[current]);
            }
            else
            {
                int step = scroll.Columns;
                int page = Math.Max(1, (int)(scroll.ViewHeight / height)) * step;
                int next = e.Key switch
                {
                    Key.Home => 0,
                    Key.End => list.Count - 1,
                    Key.PageDown => current + page,
                    Key.PageUp => current - page,
                    Key.Up => current - step,
                    Key.Down => current + step,
                    Key.Left when width > 0 => current - 1,
                    Key.Right when width > 0 => current + 1,
                    _ => int.MinValue
                };
                if (next == int.MinValue) return;
                if (current < 0 && e.Key != Key.End) next = 0;
                next = Math.Clamp(next, 0, list.Count - 1);
                selection.Choose(list, next, key, e.Mods & Modifiers.Shift);
                scroll.ScrollIntoView(next);
            }
            e.Handled = true;
        });
        if (width > 0 && selection.Multiple)
            Marquee(viewport, items, key, selection, scroll);
        else viewport.OnPointerDown(_ => selection.Clear());
        return viewport;
    }

    private static void Marquee<T, TKey>(Element view, Func<IReadOnlyList<T>> items,
        Func<T, TKey> key, SelectionModel<TKey> selection, ScrollController scroll) where TKey : notnull
    {
        var box = Box().Absolute(0, 0).Visible(false)
            .ThemeStyle((el, t) => el.Border(1, t.Accent).Background(t.Accent.WithAlpha(0.14f)));
        view.Add(box);
        float x0 = 0, y0 = 0;
        TKey[] keep = [];
        view.OnPointerDown(e =>
        {
            x0 = e.LocalX;
            y0 = e.LocalY + scroll.Y;
            keep = (e.Mods & (Modifiers.Ctrl | Modifiers.Super)) != 0 ? selection.Selected.ToArray() : [];
            if (keep.Length == 0) selection.Clear();
        }).OnPointerMove(e =>
        {
            if (!view.IsPressed || scroll.CellWidth <= 0) return;
            float x = e.LocalX, y = e.LocalY + scroll.Y;
            float left = Math.Min(x0, x), top = Math.Min(y0, y);
            float right = Math.Max(x0, x), bottom = Math.Max(y0, y);
            box.Visible(true).Absolute(left, top - scroll.Y).Size(right - left, bottom - top);
            var list = items();
            var keys = new List<TKey>(keep);
            int columns = scroll.Columns;
            int last = Math.Min(list.Count, ((int)(bottom / scroll.RowHeight) + 1) * columns);
            for (int i = Math.Max(0, (int)(top / scroll.RowHeight)) * columns; i < last; i++)
            {
                float cellX = i % columns * scroll.CellWidth, cellY = i / columns * scroll.RowHeight;
                if (cellX + 4 < right && cellX + scroll.CellWidth - 4 > left &&
                    cellY + 4 < bottom && cellY + scroll.RowHeight - 4 > top) keys.Add(key(list[i]));
            }
            selection.SelectAll(keys);
        });
        view.CaptureEnded += () => box.Visible(false);
    }
}
