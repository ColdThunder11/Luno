// Ported from MyGo (MIT), internal/reactive/async.go.

using System;
using System.Collections.Generic;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// NotReadyPanic is what a read of a value not ready throws with, in a
// memo or an effect, which the graph recovers: a memo takes the status,
// an effect holds. Go panics with a struct; here it is an exception.
internal sealed class NotReadyPanic : Exception
{
    internal static readonly NotReadyPanic Instance = new();

    private NotReadyPanic() : base("not ready") { }
}

// AsyncError is what a read of a source that failed throws with, in a
// memo or an effect, and what an error boundary takes (Boundary.Fail):
// Err is the source's error. A memo that read it fails with it.
public sealed class AsyncError : Exception
{
    public readonly Exception Err;

    public AsyncError(Exception err) : base(err?.Message, err)
    {
        Err = err!;
    }
}

// AsyncNode is what the graph asks of an Async's node. Go names it
// asyncNode, and finds it by type assertion; here it is an interface
// tested with is.
internal interface IAsyncNode
{
    // Pending reports whether a newer value is on its way, and PendNode
    // is the node that changes as that does.
    bool Pending();
    GNode PendNode();
    // Retry asks again, for an error boundary's reset.
    void Retry();
}

// Async is a value that comes later, from work off the graph: before its
// first value lands (Resolve) it is not ready, and after its work failed
// (Reject) it holds the error. A memo or an effect reading it then stops
// there: a memo takes its status, which its own readers read, and an
// effect, a binding or a watch holds, applying nothing, until it lands,
// or fails with the error. A read outside any computation gives the value
// as it stands. SetPending says a newer value is on its way, which
// IsPending reports.
public sealed class Async<T> : IReader<T>, IComputer, IAsyncNode
{
    internal readonly GNode N = new(NodeKind.Async) { Status = NodeStatus.NotReady };
    internal readonly GNode Pend = new(NodeKind.Signal);
    internal T Value = default!;
    // Waiting is whether a newer value is on its way (SetPending).
    internal bool Waiting;
    internal Action? Again;

    internal Async()
    {
        // Go wraps the Async in asyncSelf, so that its node's self holds
        // both faces without allocating; here the Async is both.
        N.Self = this;
        Adopt(N);
    }

    bool IComputer.Compute() => false;

    bool IAsyncNode.Pending() => Waiting;

    GNode IAsyncNode.PendNode() => Pend;

    void IAsyncNode.Retry() => Again?.Invoke();

    // Get returns the value, and subscribes the memo or effect running to it.
    // Read there before the first value, or after a failure, it stops that
    // memo or effect (see Async).
    public T Get()
    {
        Track(N);
        if ((N.Status & (NodeStatus.NotReady | NodeStatus.Errored)) != 0)
        {
            ThrowStatus(N);
        }
        return Value;
    }

    // Peek returns the value as it stands, the zero value before the first,
    // without subscribing anything to it.
    public T Peek() => Value;

    // Ready reports, untracked, whether a value or an error landed.
    public bool Ready() => (N.Status & NodeStatus.NotReady) == 0;

    // Err returns, untracked, the error it holds, null when none.
    public Exception? Err() => Rt.ErrOf(N)?.Err;

    // Resolve lands v: the Async is ready, holds no error, and no newer value
    // is on its way. What reads it runs again, even when v equals the value
    // before.
    public void Resolve(T v)
    {
        Value = v;
        Settle(0, null);
    }

    // Reject lands err in place of a value: what reads it fails with it until
    // a value lands. The value before stays, for Peek.
    public void Reject(Exception err) => Settle(NodeStatus.Errored, new AsyncError(err));

    // Settle lands st and err: Go names it settle.
    private void Settle(NodeStatus st, AsyncError? err)
    {
        if ((N.Flags & NodeFlags.Disposed) != 0) return;
        Rt.Batch++;
        try
        {
            SetPending(false);
            if ((N.Status & NodeStatus.Errored) != 0) Rt.DeleteErr(N);
            N.Status = (N.Status & ~(NodeStatus.NotReady | NodeStatus.Errored)) | st;
            if (err != null) Rt.SetErr(N, err);
            Changed(N);
        }
        finally
        {
            Rt.Batch--;
            if (Rt.Batch == 0 && Rt.Computing == 0) FlushAll();
        }
    }

    // Retrying says that the Async, which failed, asks again: what reads it
    // waits for the answer, as before a first value, rather than failing on
    // the error before, as Solid 2's async memo is pending again as it runs
    // again after an error. The value before stays, for Peek. It does nothing
    // to an Async that holds no error.
    public void Retrying()
    {
        if ((N.Status & NodeStatus.Errored) == 0 || (N.Flags & NodeFlags.Disposed) != 0) return;
        Rt.DeleteErr(N);
        N.Status = (N.Status & ~NodeStatus.Errored) | NodeStatus.NotReady;
        Changed(N);
    }

    // SetPending says whether a newer value is on its way: IsPending reports
    // it, and wakes what asked as it changes.
    public void SetPending(bool on)
    {
        if (Waiting != on)
        {
            Waiting = on;
            Changed(Pend);
        }
    }

    // OnRetry sets what asks again for the value, for an error boundary's
    // reset (Node.Retry).
    public void OnRetry(Action fn) => Again = fn;

    // Any returns the value as an any, read as Get reads it.
    public object? Any() => Get();

    // Format formats the value, read as Get reads it. Go formats through
    // fmt.Formatter; here the value is shown as ToString.
    public override string ToString() => Get()?.ToString() ?? "";
}

public static partial class Reactive
{
    // NewAsync returns an Async with no value yet, belonging to the current
    // owner: as it goes, the Async holds no error.
    public static Async<T> NewAsync<T>() => new();

    // ThrowStatus stops the memo or effect reading n, not ready or failed,
    // with n's status. Read outside any computation, n gives its value as it
    // stands, as Peek does. Go names it throwStatus.
    internal static void ThrowStatus(GNode n)
    {
        if (Rt.Observer == null) return;
        if ((n.Status & NodeStatus.NotReady) != 0) throw NotReadyPanic.Instance;
        throw Rt.ErrOf(n)!;
    }

    // IsPending runs fn, tracked as the code around it is, and reports
    // whether a value it read, or a memo it read derives from, has a newer
    // value on its way (Async.SetPending). The memo or effect running follows
    // what fn read, what the memos it read read in turn, and whether such
    // values are on their way, so that it runs again as one lands or as a
    // memo reads other sources, even when its value stays. A read of a value
    // not ready in fn stops the memo or effect, as any read does.
    public static bool IsPending(Action fn)
    {
        var probe = new GNode(NodeKind.Effect);
        var obs = Rt.Observer;
        Rt.Runs++;
        probe.Run = Rt.Runs;
        Rt.Observer = probe;
        bool pending = false;
        bool unobserved = obs == null;
        Dictionary<GNode, bool>? seen = null;
        try
        {
            try
            {
                fn();
            }
            finally
            {
                Rt.Observer = obs;
                for (Link? l = probe.Deps; l != null; l = l.NextDep)
                {
                    if (obs != null) Track(l.Src);
                    if (ProbePending(l.Src!, obs, ref seen)) pending = true;
                }
                UnlinkDeps(probe);
            }
        }
        catch (Exception r) when (unobserved && (r is NotReadyPanic or AsyncError))
        {
            // Outside any computation a read gives what stands: one not
            // ready ends fn early, and nothing panics. Go's recover lets
            // these through; the rest go on.
        }
        return pending;
    }

    // ProbePending reports whether n, or what a memo n read, has a newer value
    // on its way, and subscribes obs to that, and to what the memos read,
    // whose changes may have them read other sources. Go names it
    // probePending.
    internal static bool ProbePending(GNode n, GNode? obs, ref Dictionary<GNode, bool>? seen)
    {
        switch (n.Kind)
        {
        case NodeKind.Async:
            var a = (IAsyncNode)n.Self!;
            if (obs != null) Track(a.PendNode());
            return a.Pending();
        case NodeKind.Memo:
            seen ??= new Dictionary<GNode, bool>();
            if (seen.ContainsKey(n)) return false;
            seen[n] = true;
            bool any = false;
            for (Link? l = n.Deps; l != null; l = l.NextDep)
            {
                if (obs != null) Track(l.Src);
                if (ProbePending(l.Src!, obs, ref seen)) any = true;
            }
            return any;
        }
        return false;
    }
}
