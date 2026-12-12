using System;
using System.Collections.Generic;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// StoreRef locates the current value. Writes to a missing part's
// temporary default value are discarded.
public interface IStoreRef<T>
{
    // Ref returns where the value is.
    ref T Ref();
}

// StoreUpdate edits a store's draft in place.
public delegate void StoreUpdate<T>(ref T v);

// StorePart locates a part of the value without modifying it.
public delegate ref E StorePart<T, E>(ref T v);

// StoreFlags says what a store's node holds.
[Flags]
internal enum StoreFlags : byte
{
    // Gone says the part went: its row was removed. Reads give
    // its last value, and Update does nothing.
    Gone = 1 << 0,
    // ReadOnly says the node is an item of ui.ForStore over a list that
    // is not a store: what changes it is the list.
    ReadOnly = 1 << 1,
    // Told says Snap holds a value.
    Told = 1 << 2,
}

// StoreKid is a child node checked for changes during an update.
internal interface IStoreKid
{
    // Diff compares the part with what it last told, tells its readers
    // if it changed, and reports whether it did.
    bool Diff();
    // Stale reports whether the part changed with no Update.
    bool Stale();
    // Reaches reports whether the part holds pointers, slices or maps,
    // through which it reaches memory outside its span.
    bool Reaches();
    // SlotOf and SetSlot are the kid's index in its parent's kids.
    int SlotOf();
    void SetSlot(int i);
}

// StoreParent receives changes made by a child node's own Update.
internal interface IStoreParent
{
    void Touched(IStoreKid from, bool deep);
}

// StoreKind selects how changes are detected. Flat compares whole values,
// Pointer compares references and their contents, and Deep treats each
// update as a potential change.
public sealed class StoreKind<T>
{
    // Flat says the whole value is compared, with Equal: it holds nothing
    // shared with other values.
    public bool Flat;
    // Equal compares whole values; null for a deep kind, which every
    // Update that reaches it may have changed.
    public Func<T?, T?, bool>? Equal;
    // PointeeEqual and PointeeClone compare and snapshot the referenced value.
    public Func<T?, T?, bool>? PointeeEqual;
    public Func<T, T>? PointeeClone;

    private static StoreKind<T>? _flat;
    private static StoreKind<T>? _deep;

    // IsDeep says the value holds what may change without Equal seeing
    // it: every Update reaching it may have changed it.
    public bool IsDeep() => !Flat && PointeeEqual == null;

    // FlatKind compares values as a whole.
    public static StoreKind<T> FlatKind() =>
        _flat ??= new StoreKind<T>
        {
            Flat = true,
            Equal = static (a, b) => EqualityComparer<T>.Default.Equals(a, b),
        };

    // Clone mutable instances so later edits cannot change the stored snapshot.
    public static StoreKind<T> FlatKind(Func<T, T> clone) =>
        new()
        {
            Flat = true,
            Equal = static (a, b) => EqualityComparer<T>.Default.Equals(a, b),
            PointeeClone = clone,
        };

    // Pointer compares the reference first, then the value it points to.
    // Pointer is for a reference type: the reference itself is compared
    // first, then what it points to.
    public static StoreKind<T> Pointer(Func<T?, T?, bool> pointeeEqual, Func<T, T> pointeeClone) =>
        new()
        {
            Flat = false,
            Equal = static (a, b) => ReferenceEquals(a, b),
            PointeeEqual = pointeeEqual,
            PointeeClone = pointeeClone,
        };

    // DeepKind returns the kind of a value every reaching Update may
    // change: what holds references, slices or maps.
    public static StoreKind<T> DeepKind() => _deep ??= new StoreKind<T>();
}

// Store holds a plain value, a record, a slice of records or a
// server's reply, that readers follow part by part, as Solid 2's stores:
// a store is a tree of nodes, the root and the parts of its value that
// readers asked for (Field, and the rows of ui.ForStore), and each node has a
// version of its own. Update changes the value in place, as a draft, and
// then diffs what changed against the nodes: a node whose part is
// unchanged wakes nothing, however many read it. Views are never diffed:
// the data is.
//
// Readers explicitly identify which fields they use. Nodes represent
// the parts readers name, and Select derives a value from one with a memo
// whose equality cuts off the rest. How a node tells that its part
// changed depends on its type (see StoreKind): by equality for values that hold
// nothing shared (flat), by equality of the value referred to for a reference to
// one, and otherwise on every Update that reaches it, its Selects
// cutting off.
public sealed class Store<T> : IReader<T>, IStoreKid, IStoreParent
{
    internal readonly GNode N = new(NodeKind.Signal);
    // Value is a root's value, or the item of a row of ui.ForStore over a
    // plain list, or a part that went (Detach), frozen.
    internal T Value = default!;
    // At returns where a part of another store's value is now; null for
    // what holds its value.
    internal IStoreRef<T>? At;
    // Snap is the value last told, for flat types and references to them;
    // Buf holds a copy of what a reference pointed to.
    internal T Snap = default!;
    internal T? Buf;
    internal readonly StoreKind<T> Kind;
    // Same tells an item from the last, for items of a deep type.
    internal Func<T, T, bool>? Same;

    internal IStoreParent? Parent;
    internal readonly List<IStoreKid> Kids = [];
    // Slot is the node's index in its parent's kids.
    internal int Slot;
    internal StoreFlags Flags;
    // Moved, for a row's node, is told after its own Update changed
    // it, for ui.ForStore to check its key.
    internal Action? Moved;

    internal Store(T value, StoreKind<T> kind)
    {
        Value = value;
        Kind = kind;
    }

    internal Store(IStoreRef<T>? at, StoreKind<T> kind, IStoreParent? parent, Action? moved)
    {
        At = at;
        Kind = kind;
        Parent = parent;
        Moved = moved;
    }

    // Get returns the value, and subscribes the memo or effect running to the
    // node: it runs again as the part changes.
    public T Get()
    {
        Track(N);
        return Ptr();
    }

    // Peek returns the value without subscribing anything.
    public T Peek() => Ptr();

    // Update changes the value with fn, which edits it in place as a draft,
    // and then wakes the readers of the parts that changed, once, as a
    // handler's writes do. Writes belong in handlers and in a watch's apply,
    // as a signal's; one in a view's body, a memo or an effect is reported.
    // Updating a removed row does nothing.
    public void Update(StoreUpdate<T> fn)
    {
        if (InOwned()) CheckWrite(N);
        if ((Flags & StoreFlags.Gone) != 0) return;
        if ((Flags & StoreFlags.ReadOnly) != 0)
        {
            throw new Exception("ui: Update of the item of a ForStore over a list that is not a store: change the list");
        }
        if (StoreWrittenOutside != null && Stale()) StoreWrittenOutside();
        Rt.Batch++;
        try
        {
            fn(ref Ptr());
            if (!Diff()) return;
            Moved?.Invoke();
            if (Parent != null) Parent.Touched(this, Kind.IsDeep());
        }
        finally
        {
            Rt.Batch--;
            if (Rt.Batch == 0 && Rt.Computing == 0) FlushAll();
        }
    }

    // Set replaces the value, as an Update assigning it.
    public void Set(T v) => Update((ref T p) => p = v);

    // Field returns the node of a part of the value, where fn finds it: a
    // field, an element, or what a reference in it points to. Readers of the
    // part follow it alone, and its Update changes it in the store. fn runs
    // again as the store changes, so that it finds the part where it is then;
    // it must only find it. The node lasts as long as the component, branch
    // or row making it.
    public Store<E> Field<E>(StorePart<T, E> fn, StoreKind<E> kind)
    {
        var f = new Store<E>(new FieldAt<T, E>(this, fn), kind, this, null);
        f.Remember();
        AddKid(f);
        OnCleanup(() => RemoveKid(f));
        return f;
    }

    // Select returns a memo of what fn derives from the value, which wakes
    // its readers only when it changes (==): a label of a row, a count of a
    // list. It computes again as the node changes, and lasts as long as the
    // component, branch or row making it.
    public Memo<V> Select<V>(Func<T, V> fn) =>
        NewMemo(() =>
        {
            Track(N);
            return fn(Ptr());
        });

    // SelectFunc is Select for values == does not compare: equal tells them
    // unchanged, and with a null equal every change wakes the readers.
    public Memo<V> SelectFunc<V>(Func<T, V> fn, Func<V, V, bool>? equal) =>
        NewMemoFunc(() =>
        {
            Track(N);
            return fn(Ptr());
        }, equal);

    // Ptr returns where the value is now. A part not there, a reference a
    // Field found missing, reads as the zero value.
    internal ref T Ptr()
    {
        if (At == null) return ref Value;
        return ref At.Ref();
    }

    // Bump wakes the node's readers.
    internal void Bump()
    {
        N.Version++;
        Rt.Epoch++;
        for (Link? l = N.Subs; l != null; l = l.NextSub)
        {
            Mark(l.Obs!);
        }
    }

    // Remember records the value as told.
    internal void Remember() => RememberAt(ref Ptr());

    // RememberAt records the value at p, as told.
    internal void RememberAt(ref T p)
    {
        if (Kind.IsDeep()) return;
        if (Kind.Flat && Kind.PointeeClone != null)
        {
            // A class edited in place: the snapshot is a copy.
            Snap = Kind.PointeeClone(p);
        }
        else
        {
            Snap = p;
            if (Kind.PointeeClone != null) CloneElem(ref p);
        }
        Flags |= StoreFlags.Told;
    }

    // Differs reports whether the value differs from what was told last.
    internal bool Differs() => DiffersAt(ref Ptr());

    // DiffersAt reports whether the value at p differs from what was told
    // last.
    internal bool DiffersAt(ref T p)
    {
        if (Kind.IsDeep() || (Flags & StoreFlags.Told) == 0) return true;
        if (Kind.PointeeEqual == null) return !Kind.Equal!(p, Snap);
        // A reference to a compared value: the reference, or what it points
        // to.
        if (!Kind.Equal!(p, Snap)) return true;
        if (p is null) return false;
        return !Kind.PointeeEqual(p, Buf);
    }

    // CloneElem snapshots the value referenced by p.
    internal void CloneElem(ref T p)
    {
        if (p is null) return;
        Buf = Kind.PointeeClone!(p);
    }

    // Diff tells the node's readers if its value changed, and diffs its kids:
    // those of a flat value only when it changed, as they are parts of it.
    public bool Diff() => DiffAt(ref Ptr());

    // DiffAt is Diff with p, where the value is now.
    internal bool DiffAt(ref T p)
    {
        if ((Flags & StoreFlags.Gone) != 0) return false;
        if (!DiffersAt(ref p)) return false;
        RememberAt(ref p);
        Bump();
        DiffKids();
        return true;
    }

    // DiffKids diffs the kids.
    internal void DiffKids()
    {
        for (int i = 0; i < Kids.Count; i++)
        {
            Kids[i].Diff();
        }
    }

    // Stale reports whether a part under the node changed with no Update:
    // what development builds check as an Update starts.
    public bool Stale()
    {
        if ((Flags & StoreFlags.Gone) != 0) return false;
        if (!Kind.IsDeep()) return Differs();
        for (int i = 0; i < Kids.Count; i++)
        {
            if (Kids[i].Stale()) return true;
        }
        return false;
    }

    // Touched is told that from, a kid, changed with an Update of its own:
    // the kids it may have changed too are diffed, and the node tells its
    // readers and its parent in turn. Siblings are checked as well, but
    // unchanged values do not wake readers.
    void IStoreParent.Touched(IStoreKid from, bool deep)
    {
        for (int i = 0; i < Kids.Count; i++)
        {
            var k = Kids[i];
            if (ReferenceEquals(k, from)) continue;
            // The write may have gone through a reference, or k may
            // reach what it wrote through one.
            k.Diff();
        }
        if ((Flags & StoreFlags.Gone) != 0 || !Differs()) return;
        Remember();
        Bump();
        Moved?.Invoke();
        if (Parent != null) Parent.Touched(this, deep);
    }

    // AddKid adds k to the kids.
    internal void AddKid(IStoreKid k)
    {
        k.SetSlot(Kids.Count);
        Kids.Add(k);
    }

    // RemoveKid removes k by moving the last child into its place.
    internal void RemoveKid(IStoreKid k)
    {
        int i = k.SlotOf(), last = Kids.Count - 1;
        if (i > last || !ReferenceEquals(Kids[i], k)) return;
        Kids[i] = Kids[last];
        Kids[i].SetSlot(i);
        Kids.RemoveAt(last);
    }

    bool IStoreKid.Reaches() => !Kind.Flat;

    int IStoreKid.SlotOf() => Slot;

    void IStoreKid.SetSlot(int i) => Slot = i;
}

// FieldAt stores the location of a part selected by StorePart.
internal sealed class FieldAt<T, E>(Store<T> parent, StorePart<T, E> fn) : IStoreRef<E>
{
    public ref E Ref() => ref fn(ref parent.Ptr());
}

// StoreView tracks rows and compares them when the collection changes.
public interface IStoreView
{
    // Diff diffs the rows against the slice now, and reports whether
    // anything changed.
    bool Diff();
    // Stale reports whether a row changed with no Update.
    bool Stale();
}

// View is a StoreView under the store of a slice, and the parent of the
// rows' nodes.
public sealed class View : IStoreKid, IStoreParent
{
    internal readonly IStoreView V;
    internal IStoreParent? Parent;
    internal int Slot;

    internal View(IStoreView v, IStoreParent? parent)
    {
        V = v;
        Parent = parent;
    }

    public bool Diff() => V.Diff();

    public bool Stale() => V.Stale();

    bool IStoreKid.Reaches() => true;

    int IStoreKid.SlotOf() => Slot;

    void IStoreKid.SetSlot(int i) => Slot = i;

    // Touched is told that a row changed with its own Update: its siblings are
    // parts of the same slice, which it did not write, and the store of the
    // slice is told.
    void IStoreParent.Touched(IStoreKid from, bool deep) => Parent!.Touched(this, deep);
}

public static partial class Reactive
{
    // StoreWrittenOutside, when set, is called when Update finds that a part
    // of the store that something reads changed since the last Update: it was
    // written outside Update, through a reference or a slice a read handed
    // out, and nothing was told. ui sets it in development builds and Tester.
    public static Action? StoreWrittenOutside;

    // NewStore holds v and uses the supplied kind to detect changes.
    public static Store<T> NewStore<T>(T v, StoreKind<T> kind)
    {
        var s = new Store<T>(v, kind);
        s.Remember();
        return s;
    }

    // NewItem returns the store of a row of ui.ForStore over a list that is not a
    // store: read-only, changed by SetItem as the list changes. same tells
    // an item from the last when its type is deep.
    public static Store<T> NewItem<T>(T v, StoreKind<T> kind, Func<T, T, bool> same)
    {
        var s = new Store<T>(v, kind) { Same = same, Flags = StoreFlags.ReadOnly };
        s.Remember();
        return s;
    }

    // SetItem gives an item's store its new value, waking its readers if it
    // changed.
    public static void SetItem<T>(Store<T> s, T v)
    {
        try
        {
            if (s.Kind.IsDeep())
            {
                if (s.Same!(s.Value, v)) return;
                s.Value = v;
                s.Bump();
                s.DiffKids();
                return;
            }
            s.Value = v;
            s.Diff();
        }
        finally
        {
            Settle();
        }
    }

    // Settle runs what writes outside a batch, a flush or a computation woke,
    // as a signal's Set does.
    internal static void Settle()
    {
        if (Rt.Batch == 0 && Rt.Computing == 0 && !Rt.Flushing) FlushAll();
    }

    // NewElement returns the node of a row of ui.ForStore over a store of a slice:
    // at returns where its item is, moved is told when its own Update changed
    // it, and view, which AddView returned, is its parent.
    public static Store<T> NewElement<T>(View view, IStoreRef<T> at, StoreKind<T> kind, Action? moved)
    {
        var s = new Store<T>(at, kind, view, moved);
        s.Remember();
        return s;
    }

    // Diff diffs s, a row's node, against its item now, and reports whether
    // it changed. What it wakes runs as the Update or flush it is called in
    // ends.
    public static bool Diff<T>(Store<T> s) => s.Diff();

    // DiffAt is Diff with p, where the item is now: for ui.ForStore, which has
    // it at hand.
    public static bool DiffAt<T>(Store<T> s, ref T p) => s.DiffAt(ref p);

    // Stale reports whether s, a row's node, changed with no Update.
    public static bool Stale<T>(Store<T> s) => s.Stale();

    // Detach freezes s, a row's node whose row went, with last as its value:
    // reads give it, and Update does nothing.
    public static void Detach<T>(Store<T> s, T last)
    {
        s.Value = last;
        s.At = null;
        s.Flags |= StoreFlags.Gone;
    }

    // Attach brings back s, a row's node detached as its row went, which
    // came back: at returns where its item is again.
    public static void Attach<T>(Store<T> s, IStoreRef<T> at)
    {
        s.At = at;
        s.Flags &= ~StoreFlags.Gone;
        s.Diff();
        Settle();
    }

    // AddView registers v under s, a store of a slice, until the current owner
    // goes, and returns what its rows' nodes are under.
    public static View AddView<T>(Store<T> s, IStoreView v)
    {
        var w = new View(v, s);
        s.AddKid(w);
        OnCleanup(() => s.RemoveKid(w));
        return w;
    }
}
