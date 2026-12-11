// Ported from MyGo (MIT), internal/reactive/set.go.

using System;
using System.Collections.Generic;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// Set is a set of keys whose readers follow only what they asked about:
// Has(k) follows whether k is in it, so that adding or taking out a key
// wakes the readers of that key alone, as Selector does for one value.
// Len and Keys follow the whole set. It is the selection of a list whose
// user chooses several rows, or the items of a tree that are open.
public sealed class Set<K> where K : notnull
{
    // KeySet is the keys in the set: Go names the field keys, which the
    // Keys method here takes.
    internal readonly HashSet<K> KeySet;
    internal readonly Dictionary<K, Signal<bool>> Entries;
    // All changes whenever the set does, for Len and Keys.
    internal readonly Signal<byte> All;

    internal Set(ReadOnlySpan<K> keys)
    {
        KeySet = new HashSet<K>(keys.Length);
        Entries = [];
        // Go holds a Signal[struct{}] whose value is never set; the value
        // here is never read either.
        All = new Signal<byte>(new GNode(NodeKind.Signal), 0, null);
        foreach (var k in keys) KeySet.Add(k);
    }

    // Has reports whether k is in the set, and subscribes the running memo or
    // effect to that answer alone.
    public bool Has(K k)
    {
        bool inSet = KeySet.Contains(k);
        if (Rt.Observer == null)
        {
            Track(null); // reports an untracked read, as any read
            return inSet;
        }
        return Entry(Entries, k, inSet).Get();
    }

    // PeekHas reports whether k is in the set, subscribing nothing.
    public bool PeekHas(K k) => KeySet.Contains(k);

    // Len returns how many keys the set holds, and follows the whole set.
    public int Len()
    {
        All.Get();
        return KeySet.Count;
    }

    // PeekLen returns how many keys the set holds, subscribing nothing.
    public int PeekLen() => KeySet.Count;

    // Keys returns the keys of the set, in no order, and follows the whole
    // set.
    public K[] Keys()
    {
        All.Get();
        return PeekKeys();
    }

    // PeekKeys returns the keys of the set, in no order, subscribing nothing.
    public K[] PeekKeys()
    {
        var keys = new K[KeySet.Count];
        int i = 0;
        foreach (var k in KeySet) keys[i++] = k;
        return keys;
    }

    // Put puts k in the set, or takes it out, and reports whether that
    // changed the set. Go names it Set, which C# cannot: the method would
    // carry the type's name.
    public bool Put(K k, bool inSet)
    {
        if (InOwned()) CheckWrite(All.N);
        bool was = KeySet.Contains(k);
        if (was == inSet) return false;
        if (inSet) KeySet.Add(k);
        else KeySet.Remove(k);
        Batch(() =>
        {
            if (Entries.TryGetValue(k, out var e) && e != null) e.Set(inSet);
            Changed(All.N); // reported above
        });
        return true;
    }

    // Add puts k in the set.
    public void Add(K k) => Put(k, true);

    // Delete takes k out of the set.
    public void Delete(K k) => Put(k, false);

    // Toggle puts k in the set or takes it out.
    public void Toggle(K k)
    {
        bool inSet = KeySet.Contains(k);
        Put(k, !inSet);
    }

    // Clear takes every key out of the set and reports whether it held any.
    // It wakes the readers of the keys it held, and of the whole set.
    public bool Clear()
    {
        if (InOwned()) CheckWrite(All.N);
        if (KeySet.Count == 0) return false;
        Batch(() =>
        {
            foreach (var k in KeySet)
            {
                if (Entries.TryGetValue(k, out var e) && e != null) e.Set(false);
            }
            KeySet.Clear();
            Changed(All.N); // reported above
        });
        return true;
    }

    // Replace makes keys the set's only keys. It wakes the readers of the
    // keys that came or went, and of the whole set if it changed.
    public void Replace(params ReadOnlySpan<K> keys)
    {
        if (InOwned()) CheckWrite(All.N);
        var next = new HashSet<K>(keys.Length);
        foreach (var k in keys) next.Add(k);
        Batch(() =>
        {
            bool diff = false;
            foreach (var k in KeySet)
            {
                if (!next.Contains(k))
                {
                    diff = true;
                    if (Entries.TryGetValue(k, out var e) && e != null) e.Set(false);
                }
            }
            foreach (var k in next)
            {
                if (!KeySet.Contains(k))
                {
                    diff = true;
                    if (Entries.TryGetValue(k, out var e) && e != null) e.Set(true);
                }
            }
            KeySet.Clear();
            foreach (var k in next) KeySet.Add(k);
            if (diff) Changed(All.N); // reported above
        });
    }
}

public static partial class Reactive
{
    // NewSet returns a set holding keys.
    public static Set<K> NewSet<K>(params ReadOnlySpan<K> keys) where K : notnull => new(keys);
}
