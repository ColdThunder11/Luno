using System;
using System.Collections.Generic;
using Luno.Reactive;

namespace Luno.Ui;

/// <summary>Non-null dictionary key wrapper supporting nullable generic <typeparamref name="T"/> without boxing.</summary>
internal readonly struct NullableKey<T>(T value) : IEquatable<NullableKey<T>>
{
    public readonly T Value = value;

    public bool Equals(NullableKey<T> other) => EqualityComparer<T>.Default.Equals(Value, other.Value);
    public override bool Equals(object? obj) => obj is NullableKey<T> other && Equals(other);
    public override int GetHashCode() => Value is null ? 0 : EqualityComparer<T>.Default.GetHashCode(Value);
}

/// <summary>
/// Bounded LRU cache of retained branch subtrees for <see cref="Views.Match{T}(Func{T}, Func{T, Element?}, int)"/>,
/// <see cref="Views.Show(Func{bool}, Func{Element}, Func{Element}?, bool)"/>, and <see cref="Views.TabView{T, TKey}"/>.
/// Inactive branches stay suspended (preserving <see cref="Element"/> trees, <see cref="Owner"/> scopes, scroll state,
/// and text/layout caches) and are evicted in least-recently-used order once <see cref="Capacity"/> is exceeded.
/// </summary>
internal sealed class LruBranchCache<TKey> where TKey : notnull
{
    internal sealed class Entry(TKey key, Element node, Owner owner)
    {
        public readonly TKey Key = key;
        public readonly Element Node = node;
        public readonly Owner Owner = owner;
    }

    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map;
    private readonly LinkedList<Entry> _lru = new();

    public int Capacity => _capacity;
    public int Count => _map.Count;

    public LruBranchCache(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        _map = new Dictionary<TKey, LinkedListNode<Entry>>(Math.Min(capacity, 16));
    }

    /// <summary>Finds <paramref name="key"/> and promotes it to the most-recently-used position.</summary>
    public bool TryTouch(TKey key, out Entry entry)
    {
        if (_map.TryGetValue(key, out LinkedListNode<Entry>? listNode))
        {
            if (!ReferenceEquals(_lru.First, listNode))
            {
                _lru.Remove(listNode);
                _lru.AddFirst(listNode);
            }
            entry = listNode.Value;
            return true;
        }
        entry = null!;
        return false;
    }

    /// <summary>Inserts or promotes <paramref name="entry"/> as MRU and evicts LRU entries past <see cref="Capacity"/>.</summary>
    public void Put(Entry entry, Action<Entry> onEvict)
    {
        if (_map.TryGetValue(entry.Key, out LinkedListNode<Entry>? existing))
        {
            _lru.Remove(existing);
            _map.Remove(entry.Key);
            onEvict(existing.Value);
        }

        LinkedListNode<Entry> node = _lru.AddFirst(entry);
        _map.Add(entry.Key, node);

        while (_map.Count > _capacity && _lru.Last is { } victim && !ReferenceEquals(victim, node))
        {
            _lru.RemoveLast();
            _map.Remove(victim.Value.Key);
            onEvict(victim.Value);
        }
    }

    /// <summary>Removes and evicts a specific key (for example, when a tab is closed).</summary>
    public bool Evict(TKey key, Action<Entry> onEvict)
    {
        if (!_map.Remove(key, out LinkedListNode<Entry>? node)) return false;
        _lru.Remove(node);
        onEvict(node.Value);
        return true;
    }

    /// <summary>Evicts all cached entries whose keys are not in <paramref name="aliveKeys"/>.</summary>
    public void RetainOnly(HashSet<TKey> aliveKeys, Action<Entry> onEvict)
    {
        LinkedListNode<Entry>? cur = _lru.Last;
        while (cur is not null)
        {
            LinkedListNode<Entry>? prev = cur.Previous;
            if (!aliveKeys.Contains(cur.Value.Key))
            {
                _lru.Remove(cur);
                _map.Remove(cur.Value.Key);
                onEvict(cur.Value);
            }
            cur = prev;
        }
    }

    /// <summary>Disposes and removes all cached entries.</summary>
    public void Clear(Action<Entry> onEvict)
    {
        LinkedListNode<Entry>? cur = _lru.First;
        while (cur is not null)
        {
            LinkedListNode<Entry>? next = cur.Next;
            onEvict(cur.Value);
            cur = next;
        }
        _lru.Clear();
        _map.Clear();
    }
}
