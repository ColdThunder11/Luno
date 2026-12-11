// Ported from MyGo (MIT), internal/reactive/effect.go.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// Effect runs a function now and again whenever what it read changes, for
// as long as its owner lasts. What it makes while it runs, and the
// cleanups it registers, go before it runs again.
public sealed class Effect : IComputer
{
    internal readonly GNode N = new(NodeKind.Effect);
    internal readonly Action Fn;

    internal Effect(Action fn)
    {
        Fn = fn;
        N.Self = this;
    }

    bool IComputer.Compute() => Compute();

    // Go defers catch first, so that it recovers once the run has ended;
    // here the run's own try/finally ends it, and the outer catch then
    // takes a throw.
    internal bool Compute()
    {
        try
        {
            Rt.Stats.Effects++;
            if (N.Inner != null) N.Inner.DisposeOwned();
            var s = Begin(N);
            bool ok = false;
            try
            {
                Fn();
                ok = true;
            }
            finally
            {
                End(N, s, ok);
                if (ok && (N.Status & Unsettled) != 0) Settled(N);
            }
            return true;
        }
        catch (Exception r)
        {
            Catch(N, r);
            return true;
        }
    }

    // Static reports whether the effect's last run ran through having read
    // nothing tracked: nothing will run it again, as Watch<T>.Static.
    public bool Static() => StaticDep(N);

    // Dispose stops the effect and disposes what it made.
    public void Dispose() => DisposeNode(N);
}

// Binding is an effect that writes one value where it changes: one
// property of one node. It reads tracked, and writes untracked.
public sealed class Binding<T> : IComputer
{
    internal readonly GNode N = new(NodeKind.Effect);
    internal readonly Func<T> Read;
    internal readonly Action<T> Write;
    internal T Last = default!;
    internal bool Wrote;

    internal Binding(Func<T> read, Action<T> write)
    {
        Read = read;
        Write = write;
        N.Self = this;
    }

    bool IComputer.Compute() => Compute();

    internal bool Compute()
    {
        try
        {
            Rt.Stats.Effects++;
            if (N.Inner != null) N.Inner.DisposeOwned();
            var v = TrackedRead();
            if (N.Status != 0) return RanThrough(v);
            if ((N.Flags & NodeFlags.Disposed) != 0 || (Wrote && Eq(Last, v))) return true;
            Wrote = true;
            Last = v;
            Untracked(Write, v);
            return true;
        }
        catch (Exception r)
        {
            Catch(N, r);
            return true;
        }
    }

    // RanThrough ends a run of a binding that waited or failed before: off
    // the path of one that never does. One that failed writes again, as what
    // it wrote may be what failed.
    private bool RanThrough(T v)
    {
        if ((N.Flags & NodeFlags.Disposed) != 0) return true;
        if (!Wrote || !Eq(Last, v) || (N.Status & NodeStatus.Failed) != 0)
        {
            Wrote = true;
            Last = v;
            Untracked(Write, v);
        }
        Settled(N);
        return true;
    }

    // TrackedRead reads, tracked. Go names it get.
    private T TrackedRead()
    {
        var s = Begin(N);
        bool ok = false;
        try
        {
            var v = Read();
            ok = true;
            return v;
        }
        finally
        {
            End(N, s, ok);
        }
    }

    // Dispose stops the binding.
    public void Dispose() => DisposeNode(N);
}

public static partial class Reactive
{
    // NewEffect runs fn and returns the effect that runs it again when what
    // it read changes. It belongs to the current owner; made with a disposed
    // owner, it does not run.
    public static Effect NewEffect(Action fn)
    {
        var e = new Effect(fn);
        if (Adopt(e.N)) e.Compute();
        return e;
    }

    // NewPreEffect is NewEffect for an effect that runs before every other in
    // a flush, as a selector's, whose readers must see what it sets.
    internal static Effect NewPreEffect(Action fn)
    {
        var e = new Effect(fn);
        if (Adopt(e.N))
        {
            e.N.Depth = -1;
            e.Compute();
        }
        return e;
    }

    // Bind runs read now and whenever what it reads changes, and calls write
    // with its value when that value differs from the last one written. A
    // binding of a constant is better not made at all.
    public static Binding<T> Bind<T>(Func<T> read, Action<T> write)
    {
        var b = new Binding<T>(read, write);
        if (Adopt(b.N)) b.Compute();
        return b;
    }

    // Catch takes a panic of n's run. A read not ready holds n: it waits,
    // clean, for what it read to change, and its loading boundary knows. A
    // failure, of its own or of a source it read, goes to its error boundary,
    // and goes on when there is none. Go defers it, so that it runs once the
    // run has ended; the callers end their run before calling.
    internal static void Catch(GNode n, Exception r)
    {
        switch (r)
        {
        case NotReadyPanic:
            if ((n.Flags & NodeFlags.Queued) == 0) n.Flags &= ~NodeFlags.Dirty;
            Hold(n);
            return;
        case AsyncError p:
            if ((n.Flags & NodeFlags.Queued) == 0) n.Flags &= ~NodeFlags.Dirty;
            if (!Fail(n, p)) ExceptionDispatchInfo.Throw(p.Err);
            return;
        }
        if (!Fail(n, r)) ExceptionDispatchInfo.Throw(r);
    }

    // StaticDep is Go's static: it reports whether n, a memo or effect that
    // ran, depends on nothing: not disposed, not waiting or failed, and no
    // sources.
    internal static bool StaticDep(GNode n) =>
        n.Deps == null && (n.Flags & (NodeFlags.Disposed | NodeFlags.Dirty)) == 0
        && (n.Status & Unsettled) == 0 && n.Run != 0;

    // Untracked calls write(v) without tracking what it reads, as the apply
    // half of an effect, which may write.
    internal static void Untracked<T>(Action<T> write, T v)
    {
        var prevObs = Rt.Observer;
        var prevUntracked = Rt.Untracked;
        var prevOwned = Rt.Owned;
        Rt.Observer = null;
        Rt.Untracked = true;
        Rt.Owned = false;
        try
        {
            write(v);
        }
        finally
        {
            Rt.Observer = prevObs;
            Rt.Untracked = prevUntracked;
            Rt.Owned = prevOwned;
        }
    }
}
