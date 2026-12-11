// Ported from MyGo (MIT), internal/reactive/afterflush_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class AfterFlushTests
{
    internal static void Register()
    {
        Run("TestAfterFlush", TestAfterFlush);
        Run("TestAfterFlushPanic", TestAfterFlushPanic);
    }

    // AfterFlush runs what effects defer once the queue of the flush they
    // run in is empty, in the flush: what it writes wakes effects that run
    // before the flush ends, and out of a flush it runs at once.
    private static void TestAfterFlush()
    {
        var a = NewSignal(0);
        var b = NewSignal(0);
        var log = new List<string>();
        Root(() =>
        {
            NewEffect(() =>
            {
                int v = a.Get();
                if (Flushing())
                {
                    AfterFlush(() =>
                    {
                        log.Add("after");
                        b.Set(v * 10);
                    });
                }
            });
            NewEffect(() => { log.Add("a"); _ = a.Get(); });
            NewEffect(() => { log.Add("b"); _ = b.Get(); });
        });
        log.Clear();
        a.Set(1);
        EqualSeq(["a", "after", "b"], log, $"a flush ran [{string.Join(" ", log)}]");
        Assert.True(b.Peek() == 10, $"b is {b.Peek()}, want what AfterFlush wrote");
        bool ran = false;
        AfterFlush(() => ran = true);
        Assert.True(ran, "out of a flush, AfterFlush did not run its function at once");
    }

    // A function AfterFlush runs that panics leaves those after it for the
    // next flush.
    private static void TestAfterFlushPanic()
    {
        var s = NewSignal(0);
        var ran = new List<int>();
        Root(() =>
        {
            NewEffect(() =>
            {
                int v = s.Get();
                if (v == 1)
                {
                    AfterFlush(() => throw new Exception("boom"));
                    AfterFlush(() => ran.Add(v));
                }
            });
        });
        try
        {
            s.Set(1);
        }
        catch
        {
            // recovered
        }
        Assert.True(ran.Count == 0, $"ran [{string.Join(" ", ran)}] past the panic");
        s.Set(2);
        EqualSeq([1], ran, $"the next flush ran [{string.Join(" ", ran)}], want what the panic left");
    }
}
