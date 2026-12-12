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
        var active = new Dictionary<TKey, ListRow<T>>();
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
                var next = new Dictionary<TKey, ListRow<T>>(list.Count);
                var nodes = new List<Element>(list.Count);
                if (list.Count == 0 && empty != null)
                {
                    placeholder ??= Build(default!, 0, true);
                    nodes.Add(placeholder.Node);
                }
                else if (placeholder != null)
                {
                    Remove(placeholder);
                    placeholder = null;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    T value = list[i];
                    TKey id = key(value);
                    if (next.ContainsKey(id)) continue;
                    if (!active.Remove(id, out var row) || !row.Update(value, nodes.Count))
                    {
                        if (row != null) Remove(row);
                        row = Build(value, nodes.Count, false);
                    }
                    next.Add(id, row);
                    nodes.Add(row.Node);
                }
                foreach (var removed in active.Values) Remove(removed);
                active = next;
                host.SyncChildOrder(nodes);
            });
        });
        return host;
    }
}
