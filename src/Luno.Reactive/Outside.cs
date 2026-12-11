// Ported from MyGo (MIT), internal/reactive/outside.go.

using System;
using System.Threading;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive;

// AtomicU64 is a counter added to and read from any goroutine: Go's
// sync/atomic.Uint64, for the reads of an outside value, which a signal
// is not safe for.
public sealed class AtomicU64
{
    private ulong _v;

    public ulong Read() => Interlocked.Read(ref _v);

    public ulong Add(ulong delta) => Interlocked.Add(ref _v, delta);
}

// OutsideValue is a value kept outside the graph and read from any
// goroutine, as the language a catalog's messages are said in (i18n.Locale),
// which the graph follows by counting its reads (Outside): Runtime.OutReads
// counts them, and Runtime.OutTaken counts the reads the runs that ended
// took as theirs, a run owning the reads made while it ran but for those
// of the runs and bodies inside it. Go names it outside.
internal sealed class OutsideValue
{
    // Changes is the source of the memos and effects that read the
    // value, which the value's changes bump.
    internal readonly Signal<int> Changes;
    // Body hears of a component's body that read the value, which a
    // change will not make again (Outside).
    internal readonly Action<Owner>? Body;

    internal OutsideValue(Signal<int> changes, Action<Owner>? body)
    {
        Changes = changes;
        Body = body;
    }

    // End makes obs, whose run began at m and ends, depend on the outside
    // value where it read it. Go names it end.
    internal void End(GNode obs, OutsideMark m)
    {
        if (OwnOutside(m) > 0 && (obs.Flags & NodeFlags.Disposed) == 0) Changes.Get();
    }
}

// OutsideMark is where a run or a body began, of the reads of the
// outside value: the reads not taken then. The reads the run makes, but
// for those of the runs inside it, are those not taken as it ends less
// its mark; taking them all leaves as many not taken as it began with.
// Go names it outsideMark.
internal readonly struct OutsideMark
{
    public readonly ulong Value;

    public OutsideMark(ulong value) { Value = value; }
}

public static partial class Reactive
{
    // NoReads stands for the reads of an outside value while the graph
    // follows none: nothing adds to it. Go names it noReads.
    internal static readonly AtomicU64 NoReads = new();

    // MarkOutside returns where a run or a body began, of the reads of the
    // outside value. Go names it markOutside.
    internal static OutsideMark MarkOutside() => new(Rt.OutReads.Read() - Rt.OutTaken);

    // OwnOutside returns how many of the reads made since m are the run's
    // own, not of the runs and bodies inside it, and takes them all as the
    // run's. Go names it ownOutside.
    internal static ulong OwnOutside(OutsideMark m)
    {
        ulong r = Rt.OutReads.Read();
        ulong own = r - Rt.OutTaken - m.Value;
        Rt.OutTaken = r - m.Value;
        return own;
    }

    // Outside has the graph follow a value kept outside it and read from any
    // goroutine, as the language catalogs say their messages in: whatever
    // reads the value adds to reads, which is safe from any goroutine as a
    // signal is not. A memo or effect whose run saw reads grow, but for the
    // growth of the runs inside it, depends on the value: the function
    // Outside returns, called on the graph's goroutine as the value
    // changes, runs it again. A read on another goroutine as the run went
    // makes it depend on the value too, which costs it a run when the value
    // changes and nothing else. A component's body that read the value runs
    // once and is not run again: body hears of it, with the owner it ran
    // in, so that what made it can make it anew. Untrack's reads count for
    // nothing. It is set once, before the graph is used; a null reads
    // follows none again, for tests.
    public static Action? Outside(AtomicU64? reads, Action<Owner>? body)
    {
        if (reads == null)
        {
            Rt.Out = null;
            Rt.OutReads = NoReads;
            return null;
        }
        var x = new OutsideValue(NewSignal(0), body);
        Rt.Out = x;
        Rt.OutReads = reads;
        return () => x.Changes.Set(x.Changes.Peek() + 1);
    }

    // BindOutside tells that the component's body running bound what it
    // made of a read of the outside value, the read that made reads at least
    // at: what it made follows the value in a binding of its own, as a
    // message said once and shown as it was said is said again (ui), so the
    // read is no reason to make the body anew. It reports whether the read
    // counts as one of the body's own: made as it ran, and while it has more
    // of its own reads than it bound. Called again for a read it bound, it
    // binds that read twice: call it once per read.
    public static bool BindOutside(ulong at)
    {
        if (Rt.Out == null || !OutBody.On || !InBody() || at <= OutBody.Start) return false;
        ulong own = Rt.OutReads.Read() - Rt.OutTaken - OutBody.Mark.Value;
        if (own <= OutBody.Bound) return false;
        OutBody.Bound++;
        return true;
    }

    // Root returns the owner o was made under, and that one's, up to the
    // first, which was made under none: a window's, for what its view made.
    public static Owner Root(this Owner o)
    {
        while (o.Up != null) o = o.Up;
        return o;
    }

    // InBody reports whether a component's body runs, which makes elements
    // once, outside any memo or effect and not in Untrack: what it reads it
    // reads once.
    public static bool InBody() => Rt.Observer == null && Rt.Owned && !Rt.Untracked;
}
