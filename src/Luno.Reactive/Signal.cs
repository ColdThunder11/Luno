// Ported from MyGo (MIT), internal/reactive/signal.go.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// IReader is a value that can be read and tracked: a signal or a memo.
public interface IReader<out T>
{
    T Get();
    T Peek();

    /// <summary>Reads and subscribes to the current value (Vue ref.value style).</summary>
    T Value => Get();
}

// Signal holds a value that memos and effects read and are run again for
// when it changes.
public sealed class Signal<T> : IReader<T>
{
    internal readonly GNode N;
    private T _value;
    internal Func<T, T, bool>? Equal;

    internal Signal(GNode n, T value, Func<T, T, bool>? equal)
    {
        N = n;
        _value = value;
        Equal = equal;
    }

    /// <summary>Gets (tracked) or sets the reactive value directly (e.g. <c>count.Value++</c>).</summary>
    public T Value
    {
        get => Get();
        set => Set(value);
    }

    // Get returns the value, and subscribes the memo or effect running to it.
    public T Get()
    {
        Track(N);
        return _value;
    }

    // Peek returns the value without subscribing anything to it.
    public T Peek() => _value;

    // Set changes the value, and runs what reads it unless in a Batch.
    public void Set(T v)
    {
        if (InOwned()) CheckWrite(N);
        if (Equal != null && Equal(_value, v)) return;
        _value = v;
        Changed(N);
    }

    // Update sets the value to what fn returns of it.
    public void Update(Func<T, T> fn) => Set(fn(_value));

    // Any returns the value as an any, tracked as Get is: for code that takes
    // values of any type, as ui.Textf's arguments.
    public object? Any() => Get();

    // Format formats the value, read as Get reads it, so that a signal
    // prints as its value: fmt.Sprintf("%d", count). Go formats through
    // fmt.Formatter; here the value is shown as ToString.
    public override string ToString() => Get()?.ToString() ?? "";

    // Notify wakes what reads the signal, for a value changed in place.
    public void Notify()
    {
        if (InOwned()) CheckWrite(N);
        Changed(N);
    }

    // OwnedWrite lets the signal be written while a component's body, a memo
    // or an effect runs, which is otherwise reported (WriteInOwnedScope), and
    // returns it: for state the graph's own machinery keeps, as a boundary's
    // count of what it waits for, never to quiet a write that belongs in a
    // handler or a watch's apply.
    public Signal<T> OwnedWrite()
    {
        N.Status |= NodeStatus.Writable;
        return this;
    }
}

// Memo is a value derived from signals and other memos, computed when read
// after what it read changed, and only then. What reads a memo runs again
// only when its value changes.
public sealed class Memo<T> : IReader<T>, IComputer
{
    internal readonly GNode N;
    private T _value = default!;
    internal readonly Func<T> Fn;
    internal Func<T, T, bool>? Equal;

    internal Memo(Func<T> fn, Func<T, T, bool>? equal)
    {
        Fn = fn;
        Equal = equal;
        N = new GNode(NodeKind.Memo) { Flags = NodeFlags.Dirty, Self = this };
        Adopt(N);
    }

    /// <summary>Gets (tracked, lazy-computed) or overrides the memo value directly.</summary>
    public T Value
    {
        get => Get();
        set => Set(value);
    }

    bool IComputer.Compute() => Compute();

    internal bool Compute()
    {
        Rt.Stats.Memos++;
        if (N.Inner != null) N.Inner.DisposeOwned();
        bool first = N.Version == 0;
        var (v, st) = TrackedGet();
        if (st != 0 || N.Status != 0) return Computed(v, st, first);
        if (!first && Equal != null && Equal(_value, v)) return false;
        _value = v;
        return true;
    }

    // Computed ends a run of Compute that read a value not ready or failed,
    // or that ran through after one did: off the path of a memo that never
    // waits.
    private bool Computed(T v, NodeStatus st, bool first)
    {
        if (st != 0)
        {
            // It read a value not ready, or failed: that is its value now,
            // which its readers take, and a failure of its own is over.
            var err = Rt.Caught;
            Rt.Caught = null;
            if ((N.Status & NodeStatus.Failed) != 0) Settled(N);
            return SetStatus(N, st, err);
        }
        bool had = (N.Status & (NodeStatus.NotReady | NodeStatus.Errored)) != 0;
        if (had) SetStatus(N, 0, null);
        if ((N.Status & NodeStatus.Failed) != 0)
        {
            // A run the flush made failed (Catch): it ran through now.
            Settled(N);
        }
        if (!first && !had && Equal != null && Equal(_value, v)) return false;
        _value = v;
        return true;
    }

    // TrackedGet computes, tracked. A computation that throws leaves the memo
    // dirty, with what it read before, to compute again when read again. One
    // that read a value not ready, or failed, stops there and reports its
    // status: the memo keeps what it read, clean, to compute again when that
    // changes. Go names it get.
    private (T Value, NodeStatus Status) TrackedGet()
    {
        var s = Begin(N);
        T v;
        try
        {
            v = Fn();
        }
        catch (Exception r)
        {
            // Go's deferred call: st = stopped(&m.n, s, recover()).
            return (default!, Stopped(N, s, r));
        }
        End(N, s, true);
        return (v, 0);
    }

    // Get returns the value, computing it if what it read changed, and
    // subscribes the memo or effect running to it. Read there while the memo
    // is not ready or failed, as one that read an Async before its value, it
    // stops what reads it, which waits or fails with it.
    public T Get()
    {
        // Up to date first, so that the link records the version read.
        if ((N.Flags & NodeFlags.Dirty) != 0 || N.Checked != Rt.Epoch)
        {
            RefreshRead(N);
        }
        Track(N);
        if ((N.Status & (NodeStatus.NotReady | NodeStatus.Errored)) != 0)
        {
            ThrowStatus(N);
        }
        return _value;
    }

    // Peek returns the value, computing it if needed, without subscribing.
    public T Peek()
    {
        Refresh(N);
        return _value;
    }

    // Set gives the memo the value v until what it read changes, when it
    // computes again: a value derived from others that the user may edit, as
    // the text of a field seeded from a document, or a selection that a new
    // list resets. Its readers follow v, unless equal says it is the value.
    public void Set(T v)
    {
        if (InOwned()) CheckWrite(N);
        // Made at least once, so that it follows its sources; a computation
        // that throws follows what it read up to there, and v stands.
        RefreshQuiet(N);
        bool had = (N.Status & (NodeStatus.NotReady | NodeStatus.Errored)) != 0;
        if (!had && Equal != null && Equal(_value, v)) return;
        _value = v;
        if ((N.Flags & NodeFlags.Disposed) != 0) return;
        if (had) SetStatus(N, 0, null);
        N.Flags &= ~NodeFlags.Dirty;
        N.Version++;
        Rt.Epoch++;
        N.Checked = Rt.Epoch;
        for (Link? l = N.Subs; l != null; l = l.NextSub)
        {
            Mark(l.Obs!);
        }
        if (Rt.Batch == 0 && Rt.Computing == 0 && !Rt.Flushing) FlushAll();
    }

    // Any returns the value as an any, tracked as Get is.
    public object? Any() => Get();

    // Format formats the value, read as Get reads it. Go formats through
    // fmt.Formatter; here the value is shown as ToString.
    public override string ToString() => Get()?.ToString() ?? "";
}

public static partial class Reactive
{
    // NewSignal returns a signal holding v. A write of an equal value (==)
    // wakes nothing.
    public static Signal<T> NewSignal<T>(T v) =>
        new(new GNode(NodeKind.Signal), v, static (a, b) => EqualityComparer<T>.Default.Equals(a, b));

    // NewSignalFunc returns a signal holding v, whose writes wake nothing when
    // equal says the values are equal. With a null equal every write wakes what
    // reads it, as for slices and maps changed in place.
    public static Signal<T> NewSignalFunc<T>(T v, Func<T, T, bool>? equal) =>
        new(new GNode(NodeKind.Signal), v, equal);

    // NewMemo returns a memo of fn, belonging to the current owner.
    public static Memo<T> NewMemo<T>(Func<T> fn) =>
        new(fn, static (a, b) => EqualityComparer<T>.Default.Equals(a, b));

    // NewMemoFunc returns a memo of fn whose value counts as unchanged when
    // equal says so; with a null equal, every computation changes it.
    public static Memo<T> NewMemoFunc<T>(Func<T> fn, Func<T, T, bool>? equal) =>
        new(fn, equal);
}

public static partial class Reactive
{
    // Stopped ends a run of memo n that stopped short with r, as TrackedGet
    // caught it: a status it read is the memo's (Rt.Caught holds the error),
    // anything else goes on.
    internal static NodeStatus Stopped(GNode n, Saved s, Exception r)
    {
        End(n, s, false);
        NodeStatus st;
        switch (r)
        {
        case NotReadyPanic:
            st = NodeStatus.NotReady;
            break;
        case AsyncError p:
            st = NodeStatus.Errored;
            Rt.Caught = p;
            break;
        default:
            ExceptionDispatchInfo.Throw(r);
            return 0;
        }
        if ((n.Flags & NodeFlags.Queued) == 0) n.Flags &= ~NodeFlags.Dirty;
        return st;
    }

    // SetStatus gives n, a memo, status st (NotReady, Errored with err, or
    // none), and reports whether that changed it.
    internal static bool SetStatus(GNode n, NodeStatus st, AsyncError? err)
    {
        var was = n.Status & (NodeStatus.NotReady | NodeStatus.Errored);
        n.Status = (n.Status & ~(NodeStatus.NotReady | NodeStatus.Errored)) | st;
        if (st == NodeStatus.Errored)
        {
            if (was == NodeStatus.Errored && ReferenceEquals(Rt.ErrOf(n), err)) return false;
            Rt.SetErr(n, err!);
            return true;
        }
        if (was == NodeStatus.Errored) Rt.DeleteErr(n);
        return was != st;
    }

    // RefreshRead refreshes memo n for a read, which follows n even when its
    // computation throws: what read it then runs again as n changes, once it
    // computes without panicking.
    internal static void RefreshRead(GNode n)
    {
        bool ok = false;
        try
        {
            Refresh(n);
            ok = true;
        }
        finally
        {
            if (!ok) Track(n);
        }
    }

    // RefreshQuiet refreshes memo n, and reports whether its computation ran
    // through: a panic of it stops there.
    internal static bool RefreshQuiet(GNode n)
    {
        try
        {
            Refresh(n);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
