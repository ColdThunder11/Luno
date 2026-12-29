using Luno.Reactive;

namespace Luno.Ui;

public static partial class Views
{
    /// <summary>Reorders by key. Changed snapshots rebuild only their own row.</summary>
    public static Element ForEach<T, TKey>(IReader<IReadOnlyList<T>> items, Func<T, TKey> keySelector,
        Func<T, Element> itemBuilder, float gap = 0, Direction direction = Direction.Column)
        where TKey : notnull => ForEach(items.Get, keySelector, itemBuilder, gap, direction);

    public static Element ForEach<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> keySelector,
        Func<T, Element> itemBuilder, float gap = 0, Direction direction = Direction.Column)
        where TKey : notnull => BuildList(items, keySelector, (row, _) => itemBuilder(row.Snapshot), null, gap, direction);

    public static Element ForEach<T, TKey>(IReader<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<T, Element> render, Func<Element> empty, float gap = 0, Direction direction = Direction.Column)
        where TKey : notnull => ForEach(items.Get, key, render, empty, gap, direction);

    public static Element ForEach<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<T, Element> render, Func<Element> empty, float gap = 0, Direction direction = Direction.Column)
        where TKey : notnull => BuildList(items, key, (row, _) => render(row.Snapshot), empty, gap, direction);

    /// <summary>The zero-based index is a reader so retained rows keep tracking their position.</summary>
    public static Element ForEach<T, TKey>(IReader<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<T, IReader<int>, Element> render, Func<Element>? empty = null, float gap = 0, Direction direction = Direction.Column)
        where TKey : notnull => ForEach(items.Get, key, render, empty, gap, direction);

    public static Element ForEach<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<T, IReader<int>, Element> render, Func<Element>? empty = null, float gap = 0, Direction direction = Direction.Column)
        where TKey : notnull => BuildList(items, key, (row, i) => render(row.Snapshot, row.TrackIndex(i)), empty, gap, direction);

    /// <summary>Preserves the row, focus and local state even when the item under a key is replaced.</summary>
    public static Element ForEachLive<T, TKey>(IReader<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<IReader<T>, IReader<int>, Element> render, Func<Element>? empty = null, float gap = 0,
        Direction direction = Direction.Column) where TKey : notnull =>
        ForEachLive(items.Get, key, render, empty, gap, direction);

    public static Element ForEachLive<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<IReader<T>, IReader<int>, Element> render, Func<Element>? empty = null, float gap = 0,
        Direction direction = Direction.Column) where TKey : notnull =>
        BuildList(items, key, (row, i) => render(row.TrackItem(), row.TrackIndex(i)), empty, gap, direction);

    private sealed class ListRow<T>(T item, Owner owner)
    {
        public Element Node = null!;
        public readonly Owner Scope = owner;
        public T Snapshot { get; private set; } = item;
        private Signal<T>? _item;
        private Signal<int>? _index;
        public IReader<T> TrackItem() => _item = State(Snapshot).OwnedWrite();
        public IReader<int> TrackIndex(int index) => _index = State(index).OwnedWrite();

        public bool Update(T next, int index)
        {
            if (_item == null && !EqualityComparer<T>.Default.Equals(Snapshot, next)) return false;
            Snapshot = next;
            _item?.Set(next);
            _index?.Set(index);
            return true;
        }
    }

    private static Element BuildList<T, TKey>(Func<IReadOnlyList<T>> items, Func<T, TKey> key,
        Func<ListRow<T>, int, Element> render, Func<Element>? empty, float gap, Direction direction)
        where TKey : notnull
    {
        var host = Box().Direction(direction).Gap(gap);
        var keyComparer = EqualityComparer<TKey>.Default;
        var active = new Dictionary<TKey, ListRow<T>>();
        var next = new Dictionary<TKey, ListRow<T>>();
        var nodes = new List<Element>();
        var currentKeys = new List<TKey>();
        var currentRows = new List<ListRow<T>>();
        var stagedKeys = new List<TKey>();
        ListRow<T>? placeholder = null;

        host.RunInScope(scope =>
        {
            ListRow<T> Build(T value, int index, bool isEmpty)
            {
                var tree = host.Tree!;
                var row = new ListRow<T>(value, tree.CreateChildOwner(scope));
                try
                {
                    UiBuildScope.Run(tree, host.Context, () =>
                        row.Scope.Run(() => row.Node = isEmpty ? empty!() : render(row, index)));
                    return row;
                }
                catch
                {
                    row.Scope.Dispose();
                    throw;
                }
            }

            void Remove(ListRow<T> row)
            {
                host.Remove(row.Node);
                row.Scope.Dispose();
            }

            Reactive.Reactive.NewEffect(() =>
            {
                var list = items();
                int count = list.Count;

                // Fast path 1: empty list
                if (count == 0)
                {
                    if (active.Count > 0)
                    {
                        foreach (var removed in active.Values) Remove(removed);
                        active.Clear();
                        currentKeys.Clear();
                        currentRows.Clear();
                    }
                    nodes.Clear();
                    if (empty != null)
                    {
                        placeholder ??= Build(default!, 0, true);
                        nodes.Add(placeholder.Node);
                    }
                    else if (placeholder != null)
                    {
                        Remove(placeholder);
                        placeholder = null;
                    }
                    host.SyncChildOrder(nodes);
                    return;
                }

                if (placeholder != null)
                {
                    Remove(placeholder);
                    placeholder = null;
                }

                // Compute keys once and test the common same-keys-same-order fast path
                // (avoids all Dictionary lookups, allocations, and SyncChildOrder/MarkLayoutDirty when structure is unchanged).
                stagedKeys.Clear();
                if (stagedKeys.Capacity < count) stagedKeys.Capacity = count;
                bool sameOrder = count == currentRows.Count;
                for (int i = 0; i < count; i++)
                {
                    TKey id = key(list[i]);
                    stagedKeys.Add(id);
                    if (sameOrder && !keyComparer.Equals(currentKeys[i], id))
                    {
                        sameOrder = false;
                    }
                }

                if (sameOrder)
                {
                    bool anyRebuilt = false;
                    for (int i = 0; i < count; i++)
                    {
                        var row = currentRows[i];
                        if (!row.Update(list[i], i))
                        {
                            Remove(row);
                            row = Build(list[i], i, false);
                            currentRows[i] = row;
                            active[stagedKeys[i]] = row;
                            anyRebuilt = true;
                        }
                    }
                    if (anyRebuilt)
                    {
                        nodes.Clear();
                        if (nodes.Capacity < count) nodes.Capacity = count;
                        for (int i = 0; i < count; i++) nodes.Add(currentRows[i].Node);
                        host.SyncChildOrder(nodes);
                    }
                    return;
                }

                // General keyed reconcile using ping-pong reusable Dictionary/List buffers (zero steady-state collection allocations).
                next.Clear();
                next.EnsureCapacity(count);
                nodes.Clear();
                if (nodes.Capacity < count) nodes.Capacity = count;
                currentKeys.Clear();
                if (currentKeys.Capacity < count) currentKeys.Capacity = count;
                currentRows.Clear();
                if (currentRows.Capacity < count) currentRows.Capacity = count;

                for (int i = 0; i < count; i++)
                {
                    T value = list[i];
                    TKey id = stagedKeys[i];
                    if (next.ContainsKey(id)) continue;
                    if (!active.Remove(id, out var row) || !row.Update(value, nodes.Count))
                    {
                        if (row != null) Remove(row);
                        row = Build(value, nodes.Count, false);
                    }
                    next.Add(id, row);
                    nodes.Add(row.Node);
                    currentKeys.Add(id);
                    currentRows.Add(row);
                }

                foreach (var removed in active.Values) Remove(removed);
                active.Clear();
                (active, next) = (next, active);
                host.SyncChildOrder(nodes);
            });
        });
        return host;
    }
}
