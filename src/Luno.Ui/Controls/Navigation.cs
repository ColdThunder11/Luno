using Luno.Platform;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Preferred extent is retained across temporary window size constraints.</summary>
public sealed class SplitViewState(float initial = 220)
{
    public Signal<float> Extent { get; } = Views.State(initial);
    public Signal<bool> Collapsed { get; } = Views.State(false);
    public void Reset() { Extent.Set(initial); Collapsed.Set(false); }
}

public static partial class Views
{
    /// <summary>Two panes. Nest splits for a sidebar, content area and trailing inspector.</summary>
    public static Element SplitView(Element first, Element second, SplitViewState state,
        float min = 100, float max = 600, float otherMin = 120,
        Direction direction = Direction.Row, bool trailing = false)
    {
        if (min < 0 || max < min || otherMin < 0) throw new ArgumentOutOfRangeException(nameof(min));
        bool row = direction == Direction.Row;
        float origin = 0, start = 0;
        const float thickness = 6;
        var available = State(float.MaxValue);
        float Clamp(float value)
        {
            float upper = Math.Clamp(available.Get() - otherMin - thickness, 0, max);
            return Math.Clamp(value, Math.Min(min, upper), upper);
        }

        var fixedPane = Box((trailing ? second : first).Grow()).NoShrink().Overflow(Overflow.Hidden);
        var flexPane = Box((trailing ? first : second).Grow()).Grow().Overflow(Overflow.Hidden);
        var handle = Box().NoShrink().Cursor(row ? Cursor.ResizeEW : Cursor.ResizeNS)
            .ThemeStyle((el, t) => el.Background(t.BorderSubtle).Hover(h => h.Background = t.Accent))
            .OnPointerDown(e =>
            {
                if (e.Clicks == 2) state.Reset();
                origin = row ? e.X : e.Y;
                start = state.Collapsed.Peek() ? 0 : Clamp(state.Extent.Peek());
            })
            .OnPointerMove(e =>
            {
                float next = start + ((row ? e.X : e.Y) - origin) * (trailing ? -1 : 1);
                state.Collapsed.Set(next < min / 2);
                if (!state.Collapsed.Peek()) state.Extent.Set(Clamp(next));
            })
            .OnKeyDown(e =>
            {
                if (e.Key == Key.Enter) state.Collapsed.Set(!state.Collapsed.Peek());
                else if (e.Key == Key.Home) state.Reset();
                else
                {
                    int delta = e.Key == (row ? Key.Left : Key.Up) ? -1 : e.Key == (row ? Key.Right : Key.Down) ? 1 : 0;
                    if (delta == 0) return;
                    state.Collapsed.Set(false);
                    state.Extent.Set(Clamp(state.Extent.Peek() + delta * (trailing ? -10 : 10)));
                }
                e.Handled = true;
            });
        if (row) handle.Width(thickness); else handle.Height(thickness);
        fixedPane.BindStyle(p =>
        {
            p.Visible(!state.Collapsed.Get());
            float size = Clamp(state.Extent.Get());
            if (row) p.Width(size); else p.Height(size);
        });
        var host = Box(trailing ? flexPane : fixedPane, handle, trailing ? fixedPane : flexPane)
            .Direction(direction).AlignItems(Align.Stretch).Overflow(Overflow.Hidden);
        host.Arranging = (w, h) => available.Set(row ? w : h);
        return host;
    }

    public static Element Breadcrumb<T, TKey>(Func<IReadOnlyList<T>> path, Func<T, TKey> key,
        Func<T, string> label, Action<T> navigate) where TKey : notnull =>
        ForEach(path, key, (item, index) => Row(
            Label("›").Muted().BindVisible(() => index.Get() != 0),
            Button(label(item), () => navigate(item)).Padding(4, 8)).NoShrink(),
            direction: Direction.Row).Scrollable();

    /// <summary>Controlled tab strip with a distinct content subtree for the active key.</summary>
    public static Element TabView<T, TKey>(Signal<IReadOnlyList<T>> tabs, Func<T, TKey> key,
        Func<T, string> title, Signal<TKey> active, Func<T, Element> content,
        Action? add = null, Func<T, bool>? canClose = null, Func<Element>? empty = null) where TKey : notnull
    {
        Element? strip = null;
        bool Selected(T item) => EqualityComparer<TKey>.Default.Equals(key(item), active.Get());
        int Find(T item) => tabs.Peek().ToList().FindIndex(t => EqualityComparer<TKey>.Default.Equals(key(t), key(item)));
        void Close(T item)
        {
            int index = Find(item);
            if (index < 0 || canClose?.Invoke(item) == false) return;
            var next = tabs.Peek().ToList();
            next.RemoveAt(index);
            Reactive.Reactive.Batch(() =>
            {
                if (Selected(item) && next.Count > 0) active.Set(key(next[Math.Min(index, next.Count - 1)]));
                tabs.Set(next);
            });
        }
        Element Tab(T item) => Row(
            Label(title(item)).MaxLines(1).Grow(),
            IconButton("×", () => Close(item)).BindVisible(() => canClose?.Invoke(item) ?? true))
            .Width(158).NoShrink().Padding(2, 6).Radius(6).Focusable()
            .ThemeStyle((el, t) => el.Background(Selected(item) ? t.BadgeBackground : t.Surface))
            .OnClick(() => active.Set(key(item)))
            .OnKeyDown(e =>
            {
                var list = tabs.Peek();
                if (e.Key == Key.Delete) Close(item);
                else if (e.Key is Key.Left or Key.Right)
                {
                    int next = (Find(item) + list.Count + (e.Key == Key.Left ? -1 : 1)) % list.Count;
                    active.Set(key(list[next]));
                    strip!.Children[next].Focus();
                }
                else return;
                e.Handled = true;
            })
            .Draggable(() => new(new TabDrag<T>(tabs, item)))
            .DropTarget(e =>
            {
                var source = ((TabDrag<T>)e.Data.Value!).Item;
                int from = Find(source), to = Find(item);
                if (from < 0 || to < 0 || from == to) return;
                var next = tabs.Peek().ToList();
                next.RemoveAt(from);
                next.Insert(to, source);
                tabs.Set(next);
            }, e => e.Data.Value is TabDrag<T> drag && drag.Owner == tabs ? DropOperation.Move : DropOperation.None);

        strip = ForEach(tabs, key, Tab, gap: 4, direction: Direction.Row).Grow().Scrollable();
        var body = Match(() =>
        {
            foreach (var item in tabs.Get()) if (Selected(item)) return (Found: true, Item: item);
            return (Found: false, Item: default(T)!);
        }, value => value.Found ? content(value.Item).Grow() : empty?.Invoke());
        return Column(Row(strip, add == null ? null : IconButton("+", add)).Height(38).NoShrink(), body.Grow());
    }

    private sealed record TabDrag<T>(object Owner, T Item);
}
