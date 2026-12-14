using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Reactive projection of an immutable source snapshot. Construct in a view scope.</summary>
public sealed class CollectionView<T> : IReader<IReadOnlyList<T>>
{
    public Signal<Func<T, bool>?> Filter { get; } = Views.State<Func<T, bool>?>(null);
    public Signal<Comparison<T>?> Sort { get; } = Views.State<Comparison<T>?>(null);
    private readonly Memo<IReadOnlyList<T>> _items;

    public CollectionView(Func<IReadOnlyList<T>> source)
    {
        _items = Views.Computed<IReadOnlyList<T>>(() =>
        {
            var list = source();
            var filter = Filter.Get();
            var sort = Sort.Get();
            if (filter == null && sort == null) return list;
            IEnumerable<T> query = filter == null ? list : list.Where(filter);
            if (sort != null) query = query.Order(Comparer<T>.Create(sort));
            return query.ToArray();
        });
    }

    public IReadOnlyList<T> Get() => _items.Get();
    public IReadOnlyList<T> Peek() => _items.Peek();
    public IReadOnlyList<IGrouping<TKey, T>> Groups<TKey>(Func<T, TKey> group) =>
        Get().GroupBy(group).ToArray();
}
