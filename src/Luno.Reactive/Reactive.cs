// Ported from MyGo (MIT), internal/reactive/reactive.go.
//
// Package reactive is the signal graph under package ui: signals hold
// state, memos derive values from them, and effects run when what they
// read changes. It is fine-grained, as Solid and Leptos are: a write runs
// exactly the effects that read what changed, after the memos between them
// have been brought up to date, and each at most once per flush.
//
// A write marks the direct readers of a signal dirty and queues them. The
// flush takes the queue in order of depth in the tree of owners, an
// owner's effects before what they own, which they may dispose of. A memo
// read by others is queued too: when its turn comes it computes, and only
// if its value changed are its readers marked, so that a memo whose value
// did not change stops the change there, however many read it. A memo
// that nothing reads is lazy: it computes when read. Each link from a
// reader to a source records the version of the source it saw, and a
// counter of writes (epoch) tells a memo read again whether anything
// could have changed since it last made sure. Links are reused in order
// when a reader runs again and reads the same sources, so a steady graph
// allocates nothing.
//
// A value can also be not ready, or failed: an Async before its first
// value lands, or after its source failed. Reading it in a memo or effect
// throws with that status, which the graph recovers: a memo that read it
// takes its status, which its readers read in turn, and an effect, a
// binding or a watch holds, applying nothing, until what it read lands,
// telling the boundary above it (Owner.SetBoundary) that it waits or
// failed, and again once it ran through. Only reads in a computation see
// a status; elsewhere a read gives the value as it stands.
//
// Everything runs on one thread, the UI's: the graph is not safe for
// concurrent use. ui posts writes from other threads to it.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Luno.Reactive.Tests")]

namespace Luno.Reactive;

// Flags of a node.
[Flags]
internal enum NodeFlags : byte
{
    // Dirty says a source the node read has changed, or that a memo has
    // not computed since its computation stopped short.
    Dirty = 1 << 0,
    // Queued says the node waits in the flush's queue.
    Queued = 1 << 1,
    // Running says the node is computing, to catch cycles.
    Running = 1 << 2,
    // Disposed says the node is gone: nothing marks, runs or links it.
    Disposed = 1 << 3,
}

// NodeStatus is the state of a node's value, and of its runs, that reads
// and boundaries see.
[Flags]
internal enum NodeStatus : byte
{
    // NotReady says a source or memo has no value yet: an Async before
    // its first lands, or a memo that read one.
    NotReady = 1 << 0,
    // Errored says a source or memo holds an error (Rt.Errs) in place of
    // a value: an Async that failed, or a memo that read one.
    Errored = 1 << 1,
    // Held says an effect, binding or watch stopped at a read not ready,
    // and waits for it, applying nothing (its Loading knows).
    Held = 1 << 2,
    // Failed says a computation's last run panicked into an error
    // boundary, which waits for it to run through.
    Failed = 1 << 3,
    // Writable says a signal may be written in an owned scope
    // (Signal<T>.OwnedWrite).
    Writable = 1 << 4,
    // Blocking says a computation's loading boundary was told it waits
    // for it (see Hold).
    Blocking = 1 << 5,
}

// NodeKind tells what a node is.
internal enum NodeKind : byte
{
    Signal,
    Memo,
    Effect,
    // Async is an Async's value: a source whose Self is an
    // Async<T>.
    Async,
}

// Computer is a memo or an effect.
internal interface IComputer
{
    bool Compute();
}

// GNode is what every signal, memo and effect has: as a source, its version
// and subscribers; as a reader, its dependencies. Go names it node; Node is
// the boundary's view of one.
internal sealed class GNode
{
    public NodeKind Kind;
    public NodeFlags Flags;
    public NodeStatus Status;
    // Version changes whenever the value a source gives changes.
    public ulong Version;

    // Subs and SubsTail list the links of readers of the node.
    public Link? Subs, SubsTail;
    // Deps lists the links to the sources the node read in its last run,
    // in the order it read them; DepsTail is the last one it has read so
    // far in this run, while it runs.
    public Link? Deps, DepsTail;

    // Self computes a memo, reporting whether its value changed, or runs
    // an effect. Null for signals. An interface rather than a delegate
    // field, which would allocate.
    public IComputer? Self;
    // Owner is what a memo or effect belongs to; Depth is its depth in the
    // tree of owners, which orders a flush (-1 runs before all).
    public Owner? Owner;
    public int Depth;
    // Inner owns what a memo or effect makes while it runs, made as it
    // first makes something: most never do.
    public Owner? Inner;
    // Run identifies the node's current or last run, which the links it
    // read through record.
    public ulong Run;

    // NextQ links the queue the node waits in, and QueuedVersion is the
    // version a memo had as it was queued: its readers are told if it
    // differs when its turn comes.
    public GNode? NextQ;
    public ulong QueuedVersion;
    // Checked is the epoch a memo last made sure it was up to date at.
    public ulong Checked;
    // FlushID and Reruns count the runs of an effect in one flush, to
    // stop effects that keep waking each other.
    public uint FlushID;
    public uint Reruns;

    // Unwatched runs as the last reader of a signal stops reading it, as
    // a selector's entry then goes.
    public Action? Unwatched;

    public GNode(NodeKind kind) { Kind = kind; }
}

// Link is one edge from a reader to a source it read.
internal sealed class Link
{
    public GNode? Src, Obs;
    // Version is the version of Src that Obs last saw.
    public ulong Version;
    // Run is the run of Obs that last read Src through this link.
    public ulong Run;

    public Link? PrevSub, NextSub; // in Src.Subs
    public Link? NextDep;          // in Obs.Deps
}

// Runtime is the graph's state. There is one, used from the UI's
// thread. Go names it runtime.
internal sealed class Runtime
{
    public GNode? Observer; // the memo or effect running, which reads subscribe
    // Owner is what new memos, effects and owners belong to; OwnerNode,
    // when Owner is null, is the memo or effect running, whose own owner
    // is made as something belongs to it (CurrentOwner).
    public Owner? Owner;
    public GNode? OwnerNode;
    // Untracked is set by Untrack: reads there are meant to be untracked.
    public bool Untracked;
    // Owned is set while a component's body runs, and in Untrack inside
    // one or inside a computation: a write there is reported
    // (WriteInOwnedScope), as one is while a memo or the tracked half of
    // an effect runs (Observer set; see InOwned). A watch's apply, a
    // binding's write, a handler and a cleanup clear it.
    public bool Owned;

    public int Batch; // depth of Batch calls
    // Computing counts the memos and effects running, which writes do
    // not flush in the middle of: the last to end does.
    public int Computing;
    public bool Flushing;
    // After are what runs once the queue empties in the flush running
    // (AfterFlush).
    public readonly List<Action?> After = [];
    public ulong Runs; // a counter for Link.Run
    // Epoch counts writes, which memos read again check against.
    public ulong Epoch;
    public uint Flushes;

    // The queue: a list of nodes for each Depth+1, Low the lowest that
    // may hold one, Count how many wait.
    public GNode?[] Heads = [];
    public GNode?[] Tails = [];
    public int Low, Count;

    public Link? FreeLinks;
    public Stats Stats;
    // Errs are the errors of the nodes that hold one (Errored); Caught
    // is the one a memo's run stopped at last.
    public Dictionary<GNode, AsyncError>? Errs;
    public AsyncError? Caught;
    // Out is the value outside the graph it follows, if any (Outside),
    // OutReads the count of its reads, and OutTaken the reads runs took.
    // Before Outside runs, the reads count for nothing, as NoReads does.
    public OutsideValue? Out;
    public AtomicU64 OutReads = new();
    public ulong OutTaken;

    internal void SetErr(GNode n, AsyncError err)
    {
        Errs ??= new Dictionary<GNode, AsyncError>();
        Errs[n] = err;
    }

    internal void DeleteErr(GNode n) => Errs?.Remove(n);

    internal AsyncError? ErrOf(GNode n) =>
        Errs != null && Errs.TryGetValue(n, out var e) ? e : null;

    // NewLink returns a link, reusing a freed one when there is one.
    internal Link NewLink()
    {
        Stats.Links++;
        if (FreeLinks != null)
        {
            var l = FreeLinks;
            FreeLinks = l.NextDep;
            l.Src = null;
            l.Obs = null;
            l.Version = 0;
            l.Run = 0;
            l.PrevSub = null;
            l.NextSub = null;
            l.NextDep = null;
            return l;
        }
        return new Link();
    }

    // Unsubscribe takes l out of its source's subscribers and frees it.
    internal void Unsubscribe(Link l)
    {
        var src = l.Src!;
        if (l.PrevSub == null) src.Subs = l.NextSub;
        else l.PrevSub.NextSub = l.NextSub;
        if (l.NextSub == null) src.SubsTail = l.PrevSub;
        else l.NextSub.PrevSub = l.PrevSub;
        l.Src = null;
        l.Obs = null;
        l.Version = 0;
        l.Run = 0;
        l.PrevSub = null;
        l.NextSub = null;
        l.NextDep = FreeLinks;
        FreeLinks = l;
        if (src.Subs == null && src.Unwatched != null) src.Unwatched();
    }
}

// Saved is what a run of a node puts back as it ends.
internal struct Saved
{
    public GNode? Observer;
    public Owner? Owner;
    public GNode? OwnerNode;
    public OutsideMark Out;
}

// Stats counts the graph's work, for tests and budgets that count work
// instead of timing it.
public struct Stats
{
    // Effects is how many times effects ran, and Memos how many times
    // memos computed.
    public int Effects;
    public int Memos;
    // Links is how many links were made (reused ones are not counted).
    public int Links;
}

// BodyReads is what a component's body read of the outside value: where
// it began, of the reads (OutReads then, and its mark), and how many of
// its own reads it bound (BindOutside). On says a body counts its reads.
internal struct BodyReads
{
    public bool On;
    public ulong Start;
    public OutsideMark Mark;
    public ulong Bound;
}

/// <summary>The signal graph: see the package comment at the top of Reactive.cs.</summary>
public static partial class Reactive
{
    // Unsettled are the statuses of a computation that waited or failed,
    // which its boundaries are told the end of as it runs through.
    internal const NodeStatus Unsettled =
        NodeStatus.Held | NodeStatus.Failed | NodeStatus.Blocking;

    internal static readonly Runtime Rt = new();

    // OutBody is what the component's body running read of the outside
    // value, while the graph follows one (Outside): kept apart from Rt,
    // whose hot fields it would move nothing of, but would grow.
    internal static BodyReads OutBody;

    // ReadStats returns the counts so far.
    public static Stats ReadStats() => Rt.Stats;

    // UntrackedRead, when set, is called when a signal or memo is read with an
    // owner but outside any memo or effect: in a component's body, which runs
    // once, so the read will never update. Peek and Untrack read without
    // calling it. ui sets it in development builds and Tester.
    public static Action? UntrackedRead;

    // WriteInOwnedScope, when set, is called when a signal is written while a
    // component's body, a memo, an effect or the compute half of a watch or
    // binding runs: an owned scope, which should only read. Writes belong in
    // event handlers and in a watch's apply; Untrack does not make a write
    // there any less owned, as it changes what is tracked, not who runs. A
    // signal made for writes in such scopes says so (Signal<T>.OwnedWrite). ui
    // sets it in development builds and Tester.
    public static Action? WriteInOwnedScope;

    // InOwned reports whether what runs is an owned scope, where writes are
    // reported: a component's body, a memo or an effect's tracked half, and
    // Untrack inside them.
    internal static bool InOwned() => Rt.Owned || Rt.Observer != null;

    // CheckWrite reports a write of n in an owned scope, unless n allows it.
    internal static void CheckWrite(GNode n)
    {
        if ((n.Status & NodeStatus.Writable) == 0 && WriteInOwnedScope != null)
        {
            WriteInOwnedScope();
        }
    }

    // CheckWrite reports a write in an owned scope, as of a signal: for what
    // writes outside the graph's types, as ui.Refresh.
    public static void CheckWrite()
    {
        if (InOwned() && WriteInOwnedScope != null)
        {
            WriteInOwnedScope();
        }
    }

    // Tracking reports whether a memo or effect is running whose reads it
    // follows: a getter that reads a signal for them alone, and is read as a
    // snapshot elsewhere, reads it only then, which reports no untracked read.
    public static bool Tracking() => Rt.Observer != null;

    // Eq tells whether two values are equal: the BCL's default equality,
    // which takes Go's == place for its comparable types.
    internal static bool Eq<T>(T? a, T? b) => EqualityComparer<T>.Default.Equals(a, b);

    // Begin starts a run of obs: the reads that follow are tracked to it, and
    // what it makes belongs to it. Go names it begin.
    internal static Saved Begin(GNode obs)
    {
        var s = new Saved { Observer = Rt.Observer, Owner = Rt.Owner, OwnerNode = Rt.OwnerNode };
        if (Rt.Out != null) s.Out = MarkOutside();
        Rt.Observer = obs;
        Rt.Owner = obs.Inner;
        Rt.OwnerNode = obs;
        Rt.Runs++;
        obs.Run = Rt.Runs;
        obs.DepsTail = null;
        obs.Flags |= NodeFlags.Running;
        obs.Flags &= ~NodeFlags.Dirty;
        Rt.Computing++;
        return s;
    }

    // End finishes a run of obs: the dependencies it did not read again go,
    // whether it ran through or stopped short (ok false), as Solid's do: a run
    // that stopped at a read, not ready, failed or panicking, depends on what
    // it read up to there, and on nothing it did not reach. One that stopped
    // short stays dirty, to run again. Go names it end.
    internal static void End(GNode obs, Saved s, bool ok)
    {
        if (Rt.Out != null) Rt.Out.End(obs, s.Out);
        Link? stale;
        if (obs.DepsTail == null)
        {
            stale = obs.Deps;
            obs.Deps = null;
        }
        else
        {
            stale = obs.DepsTail.NextDep;
            obs.DepsTail.NextDep = null;
        }
        while (stale != null)
        {
            var next = stale.NextDep;
            Rt.Unsubscribe(stale);
            stale = next;
        }
        if (!ok && (obs.Flags & NodeFlags.Disposed) == 0) obs.Flags |= NodeFlags.Dirty;
        obs.DepsTail = null;
        obs.Flags &= ~NodeFlags.Running;
        Rt.Computing--;
        Rt.Observer = s.Observer;
        Rt.Owner = s.Owner;
        Rt.OwnerNode = s.OwnerNode;
        if ((obs.Flags & NodeFlags.Disposed) != 0)
        {
            // Disposed as it ran: what it read since holds it no longer.
            UnlinkDeps(obs);
        }
        if (Rt.Computing == 0 && Rt.Batch == 0 && !Rt.Flushing && Rt.Count > 0)
        {
            // Writes made while it ran, as an effect made at mount writes.
            FlushAll();
        }
    }

    // Track subscribes the running reader to src.
    internal static void Track(GNode? src)
    {
        var obs = Rt.Observer;
        if (obs == null)
        {
            if ((Rt.Owner != null || Rt.OwnerNode != null) && !Rt.Untracked && UntrackedRead != null)
            {
                UntrackedRead();
            }
            return;
        }
        if ((obs.Flags & NodeFlags.Disposed) != 0)
        {
            // Gone while it ran: what it reads after holds nothing.
            return;
        }
        // Read again in this run, right after: nothing to do.
        var t = obs.DepsTail;
        if (t != null && ReferenceEquals(t.Src, src)) return;
        // The link the last run made next is reused when it is to the same
        // source, which is the steady case.
        Link? next;
        if (obs.DepsTail == null) next = obs.Deps;
        else next = obs.DepsTail.NextDep;
        if (next != null && ReferenceEquals(next.Src, src))
        {
            next.Version = src!.Version;
            next.Run = obs.Run;
            obs.DepsTail = next;
            return;
        }
        // Read already in this run, but not right before.
        var tail = src!.SubsTail;
        if (tail != null && ReferenceEquals(tail.Obs, obs) && tail.Run == obs.Run) return;
        var l = Rt.NewLink();
        l.Src = src;
        l.Obs = obs;
        l.Version = src.Version;
        l.Run = obs.Run;
        l.NextDep = next;
        if (obs.DepsTail == null) obs.Deps = l;
        else obs.DepsTail.NextDep = l;
        obs.DepsTail = l;
        l.PrevSub = src.SubsTail;
        if (src.SubsTail == null) src.Subs = l;
        else src.SubsTail.NextSub = l;
        src.SubsTail = l;
    }

    // Enqueue puts n in the queue at its depth.
    internal static void Enqueue(GNode n)
    {
        if ((n.Flags & NodeFlags.Queued) != 0) return;
        n.Flags |= NodeFlags.Queued;
        int i = n.Depth + 1;
        if (i < 0) i = 0;
        if (Rt.Heads.Length <= i)
        {
            // The queue buckets are indexed by depth, so they stay raw
            // arrays, resized to the depth needed.
            int cap = Math.Max(Rt.Heads.Length * 2, i + 1);
            Array.Resize(ref Rt.Heads, cap);
            Array.Resize(ref Rt.Tails, cap);
        }
        n.NextQ = null;
        if (Rt.Tails[i] == null) Rt.Heads[i] = n;
        else Rt.Tails[i]!.NextQ = n;
        Rt.Tails[i] = n;
        if (i < Rt.Low || Rt.Count == 0) Rt.Low = i;
        Rt.Count++;
    }

    // Dequeue takes the first node of the lowest depth waiting.
    internal static GNode Dequeue()
    {
        while (Rt.Heads[Rt.Low] == null) Rt.Low++;
        var n = Rt.Heads[Rt.Low]!;
        Rt.Heads[Rt.Low] = n.NextQ;
        if (n.NextQ == null) Rt.Tails[Rt.Low] = null;
        n.NextQ = null;
        n.Flags &= ~NodeFlags.Queued;
        Rt.Count--;
        return n;
    }

    // Mark marks a reader of something that changed.
    internal static void Mark(GNode obs)
    {
        if ((obs.Flags & NodeFlags.Disposed) != 0) return;
        switch (obs.Kind)
        {
        case NodeKind.Effect:
            obs.Flags |= NodeFlags.Dirty;
            Enqueue(obs);
            break;
        case NodeKind.Memo:
            // A memo dirty already and not queued is lazy, or one whose
            // computation panicked in its turn (an error boundary took it):
            // with readers, its turn comes again, as an effect's would. A memo
            // that read a value not ready is clean, and computes again only
            // as here.
            obs.Flags |= NodeFlags.Dirty;
            if (obs.Subs != null && (obs.Flags & NodeFlags.Queued) == 0)
            {
                // Its turn computes it, and tells its readers only if its
                // value changed.
                obs.QueuedVersion = obs.Version;
                Enqueue(obs);
            }
            break;
        }
    }

    // Notify marks the readers of memo m that have not seen its value.
    internal static void Notify(GNode m)
    {
        for (Link? l = m.Subs; l != null; l = l.NextSub)
        {
            if (l.Version != m.Version) Mark(l.Obs!);
        }
    }

    // Refresh brings a memo up to date: it computes when a source of it
    // changed since it last did, and only then.
    internal static void Refresh(GNode m)
    {
        if ((m.Flags & NodeFlags.Disposed) != 0) return;
        if ((m.Flags & NodeFlags.Running) != 0)
        {
            throw new Exception("reactive: a memo reads itself");
        }
        if ((m.Flags & NodeFlags.Dirty) == 0)
        {
            if (m.Checked == Rt.Epoch) return;
            bool changed = false;
            for (Link? l = m.Deps; l != null; l = l.NextDep)
            {
                var src = l.Src!;
                if (src.Kind == NodeKind.Memo) Refresh(src);
                if (l.Version != src.Version)
                {
                    changed = true;
                    break;
                }
            }
            if (!changed)
            {
                m.Checked = Rt.Epoch;
                return;
            }
        }
        ulong old = m.Version;
        if (m.Self!.Compute()) m.Version++;
        m.Checked = Rt.Epoch;
        if (m.Version != old && m.Subs != null && (m.Flags & NodeFlags.Queued) == 0)
        {
            // Its readers that have not read it since learn of it in its
            // turn.
            m.QueuedVersion = old;
            Enqueue(m);
        }
    }

    // RefreshCaught refreshes a memo in its turn of a flush, giving a panic of
    // its computation to the owners that take errors (Owner.OnError), as an
    // effect's.
    internal static void RefreshCaught(GNode m)
    {
        try
        {
            Refresh(m);
        }
        catch (Exception r)
        {
            Catch(m, r);
        }
    }

    // Changed is called after a signal's value changed.
    internal static void Changed(GNode src)
    {
        src.Version++;
        Rt.Epoch++;
        for (Link? l = src.Subs; l != null; l = l.NextSub)
        {
            Mark(l.Obs!);
        }
        if (Rt.Batch == 0 && Rt.Computing == 0 && !Rt.Flushing) FlushAll();
    }

    // Batch runs fn and then the effects its writes woke, once each. Event
    // handlers batch already (Handle); it is for the graph's own writes of
    // several signals at once.
    public static void Batch(Action fn)
    {
        Rt.Batch++;
        try
        {
            fn();
        }
        finally
        {
            Rt.Batch--;
            if (Rt.Batch == 0 && Rt.Computing == 0) FlushAll();
        }
    }

    // Handle runs fn as an event handler: untracked, outside any owned scope,
    // so that it may write, and with its writes batched: what they woke runs
    // once, as fn returns, or at a Flush inside it.
    public static void Handle(Action fn)
    {
        var prevObs = Rt.Observer;
        var prevUntracked = Rt.Untracked;
        var prevOwned = Rt.Owned;
        Rt.Observer = null;
        Rt.Untracked = true;
        Rt.Owned = false;
        Rt.Batch++;
        try
        {
            fn();
        }
        finally
        {
            Rt.Observer = prevObs;
            Rt.Untracked = prevUntracked;
            Rt.Owned = prevOwned;
            Rt.Batch--;
            if (Rt.Batch == 0 && Rt.Computing == 0) FlushAll();
        }
    }

    // Flush runs now what the writes so far woke: inside a handler, which
    // otherwise runs it as it returns, it is how the handler sees the effects
    // and bindings of its writes applied. In a memo or an effect, or while a
    // flush runs, it does nothing: what waits runs once they end.
    public static void Flush()
    {
        if (Rt.Computing == 0 && !Rt.Flushing) FlushAll();
    }

    // MaxReruns bounds the runs of one effect in one flush: more are effects
    // that keep waking each other.
    internal const int MaxReruns = 10_000;

    // FlushAll is Go's flush: it runs what waits, owners before what they own,
    // until nothing does. A panic in an effect leaves what still waits
    // queued, for the next flush.
    internal static void FlushAll()
    {
        if (Rt.Flushing || Rt.Count == 0) return;
        Rt.Flushing = true;
        Rt.Flushes++;
        try
        {
            while (true)
            {
                Drain();
                if (Rt.After.Count == 0) return;
                // What waited for the queue to empty, which may wake more, and
                // add more after it. One that panics leaves the rest for the
                // next flush.
                for (int i = 0; i < Rt.After.Count; i++)
                {
                    var fn = Rt.After[i];
                    if (fn != null)
                    {
                        Rt.After[i] = null;
                        fn();
                    }
                }
                Rt.After.Clear();
            }
        }
        finally
        {
            Rt.Flushing = false;
        }
    }

    // Flushing reports whether a flush runs: what effects and bindings run
    // in it, which AfterFlush may then defer work to the end of.
    public static bool Flushing() => Rt.Flushing;

    // AfterFlush runs fn once the flush running has run all that waits, as
    // part of it: what the effects of a flush each change of something, done
    // once for all of them. Out of a flush, fn runs now.
    public static void AfterFlush(Action fn)
    {
        if (!Rt.Flushing)
        {
            fn();
            return;
        }
        Rt.After.Add(fn);
    }

    // Drain runs what waits in the queue, owners before what they own, until
    // nothing does.
    internal static void Drain()
    {
        while (Rt.Count > 0)
        {
            var n = Dequeue();
            if ((n.Flags & NodeFlags.Disposed) != 0) continue;
            switch (n.Kind)
            {
            case NodeKind.Memo:
                ulong before = n.QueuedVersion;
                RefreshCaught(n);
                if (n.Version != before) Notify(n);
                break;
            case NodeKind.Effect:
                if ((n.Flags & NodeFlags.Dirty) == 0) continue;
                if (n.FlushID != Rt.Flushes)
                {
                    n.FlushID = Rt.Flushes;
                    n.Reruns = 0;
                }
                n.Reruns++;
                if (n.Reruns > MaxReruns)
                {
                    ClearQueue();
                    throw new Exception("reactive: effects keep waking each other");
                }
                n.Self!.Compute();
                break;
            }
        }
    }

    // ClearQueue drops what waits.
    internal static void ClearQueue()
    {
        while (Rt.Count > 0)
        {
            var n = Dequeue();
            n.Flags &= ~NodeFlags.Dirty;
        }
    }

    // Untrack runs fn without tracking what it reads.
    public static T Untrack<T>(Func<T> fn)
    {
        // Still an owned scope where it was one: Untrack changes what is
        // tracked, not who runs.
        var prevObs = Rt.Observer;
        var prevUntracked = Rt.Untracked;
        var prevOwned = Rt.Owned;
        Rt.Owned = InOwned();
        Rt.Observer = null;
        Rt.Untracked = true;
        try
        {
            // What it reads of the outside value is no one's.
            if (Rt.Out == null) return fn();
            var m = MarkOutside();
            var v = fn();
            OwnOutside(m);
            return v;
        }
        finally
        {
            Rt.Observer = prevObs;
            Rt.Untracked = prevUntracked;
            Rt.Owned = prevOwned;
        }
    }

    internal static void Untrack(Action fn) => Untrack<object?>(() => { fn(); return null; });

    // UnlinkDeps drops every dependency of obs.
    internal static void UnlinkDeps(GNode obs)
    {
        for (Link? l = obs.Deps; l != null;)
        {
            var next = l.NextDep;
            Rt.Unsubscribe(l);
            l = next;
        }
        obs.Deps = null;
        obs.DepsTail = null;
    }

    // KindText returns the name of a kind, as Go's kind.String does.
    internal static string KindText(NodeKind k) => k switch
    {
        NodeKind.Signal => "signal",
        NodeKind.Memo => "memo",
        NodeKind.Effect => "effect",
        NodeKind.Async => "async",
        _ => $"kind({(byte)k})",
    };
}
