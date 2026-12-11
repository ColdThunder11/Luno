// Ported from MyGo (MIT), internal/reactive/selector.go.

using System;
using System.Collections.Generic;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// Selector tells many readers whether a source equals their key, waking
// only the readers whose answer changed: when the selection of a list of
// 3,000 rows moves, two rows run, not 3,000. It updates before the
// effects of the flush, so that what reads both the source and a key's
// answer sees them agree.
public sealed class Selector<K> where K : notnull
{
    internal readonly IReader<K> Src;
    internal K Current;
    internal readonly Dictionary<K, Signal<bool>> Entries;
    internal readonly Effect Effect;

    internal Selector(IReader<K> src)
    {
        Src = src;
        Entries = [];
        Current = src.Peek();
        Effect = NewPreEffect(() =>
        {
            var k = Src.Get();
            if (Eq(k, Current)) return;
            var prev = Current;
            Current = k;
            if (Entries.TryGetValue(prev, out var e) && e != null) e.Set(false);
            if (Entries.TryGetValue(k, out e) && e != null) e.Set(true);
        });
    }

    // Is reports whether the source equals k, and subscribes the running memo
    // or effect to that answer alone.
    public bool Is(K k)
    {
        if (Rt.Observer == null)
        {
            Track(null); // reports an untracked read, as any read
            return Eq(k, Current);
        }
        return Entry(Entries, k, Eq(k, Current)).Get();
    }
}

public static partial class Reactive
{
    // NewSelector returns a selector of src, belonging to the current owner.
    public static Selector<K> NewSelector<K>(IReader<K> src) where K : notnull => new(src);

    // Entry returns the signal of k in entries, made with v if there is none;
    // it goes from entries once nothing reads it. Go names it entry.
    internal static Signal<bool> Entry<K>(Dictionary<K, Signal<bool>> entries, K k, bool v) where K : notnull
    {
        if (entries.TryGetValue(k, out var e) && e != null) return e;
        // The selector's pre-effect writes it, which runs where a write
        // of the app's would not belong.
        e = NewSignal(v).OwnedWrite();
        SetEntryUnwatched(entries, k, e);
        entries[k] = e;
        return e;
    }

    // SetEntryUnwatched gives the entry its Unwatched, which Go writes as
    // Go's closure. It is set apart, for a steady reader of the entry not
    // to make the closure anew.
    internal static void SetEntryUnwatched<K>(Dictionary<K, Signal<bool>> entries, K k, Signal<bool> e) where K : notnull
    {
        e.N.Unwatched = () =>
        {
            if (entries.TryGetValue(k, out var cur) && ReferenceEquals(cur, e))
            {
                entries.Remove(k);
            }
        };
    }
}
