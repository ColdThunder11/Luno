// Ported from MyGo (MIT), internal/reactive/async_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class AsyncTests
{
    internal static void Register()
    {
        Run("TestNotReadyPropagates", TestNotReadyPropagates);
        Run("TestWatchAndBindingHold", TestWatchAndBindingHold);
        Run("TestAsyncErrorFailsAndRecovers", TestAsyncErrorFailsAndRecovers);
        Run("TestRetry", TestRetry);
        Run("TestIsPending", TestIsPending);
        Run("TestWriteInOwnedScope", TestWriteInOwnedScope);
        Run("TestHandleAndFlush", TestHandleAndFlush);
    }

    // A memo reading an Async not ready is not ready either, and an effect
    // reading the memo holds, telling its boundary, until the value lands.
    private static void TestNotReadyPropagates()
    {
        var a = NewAsync<int>();
        var b = new BoundaryRecorder();
        var seen = new List<int>();
        int memoRuns = 0;
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            var m = NewMemo(() => { memoRuns++; return a.Get() * 2; });
            NewEffect(() => seen.Add(m.Get()));
        });
        if (seen.Count != 0 || b.Waits != 1 || b.Readies != 0)
        {
            Assert.True(false, $"before the value: seen {seen.Count}, waits {b.Waits}, readies {b.Readies}; want nothing, 1, 0");
        }
        a.Resolve(21);
        EqualSeq([42], seen, $"once it landed: seen [{string.Join(" ", seen)}], readies {b.Readies}");
        Assert.True(b.Readies == 1, $"once it landed: readies {b.Readies}, want 1");
        // A new value runs it again, as a signal's would.
        a.Resolve(5);
        EqualSeq([42, 10], seen, $"seen [{string.Join(" ", seen)}]");
        Assert.True(memoRuns == 3, $"the memo ran {memoRuns} times, want 3");
    }

    // A Watch holds its apply while compute reads a value not ready, and a
    // Binding its write.
    private static void TestWatchAndBindingHold()
    {
        var a = NewAsync<string>();
        var applied = new List<string>();
        var written = new List<string>();
        Root(() =>
        {
            NewWatch(a.Get, (v, _) => applied.Add(v), (x, y) => x == y);
            Bind(a.Get, v => written.Add(v));
        });
        if (applied.Count != 0 || written.Count != 0)
        {
            Assert.True(false, $"applied [{string.Join(" ", applied)}] and wrote [{string.Join(" ", written)}] before the value");
        }
        a.Resolve("x");
        EqualSeq(["x"], applied, $"applied [{string.Join(" ", applied)}]");
        EqualSeq(["x"], written, $"wrote [{string.Join(" ", written)}]");
    }

    // An Async's error fails what reads it, through memos, which its boundary
    // takes, and recovers when a value lands.
    private static void TestAsyncErrorFailsAndRecovers()
    {
        var a = NewAsync<int>();
        a.Resolve(1);
        var b = new BoundaryRecorder();
        var seen = new List<int>();
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            var m = NewMemo(() => a.Get() + 1);
            NewEffect(() => seen.Add(m.Get()));
        });
        var boom = new Exception("boom");
        a.Reject(boom);
        Assert.True(b.Fails.Count == 1, $"the boundary was told of {b.Fails.Count} failures, want 1");
        Assert.True(b.Fails[0] is AsyncError ae && ReferenceEquals(ae.Err, boom),
            $"failed with {b.Fails[0]}, want the AsyncError of boom");
        Assert.True(ReferenceEquals(a.Err(), boom) && a.Peek() == 1,
            $"Err {a.Err()}, Peek {a.Peek()}; want boom and the value before");
        a.Resolve(2);
        EqualSeq([2, 3], seen, $"seen [{string.Join(" ", seen)}]");
        Assert.True(b.Recovers == 1 && b.Recovered[0].Equals(b.Failed[0]),
            $"recovers {b.Recovers}; want 1 of what failed");
    }

    // Node.Retry runs what failed again, and asks an Async it read again.
    private static void TestRetry()
    {
        var a = NewAsync<int>();
        int asked = 0;
        a.OnRetry(() => asked++);
        var b = new BoundaryRecorder();
        var o = NewOwner();
        Cleanup(o.Dispose);
        b.Set(o);
        o.Run(() =>
        {
            var m = NewMemo(() => a.Get());
            NewEffect(() => m.Get());
        });
        a.Reject(new Exception("x"));
        Assert.True(b.Failed.Count == 1, $"{b.Failed.Count} failures, want 1");
        b.Failed[0].Retry();
        Assert.True(asked == 1, $"retry asked the Async {asked} times, want 1");
    }

    // IsPending reports a newer value on its way, through memos, and wakes
    // what asked as that changes; outside a computation it reads what stands.
    private static void TestIsPending()
    {
        var a = NewAsync<int>();
        a.Resolve(1);
        var m = NewMemo(() => a.Get() * 10);
        var seen = new List<bool>();
        Root(() =>
        {
            NewEffect(() => seen.Add(IsPending(() => m.Get())));
        });
        a.SetPending(true);
        a.Resolve(2);
        EqualSeq([false, true, false], seen, $"seen [{string.Join(" ", seen)}]");
        var b = NewAsync<int>();
        Assert.False(IsPending(() => b.Get()), "a value not ready is pending outside a computation");
    }

    // Writes are reported in a component's body and in effects, Untrack
    // notwithstanding, but not in a Watch's apply, a handler, or to a signal
    // opted in.
    private static void TestWriteInOwnedScope()
    {
        int reports = 0;
        WriteInOwnedScope = () => reports++;
        try
        {
            var s = NewSignal(0);
            var ok = NewSignal(0).OwnedWrite();
            var src = NewSignal(0);
            Root(() =>
            {
                s.Set(1);  // the body: reported
                ok.Set(1); // opted in
                NewEffect(() =>
                {
                    src.Get();
                    Untrack<object?>(() => { s.Set(src.Peek()); return null; }); // reported
                });
                NewWatch(src.Get, (v, _) => s.Set(v), (a, b) => a == b);
            });
            Assert.True(reports == 2, $"{reports} writes reported, want 2");
            Handle(() => s.Set(7));
            s.Set(8); // no owner
            Assert.True(reports == 2, $"{reports} writes reported after a handler's, want 2");
        }
        finally
        {
            WriteInOwnedScope = null;
        }
    }

    // Handle runs its writes' effects once, as it returns; Flush applies them
    // within it.
    private static void TestHandleAndFlush()
    {
        var a = NewSignal(0);
        var b = NewSignal(0);
        var seen = new List<(int, int)>();
        Root(() =>
        {
            NewEffect(() => seen.Add((a.Get(), b.Get())));
        });
        int mid = 0;
        Handle(() =>
        {
            a.Set(1);
            b.Set(1);
            mid = seen.Count;
            a.Set(2);
            Flush();
            b.Set(2);
        });
        Assert.True(mid == 1, $"effects ran before Flush: {mid} runs");
        EqualSeq([(0, 0), (2, 1), (2, 2)], seen, $"seen [{string.Join(" ", seen)}]");
    }
}
