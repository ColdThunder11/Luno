// Ported from MyGo (MIT), internal/reactive/reconcile.go.

using System;
using System.Collections.Generic;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

public static partial class Reactive
{
    // Reconcile makes dst hold src's entries in src's order, matching them
    // with the entries of dst by key, as Solid 2's reconcile(value, key): an
    // entry whose key was there keeps its identity (a reference stays the one
    // it was, and takes the new value only where it differs), so that what
    // reads an unchanged entry wakes for nothing. It is for data fetched
    // again and replaced wholesale, in a store's Update. When nothing
    // changed, dst is left as it was. Keys not equal to themselves, as a NaN
    // under the default equality, and the second and later entries of a
    // key, match nothing.
    //
    // Go derives how to merge an entry from its type by reflection; C#
    // states it: equal tells whether an entry kept its value (Go's == where
    // it compares, else deep equality), and copy, for entries that keep
    // their identity as references (Go's pointers), takes the new value's
    // contents into the kept one. A null copy matches plain values, whose
    // entry is replaced where it differs.
    public static void Reconcile<E, K>(ref E[] dst, ReadOnlySpan<E> src, Func<E, K> key,
        Func<E, E, bool> equal, Action<E, E>? copy) where K : notnull
    {
        var old = dst;
        var at = new Dictionary<K, int>(old.Length);
        for (int i = 0; i < old.Length; i++)
        {
            var k = key(old[i]);
            if (Eq(k, k))
            {
                if (!at.ContainsKey(k)) at[k] = i;
            }
        }
        var outEntries = new E[src.Length];
        bool unchanged = old.Length == src.Length;
        for (int i = 0; i < src.Length; i++)
        {
            var e = src[i];
            var k = key(e);
            if (!at.TryGetValue(k, out int j))
            {
                outEntries[i] = e;
                unchanged = false;
                continue;
            }
            at.Remove(k); // matched once
            var (kept, merged) = Merge(old[j], e, equal, copy);
            outEntries[i] = merged;
            if (!kept || j != i) unchanged = false;
        }
        if (!unchanged) dst = outEntries;
    }

    // ReconcileByIndex makes dst hold src's entries, matching them by
    // position, as Solid 2's reconcile(value, null): the entry at index i
    // takes src[i]'s value where it differs, a reference keeping its
    // identity. It is for data of a fixed shape that changes in place, as a
    // dashboard's. equal and copy tell entries apart as Reconcile's do.
    public static void ReconcileByIndex<E>(ref E[] dst, ReadOnlySpan<E> src,
        Func<E, E, bool> equal, Action<E, E>? copy)
    {
        var old = dst;
        if (old.Length == src.Length)
        {
            for (int i = 0; i < src.Length; i++)
            {
                var (kept, merged) = Merge(old[i], src[i], equal, copy);
                old[i] = merged;
            }
            return;
        }
        var outEntries = new E[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            if (i < old.Length)
            {
                var (kept, merged) = Merge(old[i], src[i], equal, copy);
                outEntries[i] = merged;
            }
            else
            {
                outEntries[i] = src[i];
            }
        }
        dst = outEntries;
    }

    // Merge returns how Reconcile gives an entry, o, a new value, n: the
    // entry, and whether it kept its value. A reference stays o, and takes
    // what n refers to where that differs. Go derives it by reflection as
    // mergeFunc; here equal and copy say it.
    internal static (bool Kept, E Entry) Merge<E>(E o, E n, Func<E, E, bool> equal, Action<E, E>? copy)
    {
        if (copy == null)
        {
            if (equal(o, n)) return (true, o);
            return (false, n);
        }
        if (ReferenceEquals(o, n)) return (true, o);
        if (o is null || n is null) return (false, n);
        if (equal(o, n)) return (true, o);
        copy(o, n);
        return (false, o);
    }
}
