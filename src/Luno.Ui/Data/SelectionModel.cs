using Luno.Platform;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Selection belongs to item identities, independent of row order and virtualization.</summary>
public sealed class SelectionModel<TKey>(bool multiple = true) where TKey : notnull
{
    private readonly Signal<HashSet<TKey>> _keys = Views.State(new HashSet<TKey>());
    private TKey _anchor = default!, _current = default!;
    private bool _hasAnchor, _hasCurrent;

    public bool Multiple => multiple;
    public IReadOnlySet<TKey> Selected => _keys.Get();
    public bool Contains(TKey key) => _keys.Get().Contains(key);
    public bool TryGetCurrent(out TKey key)
    {
        _ = _keys.Get();
        key = _current;
        return _hasCurrent;
    }

    public void Clear()
    {
        _hasAnchor = _hasCurrent = false;
        _keys.Set([]);
    }

    public void Select(TKey key) => Set([key], key, false);

    public void Toggle(TKey key)
    {
        var next = multiple ? new HashSet<TKey>(_keys.Peek()) : [];
        if (!next.Add(key)) next.Remove(key);
        Set(next, key, false);
    }

    public void SelectAll(IEnumerable<TKey> keys)
    {
        var next = (multiple ? keys : keys.Take(1)).ToHashSet();
        if (next.Count == 0) Clear();
        else Set(next, next.First(), false);
    }

    /// <summary>Remove deleted items. Filtering alone need not discard hidden selections.</summary>
    public void Retain(IEnumerable<TKey> remaining)
    {
        var available = remaining.ToHashSet();
        var next = new HashSet<TKey>(_keys.Peek());
        next.IntersectWith(available);
        if (_hasAnchor && !available.Contains(_anchor)) _hasAnchor = false;
        if (_hasCurrent && !available.Contains(_current)) _hasCurrent = false;
        _keys.Set(next);
    }

    public void Choose<T>(IReadOnlyList<T> items, int index, Func<T, TKey> key, Modifiers mods = 0)
    {
        TKey id = key(items[index]);
        bool additive = multiple && (mods & (Modifiers.Super | Modifiers.Ctrl)) != 0;
        if (multiple && _hasAnchor && mods.HasFlag(Modifiers.Shift))
        {
            int start = IndexOf(items, key, _anchor);
            if (start >= 0)
            {
                var next = additive ? new HashSet<TKey>(_keys.Peek()) : [];
                for (int i = Math.Min(start, index); i <= Math.Max(start, index); i++) next.Add(key(items[i]));
                Set(next, id, true);
                return;
            }
        }
        if (additive) Toggle(id);
        else Select(id);
    }

    internal int CurrentIndex<T>(IReadOnlyList<T> items, Func<T, TKey> key) =>
        _hasCurrent ? IndexOf(items, key, _current) : -1;

    private static int IndexOf<T>(IReadOnlyList<T> items, Func<T, TKey> key, TKey value)
    {
        for (int i = 0; i < items.Count; i++)
            if (EqualityComparer<TKey>.Default.Equals(key(items[i]), value)) return i;
        return -1;
    }

    private void Set(HashSet<TKey> keys, TKey current, bool range)
    {
        if (!range) { _anchor = current; _hasAnchor = true; }
        _current = current;
        _hasCurrent = true;
        _keys.Set(keys);
    }
}
