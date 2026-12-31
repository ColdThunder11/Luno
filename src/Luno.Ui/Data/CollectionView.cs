using System.Collections;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Reactive projection of an immutable source snapshot. Construct in a view scope.</summary>
public sealed class CollectionView<T> : IReader<IReadOnlyList<T>>
{
    public Signal<Func<T, bool>?> Filter { get; } = Views.State<Func<T, bool>?>(null);
    public Signal<Comparison<T>?> Sort { get; } = Views.State<Comparison<T>?>(null);
    private readonly Memo<IReadOnlyList<T>> _items;
    private readonly IndexComparer _comparer = new();
    private int[] _indicesA = [];
    private int[] _indicesB = [];
    private bool _useB;

    public CollectionView(Func<IReadOnlyList<T>> source)
    {
        _items = Views.Computed<IReadOnlyList<T>>(() =>
        {
            var list = source();
            var filter = Filter.Get();
            var sort = Sort.Get();
            if (filter == null && sort == null) return list;

            int srcCount = list.Count;
            ref int[] buf = ref (_useB ? ref _indicesB : ref _indicesA);
            _useB = !_useB;
            if (buf.Length < srcCount)
            {
                buf = new int[Math.Max(srcCount, buf.Length * 2)];
            }

            int count = 0;
            if (filter == null)
            {
                for (int i = 0; i < srcCount; i++) buf[i] = i;
                count = srcCount;
            }
            else
            {
                for (int i = 0; i < srcCount; i++)
                {
                    if (filter(list[i])) buf[count++] = i;
                }
            }

            if (sort != null && count > 1)
            {
                _comparer.Reset(list, sort);
                try
                {
                    Array.Sort(buf, 0, count, _comparer);
                }
                finally
                {
                    _comparer.Clear();
                }
            }

            return new IndexedListView<T>(list, buf, count);
        });
    }

    public IReadOnlyList<T> Get() => _items.Get();
    public IReadOnlyList<T> Peek() => _items.Peek();
    public IReadOnlyList<IGrouping<TKey, T>> Groups<TKey>(Func<T, TKey> group) =>
        Get().GroupBy(group).ToArray();

    private sealed class IndexComparer : IComparer<int>
    {
        private IReadOnlyList<T>? _source;
        private Comparison<T>? _sort;

        public void Reset(IReadOnlyList<T> source, Comparison<T> sort)
        {
            _source = source;
            _sort = sort;
        }

        public void Clear()
        {
            _source = null;
            _sort = null;
        }

        public int Compare(int x, int y)
        {
            int c = _sort!(_source![x], _source[y]);
            return c != 0 ? c : x.CompareTo(y);
        }
    }
}

/// <summary>Zero-copy read-only list projection backed by a source list and an index array.</summary>
internal sealed class IndexedListView<T>(IReadOnlyList<T> source, int[] indices, int count) : IReadOnlyList<T>
{
    public int Count => count;

    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index));
            return source[indices[index]];
        }
    }

    public IEnumerator<T> GetEnumerator() => new Enumerator(source, indices, count);
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private struct Enumerator(IReadOnlyList<T> source, int[] indices, int count) : IEnumerator<T>
    {
        private int _index = -1;

        public T Current => source[indices[_index]];
        object? IEnumerator.Current => Current;
        public bool MoveNext() => ++_index < count;
        public void Reset() => _index = -1;
        public void Dispose() { }
    }
}
