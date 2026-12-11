// Ported from MyGo (MIT), internal/reactive/features_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class FeaturesTests
{
    internal static void Register()
    {
        Run("TestOnErrorCatches", TestOnErrorCatches);
        Run("TestPanicWithoutHandlerGoesOn", TestPanicWithoutHandlerGoesOn);
        Run("TestWatch", TestWatch);
        Run("TestWritableMemo", TestWritableMemo);
        Run("TestWatchOwnsWhatApplyMakes", TestWatchOwnsWhatApplyMakes);
        Run("TestWatchApplyWritesAfter", TestWatchApplyWritesAfter);
        Run("TestThrow", TestThrow);
        Run("TestStatic", TestStatic);
    }

    // An owner that takes errors takes the panics of what it owns, deep
    // inside, and the graph goes on.
    private static void TestOnErrorCatches()
    {
        var s = NewSignal(0);
        var caught = new List<object?>();
        int other = 0;
        Root(() =>
        {
            var boundary = NewOwner();
            boundary.OnError(err => caught.Add(err));
            boundary.Run(() =>
            {
                var inner = NewOwner();
                inner.Run(() =>
                {
                    var m = NewMemo(() =>
                    {
                        if (s.Get() == 1) throw new Exception("boom");
                        return s.Get();
                    });
                    NewEffect(() => m.Get());
                });
            });
            NewEffect(() => other = s.Get());
        });
        s.Set(1);
        s.Set(2);
        Assert.True(caught.Count == 1 && ((Exception)caught[0]!).Message == "boom",
            $"caught [{string.Join(" ", caught)}], want [boom]");
        Assert.True(other == 2, $"the effect outside the boundary saw {other}, want 2");
    }

    // A panic no owner takes goes on.
    private static void TestPanicWithoutHandlerGoesOn()
    {
        var s = NewSignal(0);
        Root(() =>
        {
            NewEffect(() =>
            {
                if (s.Get() == 1) throw new Exception("boom");
            });
        });
        bool wentOn = false;
        try
        {
            s.Set(1);
        }
        catch (Exception)
        {
            wentOn = true;
        }
        Assert.True(wentOn, "the panic did not go on");
    }

    // A watch applies what its computation gives, with the value before, only
    // when it changes.
    private static void TestWatch()
    {
        var s = NewSignal(1);
        var applied = new List<(int, int)>();
        Root(() =>
        {
            NewWatch(() => s.Get() / 2, (v, prev) => applied.Add((v, prev)),
                (a, b) => a == b);
        });
        s.Set(2);
        s.Set(3); // still 1
        s.Set(4);
        EqualSeq([(0, 0), (1, 0), (2, 1)], applied, $"applied [{string.Join(" ", applied)}]");
    }

    // A memo set by hand keeps the value until what it read changes.
    private static void TestWritableMemo()
    {
        var items = NewSignal(3);
        var seen = new List<int>();
        Memo<int> m = null!;
        Root(() =>
        {
            m = NewMemo(() => items.Get() * 10);
            NewEffect(() => seen.Add(m.Get()));
        });
        m.Set(7);
        Assert.True(m.Get() == 7, $"memo = {m.Get()} after Set(7)");
        items.Set(4);
        Assert.True(m.Get() == 40, $"memo = {m.Get()} after its source changed, want 40");
        EqualSeq([30, 7, 40], seen, $"effect saw [{string.Join(" ", seen)}]");
    }

    // What a watch's apply makes is the watch's: it goes before apply runs
    // again, stays while compute's value does not change, and goes with
    // the watch.
    private static void TestWatchOwnsWhatApplyMakes()
    {
        var s = NewSignal(0);
        var other = NewSignal(0);
        var cleaned = new List<int>();
        var inner = new List<int>();
        Owner owner = null!;
        Root(() =>
        {
            owner = NewOwner();
            owner.Run(() =>
            {
                NewWatch(() => s.Get() / 2, (v, _) =>
                {
                    OnCleanup(() => cleaned.Add(v));
                    NewEffect(() => inner.Add(v * 100 + other.Get()));
                }, (a, b) => a == b);
            });
        });
        s.Set(1); // still 0: what apply made stays
        Assert.True(cleaned.Count == 0, $"cleaned [{string.Join(" ", cleaned)}] after an equal value");
        other.Set(1);
        s.Set(2);
        other.Set(2);
        EqualSeq([0], cleaned, $"cleaned [{string.Join(" ", cleaned)}]");
        EqualSeq([0, 1, 101, 102], inner, $"inner effect ran [{string.Join(" ", inner)}]");
        owner.Dispose();
        other.Set(3);
        EqualSeq([0, 1], cleaned, $"cleaned [{string.Join(" ", cleaned)}] after dispose");
        Assert.True(inner.Count == 4, $"the inner effect ran after the watch was disposed: [{string.Join(" ", inner)}]");
    }

    // A write in apply runs what it wakes once apply is done, not in the
    // middle of it.
    private static void TestWatchApplyWritesAfter()
    {
        var s = NewSignal(0);
        var outSignal = NewSignal(0);
        var log = new List<string>();
        Root(() =>
        {
            NewEffect(() => log.Add($"effect {(char)('0' + outSignal.Get())}"));
            NewWatch(s.Get, (v, _) =>
            {
                outSignal.Set(v);
                log.Add($"applied {(char)('0' + v)}");
            }, null);
        });
        log.Clear();
        Batch(() => s.Set(1));
        EqualSeq(["applied 1", "effect 1"], log, $"log [{string.Join(" ", log)}]");
    }

    // Throw gives an error to the owners that take errors, and panics with it
    // when none does.
    private static void TestThrow()
    {
        var caught = new List<object?>();
        Owner inner = null!;
        Root(() =>
        {
            var b = NewOwner();
            b.OnError(err => caught.Add(err));
            b.Run(() => inner = NewOwner());
        });
        inner.Throw(new Exception("boom"));
        Assert.True(caught.Count == 1 && ((Exception)caught[0]!).Message == "boom",
            $"caught [{string.Join(" ", caught)}]");
        bool panicked = false;
        try
        {
            NewRoot().Throw(new Exception("lost"));
        }
        catch (Exception r)
        {
            panicked = true;
            Assert.True(r.Message == "lost", $"recovered {r.Message}, want lost");
        }
        Assert.True(panicked, "recovered nothing, want lost");
    }

    // Static tells a watch or effect whose run read nothing tracked, which
    // nothing will run again, from one that follows a signal.
    private static void TestStatic()
    {
        var s = NewSignal(1);
        bool plain = false;
        var w = NewWatch(() =>
        {
            if (!plain) return 0;
            return s.Get();
        }, (_, _) => { }, null);
        Assert.True(w.Static(), "a watch that read nothing is not Static");
        var w2 = NewWatch(s.Get, (_, _) => { }, null);
        Assert.False(w2.Static(), "a watch reading a signal is Static");
        var e = NewEffect(() => Untrack((Func<int>)s.Get));
        Assert.True(e.Static(), "an effect that read only untracked is not Static");
        var e2 = NewEffect(() => s.Get());
        Assert.False(e2.Static(), "an effect reading a signal is Static");
        var a = NewAsync<int>();
        var e3 = NewEffect(() => a.Get());
        Assert.False(e3.Static(), "an effect waiting for an Async is Static");
        w.Dispose();
        w2.Dispose();
        e.Dispose();
        e2.Dispose();
        e3.Dispose();
    }
}
