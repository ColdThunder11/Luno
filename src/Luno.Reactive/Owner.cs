// Ported from MyGo (MIT), internal/reactive/owner.go.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// Owner is what memos, effects and other owners belong to: a component, a
// branch of a Show, a row of a For. Disposing it disposes what it owns,
// innermost and last made first, and runs its cleanups.
public sealed class Owner
{
    internal Owner? Parent;
    internal int Depth;
    // Up is the owner it was made under, which errors go up to; Bound,
    // if set, takes the failures and waits of what it owns
    // (SetBoundary).
    internal Owner? Up;
    internal Boundary? Bound;

    internal readonly List<OwnedThing> Owned = [];
    internal List<Action?>? Cleanups = [];
    // Dead counts what it owns that went on its own, which Owned still
    // holds until it is compacted.
    internal int Dead;
    internal bool Disposed;
    internal bool Disposing;

    // Own makes t belong to p. Go names it own.
    internal void Own(OwnedThing t)
    {
        if (Dead > 16 && Dead * 2 > Owned.Count)
        {
            // More gone than not: drop them, so that a long-lived owner of
            // short-lived things does not hold them all.
            int live = 0;
            for (int i = 0; i < Owned.Count; i++)
            {
                if (!Owned[i].Gone()) Owned[live++] = Owned[i];
            }
            if (live < Owned.Count) Owned.RemoveRange(live, Owned.Count - live);
            Dead = 0;
        }
        Owned.Add(t);
    }

    // OnError has o take the panics of the memos and effects it owns, and of
    // what they own in turn, with fn, rather than letting them unwind: an
    // error boundary shows a fallback in place of what failed. The innermost
    // owner with a handler takes a panic; one no owner takes goes on. fn runs
    // untracked, outside the computation that failed, which stays as it was
    // and runs again when what it read changes. It is SetBoundary with Fail
    // alone.
    public void OnError(Action<object?> fn) =>
        Bound = new Boundary { Fail = (_, err) => fn(err) };

    // SetBoundary has o take the failures and waits of what it owns with b's
    // hooks.
    public void SetBoundary(Boundary b) => Bound = b;

    // Throw gives err to the innermost owner from o up that takes errors
    // (OnError), as a panic of a memo or effect o owns, and throws with it
    // when none does: for a panic caught elsewhere, as in the body of a
    // component, that belongs to o's error boundary.
    public void Throw(object? err)
    {
        if (!HandleError(this, default, err))
        {
            throw err is Exception e ? e : new Exception(err?.ToString() ?? "");
        }
    }

    // Run runs fn with o as the current owner, and without tracking: what fn
    // makes belongs to o, and what it reads subscribes nothing. What fn makes
    // with a disposed o is disposed at once. fn is a component's body, even
    // made by a watch's apply or in Untrack: a read there is reported
    // (UntrackedRead), as it would never update.
    public void Run(Action fn)
    {
        var prevObs = Rt.Observer;
        var prevOwner = Rt.Owner;
        var prevNode = Rt.OwnerNode;
        var prevUntracked = Rt.Untracked;
        var prevOwned = Rt.Owned;
        Rt.Observer = null;
        Rt.Owner = this;
        Rt.OwnerNode = null;
        Rt.Untracked = false;
        Rt.Owned = true;
        try
        {
            var x = Rt.Out;
            if (x == null)
            {
                fn();
                return;
            }
            var outer = BeginBody();
            bool ok = false;
            try
            {
                fn();
                ok = true;
                EndBody(this, outer);
            }
            finally
            {
                if (!ok) OutBody = outer;
            }
        }
        finally
        {
            Rt.Observer = prevObs;
            Rt.Owner = prevOwner;
            Rt.OwnerNode = prevNode;
            Rt.Untracked = prevUntracked;
            Rt.Owned = prevOwned;
        }
    }

    // Within runs fn with o as the current owner, tracked as the code around
    // it is: what fn makes belongs to o, and what it reads subscribes the
    // memo or effect running. It is for an effect that makes what lasts past
    // its next run, as ui.Dynamic keeps what it showed until a run makes the
    // next.
    public void Within(Action fn)
    {
        var prev = Rt.Owner;
        Rt.Owner = this;
        try
        {
            fn();
        }
        finally
        {
            Rt.Owner = prev;
        }
    }

    // Dispose disposes what o owns and runs its cleanups. It is safe to call
    // more than once. A cleanup that panics, of o or of what it owns, keeps
    // nothing else from going: the first panic goes on once all has.
    public void Dispose()
    {
        if (Disposed) return;
        try
        {
            DisposeOwned();
        }
        finally
        {
            Disposed = true;
            var p = Parent;
            if (p != null && !p.Disposing) p.Dead++;
        }
    }

    // DisposeOwned disposes what o owns and runs its cleanups, keeping o.
    // They run untracked, belonging to no owner, whatever runs as o goes. A
    // cleanup that panics does not keep the others from running, nor what o
    // owns from going; the first panic goes on once they have.
    internal void DisposeOwned()
    {
        if (Owned.Count == 0 && (Cleanups?.Count ?? 0) == 0) return;
        Disposing = true;
        var prevObs = Rt.Observer;
        var prevOwner = Rt.Owner;
        var prevNode = Rt.OwnerNode;
        var prevUntracked = Rt.Untracked;
        var prevOwned = Rt.Owned;
        Rt.Observer = null;
        Rt.Owner = null;
        Rt.OwnerNode = null;
        Rt.Untracked = true;
        Rt.Owned = false;
        Exception? first = null;
        try
        {
            int count = Owned.Count;
            for (int i = count - 1; i >= 0; i--) Owned[i].Dispose(ref first);
            Owned.Clear();
            Dead = 0;
            if (Cleanups is { Count: > 0 } cleanups)
            {
                // Kept apart while they run, so that a cleanup that
                // registers one adds to a list of its own; the old list is
                // taken back when none was added, as Go reuses its slice.
                Cleanups = null;
                for (int i = cleanups.Count - 1; i >= 0; i--) RunCleanup(cleanups[i]!, ref first);
                cleanups.Clear();
                if (Cleanups == null) Cleanups = cleanups;
            }
        }
        finally
        {
            Disposing = false;
            Rt.Observer = prevObs;
            Rt.Owner = prevOwner;
            Rt.OwnerNode = prevNode;
            Rt.Untracked = prevUntracked;
            Rt.Owned = prevOwned;
        }
        if (first != null) ExceptionDispatchInfo.Throw(first);
    }
}

// OwnedThing is a memo or effect, or an owner made with NewOwner. Go names
// it ownedThing.
internal struct OwnedThing
{
    public GNode? N;
    public Owner? Owner;

    internal bool Gone() =>
        Owner != null ? Owner.Disposed : (N!.Flags & NodeFlags.Disposed) != 0;

    // Dispose disposes t, keeping in first the first panic of a cleanup.
    internal void Dispose(ref Exception? first)
    {
        try
        {
            if (Owner != null) Owner.Dispose();
            else DisposeNode(N!);
        }
        catch (Exception r)
        {
            if (first == null) first = r;
        }
    }
}

// Boundary is what an owner does with the failures and the waits of the
// memos and effects it owns, and of what they own in turn: an error
// boundary takes Fail and Recover, a loading boundary Wait and Ready.
// The innermost owner with a hook takes what it is for. The hooks run
// untracked, outside the computation they are about; a boundary changes
// what it shows through a signal of its own (Signal<T>.OwnedWrite), which a
// watch outside it follows.
public sealed class Boundary
{
    // Fail takes what a computation n under the owner threw with: an
    // AsyncError when it read a source that failed. n is the zero Node
    // for an error thrown at the owner (Throw). A failure no owner takes
    // goes on as a throw.
    public Action<Node, object?>? Fail;
    // Recover says that n, which failed, ran through, or went.
    public Action<Node>? Recover;
    // Wait says that n, an effect, a binding or a watch, read a value not
    // ready and holds, applying nothing until it lands.
    public Action<Node>? Wait;
    // Ready says that n, which waited, ran through, failed, or went.
    public Action<Node>? Ready;
}

// Body is what EnterBody puts aside, for ExitBody: Counted says it
// began counting the body's reads of the outside value, Outer what
// counted before.
public struct Body
{
    internal bool Untracked, Owned, Counted;
    internal BodyReads Outer;
}

public static partial class Reactive
{
    // CurrentOwner returns what new memos, effects and owners belong to:
    // the current owner, or that of the memo or effect running, made now.
    // Go names it currentOwner; CurrentOwner returns the same.
    public static Owner? CurrentOwner()
    {
        if (Rt.Owner != null) return Rt.Owner;
        var n = Rt.OwnerNode;
        if (n == null) return null;
        if (n.Inner == null)
        {
            n.Inner = new Owner { Depth = n.Depth, Up = n.Owner, Disposed = (n.Flags & NodeFlags.Disposed) != 0 };
        }
        Rt.Owner = n.Inner;
        return n.Inner;
    }

    // NewOwner returns an owner belonging to the current one, or a root when
    // there is none.
    public static Owner NewOwner()
    {
        var o = new Owner();
        var p = CurrentOwner();
        if (p != null)
        {
            o.Parent = p;
            o.Up = p;
            o.Depth = p.Depth + 1;
            if (p.Disposed)
            {
                o.Disposed = true;
                return o;
            }
            p.Own(new OwnedThing { Owner = o });
        }
        return o;
    }

    // NewRoot returns an owner belonging to none: its maker disposes it.
    public static Owner NewRoot()
    {
        var o = new Owner();
        var p = CurrentOwner();
        if (p != null)
        {
            o.Up = p;
            o.Depth = p.Depth + 1;
        }
        return o;
    }

    // NewDetached returns an owner made under none, whatever runs as it is
    // made: a window's, whose life is its own. Its maker disposes it; what
    // it makes looks up no boundary outside it, and Root stops at it.
    public static Owner NewDetached() => new();

    // Node is a memo or an effect as a boundary knows it: comparable, to keep
    // in a set.
    public readonly record struct Node
    {
        internal readonly GNode? N;

        internal Node(GNode n) { N = n; }

        // Retry runs n again, and has the sources it read that failed (a
        // memo, an Async) ask again: an error boundary's reset. An Async asks
        // with the same key.
        public void Retry() => Reactive.Retry(this);
    }

    // Retry runs nodes again, as Node.Retry does each, in one batch: a source
    // that several of them read, or that one reads through several memos,
    // asks again once, and each node runs once, after all asked. The batch
    // runs in place, as a closure here would be written on the caller's
    // behalf in Go.
    public static void Retry(params ReadOnlySpan<Node> nodes)
    {
        var seen = new Dictionary<GNode, bool>();
        Rt.Batch++;
        try
        {
            foreach (var n in nodes)
            {
                if (n.N == null || (n.N.Flags & NodeFlags.Disposed) != 0 || seen.ContainsKey(n.N)) continue;
                seen[n.N] = true;
                RetrySources(n.N, seen);
                n.N.Flags |= NodeFlags.Dirty;
                switch (n.N.Kind)
                {
                case NodeKind.Effect:
                    Enqueue(n.N);
                    break;
                case NodeKind.Memo:
                    if (n.N.Subs != null && (n.N.Flags & NodeFlags.Queued) == 0)
                    {
                        n.N.QueuedVersion = n.N.Version;
                        Enqueue(n.N);
                    }
                    break;
                }
            }
        }
        finally
        {
            Rt.Batch--;
            if (Rt.Batch == 0 && Rt.Computing == 0) FlushAll();
        }
    }

    // RetrySources has the failed sources of n ask again, each once (seen):
    // memos compute when read next, an Async fetches again.
    internal static void RetrySources(GNode n, Dictionary<GNode, bool> seen)
    {
        for (Link? l = n.Deps; l != null; l = l.NextDep)
        {
            var src = l.Src!;
            if ((src.Status & NodeStatus.Errored) == 0 || seen.ContainsKey(src)) continue;
            seen[src] = true;
            switch (src.Kind)
            {
            case NodeKind.Async:
                ((IAsyncNode)src.Self!).Retry();
                break;
            case NodeKind.Memo:
                RetrySources(src, seen);
                src.Flags |= NodeFlags.Dirty;
                break;
            }
        }
    }

    // HandleError gives err to the innermost owner from o up that takes
    // errors, and reports whether one did. A failure under a boundary that is
    // going goes with what failed, untold.
    internal static bool HandleError(Owner? o, Node n, object? err)
    {
        for (; o != null; o = o.Up)
        {
            var b = o.Bound;
            if (b != null && b.Fail != null)
            {
                if (o.Disposed || o.Disposing) return true;
                var fn = b.Fail;
                Untrack(() => fn(n, err));
                return true;
            }
        }
        return false;
    }

    // BoundaryOf returns the innermost owner from o up with a loading
    // boundary's hooks (Wait) or an error boundary's, null when none or when
    // it is disposed or going. Go names it boundaryOf.
    internal static Owner? BoundaryOf(Owner? o, bool wait)
    {
        for (; o != null; o = o.Up)
        {
            var b = o.Bound;
            if (b != null && (wait ? b.Wait != null : b.Fail != null))
            {
                if (o.Disposed || o.Disposing) return null;
                return o;
            }
        }
        return null;
    }

    // A computation (an effect, a binding, a watch, a memo the flush ran) is
    // in one of three states, which its boundaries follow: ran through (no
    // status), waiting for a value not ready (Held, effects only), or failed
    // (Failed). Every run ends in one of them, as Solid 2's computations end
    // ready, pending or errored: Hold, Fail and Settled move it, telling the
    // error boundary as it enters and leaves failed. Apart, Blocking says its
    // loading boundary was told it waits (Boundary.Wait): while it is Held,
    // and while it failed into an error boundary outside the loading one,
    // which shows nothing of the loading boundary's content (Solid 2's
    // loading boundary behind an error fallback has not shown its content).

    // Hold marks n, which read a value not ready, as waiting: a failure it
    // had is over, and its loading boundary waits for it.
    internal static void Hold(GNode n)
    {
        if ((n.Status & NodeStatus.Failed) != 0) Recovered(n);
        n.Status |= NodeStatus.Held;
        Block(n);
    }

    // Fail gives a panic of n's run to its error boundary, and reports
    // whether one took it. n waits no more, an error being an answer, unless
    // the error boundary is outside its loading boundary, which then still
    // waits for n to run through.
    internal static bool Fail(GNode n, object? err)
    {
        Owner? load = null;
        for (var o = n.Owner; o != null; o = o.Up)
        {
            var b = o.Bound;
            if (b == null) continue;
            if (b.Wait != null && load == null) load = o;
            if (b.Fail == null) continue;
            n.Status &= ~NodeStatus.Held;
            n.Status |= NodeStatus.Failed;
            if (load != null && load != o) Block(n);
            else Unblock(n);
            return HandleError(o, new Node(n), err);
        }
        return false;
    }

    // Settled says that n, which waited or failed, ran through, or went.
    // Go names it settled.
    internal static void Settled(GNode n)
    {
        n.Status &= ~NodeStatus.Held;
        if ((n.Status & NodeStatus.Failed) != 0) Recovered(n);
        Unblock(n);
    }

    // Recovered says that n failed no more. Go names it recovered.
    internal static void Recovered(GNode n)
    {
        n.Status &= ~NodeStatus.Failed;
        var o = BoundaryOf(n.Owner, false);
        if (o != null && o.Bound!.Recover != null)
        {
            var fn = o.Bound.Recover;
            Untrack(() => fn(new Node(n)));
        }
    }

    // Block tells n's loading boundary that it waits for n.
    internal static void Block(GNode n)
    {
        if ((n.Status & NodeStatus.Blocking) != 0) return;
        n.Status |= NodeStatus.Blocking;
        var o = BoundaryOf(n.Owner, true);
        if (o != null)
        {
            var fn = o.Bound!.Wait!;
            Untrack(() => fn(new Node(n)));
        }
    }

    // Unblock tells n's loading boundary that it waits for n no more.
    internal static void Unblock(GNode n)
    {
        if ((n.Status & NodeStatus.Blocking) == 0) return;
        n.Status &= ~NodeStatus.Blocking;
        var o = BoundaryOf(n.Owner, true);
        if (o != null && o.Bound!.Ready != null)
        {
            var fn = o.Bound.Ready;
            Untrack(() => fn(new Node(n)));
        }
    }

    // BeginBody begins counting the reads of the outside value of a
    // component's body, and returns what counted the body around it. Go
    // names it beginBody.
    internal static BodyReads BeginBody()
    {
        var outer = OutBody;
        OutBody = new BodyReads { On = true, Start = Rt.OutReads.Read(), Mark = MarkOutside() };
        return outer;
    }

    // EndBody ends the body that began counting its reads with BeginBody,
    // which made what it made in o: where it read the outside value more
    // than it bound (BindOutside), the outside value hears of it. Go names
    // it endBody.
    internal static void EndBody(Owner? o, BodyReads outer)
    {
        var b = OutBody;
        OutBody = outer;
        if (OwnOutside(b.Mark) > b.Bound && Rt.Out != null && Rt.Out.Body != null && o != null)
        {
            Rt.Out.Body(o);
        }
    }

    // OwnerNow returns what what is made now belongs to, without making the
    // owner of the memo or effect running, null for none. Go names it
    // ownerNow.
    internal static Owner? OwnerNow()
    {
        if (Rt.Owner != null) return Rt.Owner;
        var n = Rt.OwnerNode;
        if (n != null)
        {
            if (n.Inner != null) return n.Inner;
            return n.Owner;
        }
        return null;
    }

    // EnterBody marks what runs from now as a component's body, which makes
    // elements once: a read there is reported (UntrackedRead) even where
    // Untrack or a watch's apply runs it, as a Show's branch is made, and so
    // is a write (WriteInOwnedScope). It returns what ExitBody puts back.
    //
    // A body that runs in no other, nor in a memo or effect, as a Show's
    // branch made as its condition changes, counts its reads of the outside
    // value as Owner.Run's does.
    public static Body EnterBody()
    {
        var prev = new Body { Untracked = Rt.Untracked, Owned = Rt.Owned };
        Rt.Untracked = false;
        Rt.Owned = true;
        if (Rt.Out != null && !OutBody.On && Rt.Observer == null)
        {
            prev.Counted = true;
            prev.Outer = BeginBody();
        }
        return prev;
    }

    // ExitBody ends what EnterBody began.
    public static void ExitBody(Body prev)
    {
        Rt.Untracked = prev.Untracked;
        Rt.Owned = prev.Owned;
        if (prev.Counted) EndBody(OwnerNow(), prev.Outer);
    }

    // RunCleanup runs fn, keeping in first the first panic. Go names it
    // runCleanup.
    internal static void RunCleanup(Action fn, ref Exception? first)
    {
        try
        {
            fn();
        }
        catch (Exception r)
        {
            if (first == null) first = r;
        }
    }

    // Adopt makes n, a memo or effect, belong to the current owner, and
    // reports false when that owner is disposed: n is then disposed at once,
    // and does not run. Go names it adopt.
    internal static bool Adopt(GNode n)
    {
        var p = CurrentOwner();
        if (p == null) return true;
        n.Owner = p;
        n.Depth = p.Depth + 1;
        if (p.Disposed)
        {
            n.Flags |= NodeFlags.Disposed;
            return false;
        }
        p.Own(new OwnedThing { N = n });
        return true;
    }

    // DisposeNode disposes a memo or effect. Go names it disposeNode.
    internal static void DisposeNode(GNode n)
    {
        if ((n.Flags & NodeFlags.Disposed) != 0) return;
        n.Flags |= NodeFlags.Disposed;
        n.Flags &= ~NodeFlags.Dirty;
        if ((n.Flags & NodeFlags.Running) == 0) UnlinkDeps(n);
        if ((n.Status & Unsettled) != 0)
        {
            // Its boundaries wait for it no more.
            Settled(n);
        }
        if ((n.Status & NodeStatus.Errored) != 0) Rt.DeleteErr(n);
        var p = n.Owner;
        if (p != null && !p.Disposing) p.Dead++;
        // What it made while running goes with it.
        if (n.Inner != null) n.Inner.Dispose();
    }

    // OnCleanup runs fn when the current owner is disposed, or before the
    // effect or memo it is part of runs again.
    public static void OnCleanup(Action fn)
    {
        var o = CurrentOwner();
        if (o != null) (o.Cleanups ??= []).Add(fn);
    }
}
