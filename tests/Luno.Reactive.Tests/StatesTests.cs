// Ported from MyGo (MIT), internal/reactive/states_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class StatesTests
{
    internal static void Register()
    {
        Run("TestAsyncGoneLeavesNoError", TestAsyncGoneLeavesNoError);
        Run("TestMemoPanicOnFirstReadSubscribes", TestMemoPanicOnFirstReadSubscribes);
        Run("TestFailedThenNotReady", TestFailedThenNotReady);
        Run("TestFailOutsideLoadingKeepsItWaiting", TestFailOutsideLoadingKeepsItWaiting);
        Run("TestRetryDiamondAsksOnce", TestRetryDiamondAsksOnce);
        Run("TestStoppedRunDropsStaleDeps", TestStoppedRunDropsStaleDeps);
        Run("TestRetryOnlyWhatWasRead", TestRetryOnlyWhatWasRead);
        Run("TestIsPendingFollowsDependencySwitch", TestIsPendingFollowsDependencySwitch);
        Run("TestWatchRecoveryKeepsApply", TestWatchRecoveryKeepsApply);
        Run("TestWatchApplyPanicRetriesWithPrev", TestWatchApplyPanicRetriesWithPrev);
        Run("TestMemoSetAfterPanic", TestMemoSetAfterPanic);
        Run("TestSetWritesReported", TestSetWritesReported);
        Run("TestFailureUnderGoingBoundaryDropped", TestFailureUnderGoingBoundaryDropped);
    }

    // An Async that failed holds its error only while it lasts: as its owner
    // goes, the graph keeps nothing of it.
    private static void TestAsyncGoneLeavesNoError()
    {
        var o = NewOwner();
        Async<int> a = null!;
        o.Run(() => a = NewAsync<int>());
        a.Reject(new Exception("boom"));
        if (Rt.ErrOf(a.N) == null)
        {
            Assert.True(false, "the failed Async holds no error");
        }
        o.Dispose();
        Assert.True(Rt.ErrOf(a.N) == null, "the graph keeps the error of an Async that went");
        a.Reject(new Exception("late"));
        Assert.True(Rt.ErrOf(a.N) == null, "a result landing after the Async went keeps its error");
    }

    // A memo that panics as it is first read still has what read it follow
    // it: as the memo runs through again, the reader runs again, and its
    // boundary hears that it recovered.
    private static void TestMemoPanicOnFirstReadSubscribes()
    {
        var a = NewSignal(1);
        var b = new BoundaryRecorder();
        var seen = new List<int>();
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            var m = NewMemo(() =>
            {
                if (a.Get() == 1) throw new Exception("one");
                return a.Get() * 10;
            });
            NewEffect(() => seen.Add(m.Get()));
        });
        Assert.True(b.Fails.Count == 1, $"{b.Fails.Count} failures, want 1");
        a.Set(2);
        EqualSeq([20], seen, $"seen [{string.Join(" ", seen)}]");
        Assert.True(b.Recovers == 1, $"recovers {b.Recovers}, want 1");
    }

    // A computation that failed and then reads a value not ready waits: its
    // failure is over (Recover), and its loading boundary waits for it.
    private static void TestFailedThenNotReady()
    {
        var a1 = NewAsync<int>();
        var a2 = NewAsync<int>();
        a1.Reject(new Exception("boom"));
        var sel = NewSignal(1);
        var eb = new BoundaryRecorder();
        var lb = new BoundaryRecorder();
        var o = NewOwner();
        Cleanup(o.Dispose);
        eb.Set(o);
        o.Run(() =>
        {
            var load = NewOwner();
            load.SetBoundary(new Boundary { Wait = _ => lb.Waits++, Ready = _ => lb.Readies++ });
            load.Run(() =>
            {
                NewEffect(() =>
                {
                    if (sel.Get() == 1) a1.Get();
                    else a2.Get();
                });
            });
        });
        Assert.True(eb.Fails.Count == 1 && eb.Recovers == 0,
            $"fails {eb.Fails.Count}, recovers {eb.Recovers}; want 1 and 0");
        // Failed into the error boundary outside it, the loading boundary
        // waits for it already.
        Assert.True(lb.Waits == 1 && lb.Readies == 0,
            $"waits {lb.Waits}, readies {lb.Readies} after the failure; want 1 and 0");
        sel.Set(2);
        Assert.True(eb.Recovers == 1 && lb.Waits == 1 && lb.Readies == 0,
            $"recovers {eb.Recovers}, waits {lb.Waits}, readies {lb.Readies}; want 1, 1, 0");
        a2.Resolve(1);
        Assert.True(lb.Readies == 1 && eb.Recovers == 1,
            $"once it landed: readies {lb.Readies}, recovers {eb.Recovers}; want 1 and 1");
    }

    // A failure that leaves a loading boundary for an error boundary outside
    // it keeps the loading boundary waiting: nothing of its content shows.
    // One taken by an error boundary inside it is an answer.
    private static void TestFailOutsideLoadingKeepsItWaiting()
    {
        foreach (bool loadingOutside in new[] { false, true })
        {
            var a = NewAsync<int>();
            int fails = 0, waits = 0, readies = 0;
            var errs = new Boundary { Fail = (_, _) => fails++ };
            var load = new Boundary { Wait = _ => waits++, Ready = _ => readies++ };
            var outer = errs;
            var innerB = load;
            if (loadingOutside)
            {
                outer = load;
                innerB = errs;
            }
            var o = NewOwner();
            o.SetBoundary(outer);
            o.Run(() =>
            {
                var inside = NewOwner();
                inside.SetBoundary(innerB);
                inside.Run(() => NewEffect(() => a.Get()));
            });
            a.Reject(new Exception("boom"));
            int want = loadingOutside ? 1 : 0;
            Assert.True(fails == 1 && waits == 1 && readies == want,
                $"loading outside {loadingOutside}: fails {fails}, waits {waits}, readies {readies}; want 1, 1, {want}");
            a.Resolve(1);
            Assert.True(readies == 1,
                $"loading outside {loadingOutside}: readies {readies} once a value landed, want 1");
            o.Dispose();
        }
    }

    // Retry asks each failed source again once, however many of the nodes
    // retried read it and through however many memos, and runs each node
    // once: a source asking again is not ready, so they wait.
    private static void TestRetryDiamondAsksOnce()
    {
        var a = NewAsync<int>();
        int asked = 0;
        a.OnRetry(() => { asked++; a.Retrying(); });
        var b = new BoundaryRecorder();
        int runs = 0;
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            var l = NewMemo(() => a.Get() + 1);
            var r = NewMemo(() => a.Get() + 2);
            var m = NewMemo(() => l.Get() + r.Get());
            NewEffect(() => { runs++; m.Get(); });
            NewEffect(() => { runs++; m.Get(); });
        });
        a.Reject(new Exception("boom"));
        Assert.True(b.Failed.Count == 2, $"{b.Failed.Count} failures, want 2");
        runs = 0;
        Retry([.. b.Failed]);
        Assert.True(asked == 1, $"the Async asked again {asked} times, want 1");
        Assert.True(runs == 2 && b.Fails.Count == 2 && b.Recovers == 2,
            $"runs {runs}, fails {b.Fails.Count}, recovers {b.Recovers}; want 2, 2 (no new failure), 2");
        a.Resolve(1);
        Assert.True(runs == 4, $"runs {runs} once it landed, want 4");
    }

    // A run that stops short depends only on what it read up to there: links
    // do not pile up as the order of reads changes, and a write to what it
    // no longer reads computes nothing.
    private static void TestStoppedRunDropsStaleDeps()
    {
        var a = NewAsync<int>();
        var flip = NewSignal(false);
        var x = NewSignal(0);
        var y = NewSignal(0);
        var z = NewSignal(0);
        Memo<int> m = null!;
        Root(() =>
        {
            m = NewMemo(() =>
            {
                if (flip.Get())
                {
                    y.Get();
                    x.Get();
                }
                else
                {
                    x.Get();
                    y.Get();
                    z.Get();
                }
                return a.Get();
            });
            NewEffect(() => m.Get());
        });
        for (int i = 0; i < 11; i++) flip.Set(!flip.Peek());
        // flip, y, x and a.
        int n = DepsOf(m.N);
        Assert.True(n == 4, $"the memo has {n} links after its reads changed order, want 4");
        n = Subscribers(z.N);
        Assert.True(n == 0, $"z, no longer read, has {n} subscribers");
        int before = Rt.Stats.Memos;
        z.Set(1);
        m.Peek();
        Assert.True(Rt.Stats.Memos == before, "a write to a signal the memo no longer reads computed it");
    }

    // Retry asks again only what the last run read: not an Async of a branch
    // no longer taken.
    private static void TestRetryOnlyWhatWasRead()
    {
        var a1 = NewAsync<int>();
        var a2 = NewAsync<int>();
        var asked = new Dictionary<string, int>();
        a1.OnRetry(() => asked["a1"] = asked.GetValueOrDefault("a1") + 1);
        a2.OnRetry(() => asked["a2"] = asked.GetValueOrDefault("a2") + 1);
        var sel = NewSignal(1);
        var b = new BoundaryRecorder();
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            NewEffect(() =>
            {
                if (sel.Get() == 1) a1.Get();
                a2.Get();
            });
        });
        a1.Reject(new Exception("1"));
        a2.Reject(new Exception("2"));
        sel.Set(2);
        a1.Reject(new Exception("1 again"));
        Retry(b.Failed[^1]);
        Assert.True(asked.GetValueOrDefault("a1") == 0 && asked.GetValueOrDefault("a2") == 1,
            $"asked [a1 {asked.GetValueOrDefault("a1")} a2 {asked.GetValueOrDefault("a2")}], want a2 alone, once");
    }

    // IsPending follows the sources of the memos it read: when a memo reads
    // another Async without its value changing, what asked learns of the new
    // one's pending value.
    private static void TestIsPendingFollowsDependencySwitch()
    {
        var a = NewAsync<int>();
        var b = NewAsync<int>();
        a.Resolve(1);
        b.Resolve(1);
        var sel = NewSignal(false);
        var m = NewMemo(() =>
        {
            if (sel.Get()) return b.Get() * 0;
            return a.Get() * 0;
        });
        var seen = new List<bool>();
        Root(() =>
        {
            NewEffect(() => seen.Add(IsPending(() => m.Get())));
        });
        sel.Set(true);
        b.SetPending(true);
        Assert.True(seen.Count > 0 && seen[^1], $"seen [{string.Join(" ", seen)}], want it to end pending");
    }

    // A watch whose compute fails and then runs through with the value apply
    // last ran with keeps what apply made: apply does not run again.
    private static void TestWatchRecoveryKeepsApply()
    {
        var n = NewSignal(1);
        var b = new BoundaryRecorder();
        int applies = 0;
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            NewWatch(() =>
            {
                if (n.Get() < 0) throw new Exception("negative");
                return n.Get() > 0;
            }, (_, _) => applies++, (a, bb) => a == bb);
        });
        n.Set(-1);
        n.Set(2);
        Assert.True(applies == 1 && b.Recovers == 1,
            $"applies {applies}, recovers {b.Recovers}; want 1 and 1");
    }

    // An apply that panics runs again with the value it last ran through
    // with as prev, as it never ran through with the one that failed.
    private static void TestWatchApplyPanicRetriesWithPrev()
    {
        var n = NewSignal(1);
        bool bad = true;
        var b = new BoundaryRecorder();
        var prevs = new List<(int, int)>();
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            NewWatch(n.Get, (v, prev) =>
            {
                prevs.Add((v, prev));
                if (v == 2 && bad) throw new Exception("two");
            }, (a, bb) => a == bb);
        });
        n.Set(2);
        bad = false;
        b.Failed[0].Retry();
        EqualSeq([(1, 0), (2, 1), (2, 1)], prevs, $"apply ran with [{string.Join(" ", prevs)}]");
    }

    // Memo.Set gives a memo whose computation panics its value, the panic
    // stopping there.
    private static void TestMemoSetAfterPanic()
    {
        var m = NewMemo<int>(() => throw new Exception("boom"));
        m.Set(5);
        int v = m.Peek();
        Assert.True(v == 5, $"Peek {v}, want 5");
    }

    // Writes of a Set in an owned scope are reported, those that change
    // nothing too.
    private static void TestSetWritesReported()
    {
        int reports = 0;
        WriteInOwnedScope = () => reports++;
        try
        {
            var s = NewSet(1);
            Root(() =>
            {
                s.Add(1);
                s.Add(2);
                s.Clear();
                s.Replace();
            });
            Assert.True(reports == 4, $"{reports} writes reported, want 4");
        }
        finally
        {
            WriteInOwnedScope = null;
        }
    }

    // A failure under an error boundary that is going goes with it.
    private static void TestFailureUnderGoingBoundaryDropped()
    {
        var a = NewSignal(0);
        var b = new BoundaryRecorder();
        var o = NewOwner();
        b.Set(o);
        o.Run(() =>
        {
            var inner = NewRoot();
            inner.Run(() =>
            {
                NewEffect(() =>
                {
                    if (a.Get() == 1) throw new Exception("late");
                });
            });
            // Cleanups run last made first: the write, then the row going.
            OnCleanup(inner.Dispose);
            OnCleanup(() => a.Set(1));
        });
        try
        {
            o.Dispose();
        }
        catch (Exception r)
        {
            Assert.True(false, $"the failure went on: {r.Message}");
        }
        Assert.True(b.Fails.Count == 0, $"a boundary that went was told of {b.Fails.Count}");
    }
}
