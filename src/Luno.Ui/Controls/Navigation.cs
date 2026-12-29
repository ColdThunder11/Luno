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
            .BackgroundToken(ThemeColor.BorderSubtle)
            .Hover(static h => h.SetBackgroundToken(ThemeColor.Accent))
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

    /// <summary>Two proportional panes with a draggable divider; double-clicking resets to <paramref name="initialRatio"/>.</summary>
    public static Element SplitView(Element first, Element second, Direction direction = Direction.Row,
        float initialRatio = 0.5f, float minFirst = 80f, float minSecond = 80f, float splitterSize = 6f,
        Signal<float>? ratio = null)
    {
        bool row = direction == Direction.Row;
        float def = Math.Clamp(initialRatio, 0.05f, 0.95f);
        Signal<float> splitRatio = ratio ?? State(def);
        Signal<float> span = State(0f);
        float ClampSize(float total, float r)
        {
            float usable = MathF.Max(0f, total - splitterSize);
            if (usable <= 0f) return 0f;
            float lo = MathF.Min(minFirst, usable * 0.5f);
            return Math.Clamp(usable * Math.Clamp(r, 0f, 1f), lo, MathF.Max(lo, usable - minSecond));
        }

        float origin = 0f, start = 0f;
        var paneA = Box(first).Overflow(Overflow.Hidden).NoShrink();
        if (row) paneA.MinContentWidthOverride = minFirst;
        else paneA.MinContentHeightOverride = minFirst;
        var paneB = Box(second).Overflow(Overflow.Hidden).Grow().MinWidth(0f).MinHeight(0f);
        paneA.BindStyle(el =>
        {
            float total = span.Get();
            if (total <= 0f) return;
            float size = ClampSize(total, splitRatio.Get());
            if (row) el.Width(size); else el.Height(size);
        });
        var handle = Box().NoShrink().AlignSelf(Align.Stretch).Cursor(row ? Cursor.ResizeColumn : Cursor.ResizeRow)
            .ThemeStyle((el, t) => el.Background(t.BorderSubtle).Hover(h => h.Background = t.Accent.WithAlpha(0.55f)).Pressed(p => p.Background = t.Accent))
            .OnPointerDown(e =>
            {
                if (e.Clicks >= 2) { splitRatio.Set(def); return; }
                origin = row ? e.X : e.Y;
                start = ClampSize(span.Peek(), splitRatio.Peek());
            })
            .OnPointerMove(e =>
            {
                if (span.Peek() <= splitterSize) return;
                float usable = MathF.Max(1f, span.Peek() - splitterSize);
                float lo = MathF.Min(minFirst, usable * 0.5f);
                float next = Math.Clamp(start + (row ? e.X : e.Y) - origin, lo, MathF.Max(lo, usable - minSecond));
                splitRatio.Set(next / usable);
            });
        if (row) handle.Width(splitterSize); else handle.Height(splitterSize);
        var host = (row ? Row(paneA, handle, paneB) : Column(paneA, handle, paneB)).Overflow(Overflow.Hidden);
        host.Arranging = (w, h) => { float s = row ? w : h; if (MathF.Abs(s - span.Peek()) > 0.5f) span.Set(s); };
        return host;
    }

    public static Element Breadcrumb<T, TKey>(Func<IReadOnlyList<T>> path, Func<T, TKey> key,
        Func<T, string> label, Action<T> navigate) where TKey : notnull =>
        ForEach(path, key, (item, index) => Row(
            Label("›").Muted().BindVisible(() => index.Get() != 0),
            Button(label(item), () => navigate(item)).Padding(4, 8)).NoShrink(),
            direction: Direction.Row).Scrollable();

    /// <summary>Controlled tab strip with a distinct content subtree for the active key. Set <paramref name="keepAlive"/> &gt; 0 to retain up to that many open tabs in an LRU cache (closed tabs are always disposed immediately).</summary>
    public static Element TabView<T, TKey>(Signal<IReadOnlyList<T>> tabs, Func<T, TKey> key,
        Func<T, string> title, Signal<TKey> active, Func<T, Element> content,
        Action? add = null, Func<T, bool>? canClose = null, Func<Element>? empty = null,
        int keepAlive = 0) where TKey : notnull
    {
        ArgumentOutOfRangeException.ThrowIfNegative(keepAlive);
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
            .BindValue(() => Selected(item), static (el, sel) => el.BackgroundToken(sel ? ThemeColor.BadgeBackground : ThemeColor.Surface))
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
        Element body;
        if (keepAlive == 0)
        {
            body = Match(() =>
            {
                foreach (var item in tabs.Get()) if (Selected(item)) return (Found: true, Item: item);
                return (Found: false, Item: default(T)!);
            }, value => value.Found ? content(value.Item).Grow() : empty?.Invoke());
        }
        else
        {
            body = BuildKeepAliveTabBody(tabs, key, active, content, empty, keepAlive);
        }
        return Column(Row(strip, add == null ? null : IconButton("+", add)).Height(38).NoShrink(), body.Grow());
    }

    private static Element BuildKeepAliveTabBody<T, TKey>(
        Signal<IReadOnlyList<T>> tabs,
        Func<T, TKey> key,
        Signal<TKey> active,
        Func<T, Element> content,
        Func<Element>? empty,
        int keepAlive) where TKey : notnull
    {
        var host = new Element(ElementKind.Box);
        var cache = new LruBranchCache<TKey>(keepAlive);
        var aliveKeys = new HashSet<TKey>();
        var keyComparer = EqualityComparer<TKey>.Default;
        LruBranchCache<TKey>.Entry? activeEntry = null;
        Owner? emptyOwner = null;
        Element? emptyNode = null;

        void DisposeEntry(LruBranchCache<TKey>.Entry entry)
        {
            if (ReferenceEquals(entry.Node.Parent, host)) host.Remove(entry.Node);
            else entry.Node.DetachFromTree();
            entry.Owner.Dispose();
        }

        void ClearEmpty()
        {
            if (emptyNode is not null)
            {
                host.Remove(emptyNode);
                emptyNode = null;
            }
            emptyOwner?.Dispose();
            emptyOwner = null;
        }

        host.RunInScope(scope =>
        {
            Reactive.Reactive.OnCleanup(() =>
            {
                activeEntry = null;
                cache.Clear(DisposeEntry);
                ClearEmpty();
            });

            Reactive.Reactive.NewEffect(() =>
            {
                IReadOnlyList<T> list = tabs.Get();
                TKey activeKey = active.Get();

                aliveKeys.Clear();
                bool found = false;
                T activeItem = default!;
                for (int i = 0; i < list.Count; i++)
                {
                    T item = list[i];
                    TKey k = key(item);
                    aliveKeys.Add(k);
                    if (!found && keyComparer.Equals(k, activeKey))
                    {
                        found = true;
                        activeItem = item;
                    }
                }

                // Immediately evict and dispose any tabs that were closed/removed from the tab list.
                if (activeEntry is not null && !aliveKeys.Contains(activeEntry.Key))
                {
                    var closed = activeEntry;
                    activeEntry = null;
                    cache.Evict(closed.Key, DisposeEntry);
                }
                cache.RetainOnly(aliveKeys, DisposeEntry);

                if (!found)
                {
                    if (activeEntry is not null)
                    {
                        host.SuspendChild(activeEntry.Node);
                        activeEntry = null;
                    }
                    if (empty is not null && emptyNode is null)
                    {
                        Owner branch = null!;
                        scope.Run(() => branch = Reactive.Reactive.NewOwner());
                        Element? built = null;
                        UiTree? tree = host.Tree;
                        try
                        {
                            if (tree is not null) UiBuildScope.Run(tree, host.Context, () => branch.Run(() => built = empty()));
                            else branch.Run(() => built = empty());
                        }
                        catch
                        {
                            branch.Dispose();
                            throw;
                        }
                        if (built is not null)
                        {
                            emptyOwner = branch;
                            emptyNode = built;
                            host.Visible(true);
                            host.Add(built);
                        }
                        else
                        {
                            branch.Dispose();
                            host.Visible(false);
                        }
                    }
                    else if (empty is null)
                    {
                        host.Visible(false);
                    }
                    return;
                }

                ClearEmpty();

                if (activeEntry is not null && keyComparer.Equals(activeEntry.Key, activeKey))
                {
                    cache.TryTouch(activeKey, out _);
                    return;
                }

                if (activeEntry is not null)
                {
                    host.SuspendChild(activeEntry.Node);
                    activeEntry = null;
                }

                if (cache.TryTouch(activeKey, out var hit))
                {
                    activeEntry = hit;
                    host.Visible(true);
                    host.ResumeChild(hit.Node);
                    return;
                }

                Owner tabOwner = null!;
                scope.Run(() => tabOwner = Reactive.Reactive.NewOwner());
                Element tabNode = null!;
                UiTree? uiTree = host.Tree;
                try
                {
                    if (uiTree is not null)
                    {
                        UiBuildScope.Run(uiTree, host.Context, () => tabOwner.Run(() => tabNode = content(activeItem).Grow()));
                    }
                    else
                    {
                        tabOwner.Run(() => tabNode = content(activeItem).Grow());
                    }
                }
                catch
                {
                    tabOwner.Dispose();
                    throw;
                }

                var entry = new LruBranchCache<TKey>.Entry(activeKey, tabNode, tabOwner);
                activeEntry = entry;
                host.Visible(true);
                host.Add(tabNode);
                cache.Put(entry, DisposeEntry);
            });
        });

        return host;
    }

    private sealed record TabDrag<T>(object Owner, T Item);
}
