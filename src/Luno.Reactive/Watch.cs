// Ported from MyGo (MIT), internal/reactive/watch.go.

using System;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// Watch is an effect in two phases: compute reads, tracked, and apply
// acts on what it read, untracked, and may write signals, as a binding
// writes a node, a branch of a Show is made, or code outside the graph
// follows a value. apply runs at once and whenever compute's value
// changes (as equal says; with a null equal, whenever compute runs), with
// the value it last ran through with.
//
// What apply makes (memos, effects, owners, cleanups) belongs to the
// watch, and goes before apply runs again and when the watch is
// disposed; a run of compute whose value equal says is the last keeps
// it. compute only reads: what it made would go before apply runs.
//
// A run of compute that waits or fails leaves what apply made as it is:
// when compute runs through again with the value apply last ran through
// with, apply does not run. An apply that panics runs again on the next
// run, with the same prev, as it did not run through.
public sealed class Watch<T> : IComputer
{
    internal readonly GNode N = new(NodeKind.Effect);
    internal readonly Func<T> Compute;
    internal readonly Action<T, T> Apply;
    internal readonly Func<T, T, bool>? Equal;
    // Last is the value apply last ran through with, and Applied says
    // apply ran through with it (and has not started since).
    internal T Last = default!;
    internal bool Applied;

    internal Watch(Func<T> compute, Action<T, T> apply, Func<T, T, bool>? equal)
    {
        Compute = compute;
        Apply = apply;
        Equal = equal;
        // Go wraps the watch in watchComputer, whose compute calls
        // computeNode; here the watch computes itself.
        N.Self = this;
    }

    bool IComputer.Compute() => ComputeNode();

    // ComputeNode is compute, which the node's Self calls. Go names it
    // computeNode.
    internal bool ComputeNode()
    {
        try
        {
            Rt.Stats.Effects++;
            var v = Read();
            if ((N.Flags & NodeFlags.Disposed) != 0) return true;
            if (Applied && Equal != null && Equal(Last, v))
            {
                // Nothing to apply; one that waited or failed has its answer.
                if ((N.Status & Unsettled) != 0) Settled(N);
                return true;
            }
            var prev = Last;
            Applied = false;
            if (N.Inner != null) N.Inner.DisposeOwned();
            // Apply runs as part of the watch, untracked: what it makes is the
            // watch's, and what it writes runs once it is done.
            // It may write, as a handler does: it is not an owned scope.
            var prevObs = Rt.Observer;
            var prevOwner = Rt.Owner;
            var prevNode = Rt.OwnerNode;
            var prevUntracked = Rt.Untracked;
            var prevOwned = Rt.Owned;
            Rt.Observer = null;
            Rt.Owner = N.Inner;
            Rt.OwnerNode = N;
            Rt.Untracked = true;
            Rt.Owned = false;
            Rt.Computing++;
            try
            {
                Apply(v, prev);
                Last = v;
                Applied = true;
                if ((N.Status & Unsettled) != 0) Settled(N);
                return true;
            }
            finally
            {
                Rt.Computing--;
                Rt.Observer = prevObs;
                Rt.Owner = prevOwner;
                Rt.OwnerNode = prevNode;
                Rt.Untracked = prevUntracked;
                Rt.Owned = prevOwned;
                if (Rt.Computing == 0 && Rt.Batch == 0 && !Rt.Flushing && Rt.Count > 0)
                {
                    FlushAll();
                }
            }
        }
        catch (Exception r)
        {
            Catch(N, r);
            return true;
        }
    }

    // Read computes, tracked. Go names it read.
    private T Read()
    {
        var s = Begin(N);
        bool ok = false;
        try
        {
            var v = Compute();
            ok = true;
            return v;
        }
        finally
        {
            End(N, s, ok);
        }
    }

    // Static reports whether the watch's last run of compute ran through
    // having read nothing tracked: nothing will run it again. Checked right
    // after NewWatch, it tells a compute that returned early on a plain value
    // before reading the signal it meant to follow.
    public bool Static() => Applied && StaticDep(N);

    // Dispose stops the watch, and disposes what apply made.
    public void Dispose() => DisposeNode(N);
}

public static partial class Reactive
{
    // NewWatch runs compute and apply now, and again whenever what compute
    // read changes. It belongs to the current owner.
    public static Watch<T> NewWatch<T>(Func<T> compute, Action<T, T> apply, Func<T, T, bool>? equal)
    {
        var w = new Watch<T>(compute, apply, equal);
        if (Adopt(w.N)) w.ComputeNode();
        return w;
    }
}
