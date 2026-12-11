// Ported from MyGo (MIT), internal/reactive/robust_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class RobustTests
{
    internal static void Register()
    {
        Run("TestPanickingEffectLosesNoUpdate", TestPanickingEffectLosesNoUpdate);
        Run("TestPanickingMemoRetries", TestPanickingMemoRetries);
        Run("TestDisposedMemoStaysDisposed", TestDisposedMemoStaysDisposed);
        Run("TestEffectDisposingItselfLeaksNothing", TestEffectDisposingItselfLeaksNothing);
        Run("TestMemoWritingIsNoCycle", TestMemoWritingIsNoCycle);
        Run("TestSelectorDoesNotTear", TestSelectorDoesNotTear);
        Run("TestSelectorRerunAllocatesNothing", TestSelectorRerunAllocatesNothing);
        Run("TestOwnerDropsWhatWent", TestOwnerDropsWhatWent);
        Run("TestDisposedOwnerMakesNothingLive", TestDisposedOwnerMakesNothingLive);
        Run("TestUnchangedMemoStopsTheChange", TestUnchangedMemoStopsTheChange);
        Run("TestMemoPulledEarlyStillNotifies", TestMemoPulledEarlyStillNotifies);
    }

    // An effect that panics loses no update of the others its flush runs.
    private static void TestPanickingEffectLosesNoUpdate()
    {
        var s = NewSignal(0);
        int got = 0;
        Root(() =>
        {
            NewEffect(() =>
            {
                if (s.Get() == 1) throw new Exception("boom");
            });
            NewEffect(() => got = s.Get());
        });
        try
        {
            s.Set(1);
        }
        catch
        {
            // recovered
        }
        s.Set(2);
        Assert.True(got == 2, $"the second effect saw {got}, want 2");
    }

    // A memo whose computation panics computes again when read again, with
    // what it read before still followed.
    private static void TestPanickingMemoRetries()
    {
        var a = NewSignal(0);
        var m = NewMemo(() =>
        {
            if (a.Get() == 1) throw new Exception("boom");
            return a.Get() * 10;
        });
        m.Get();
        try
        {
            a.Set(1);
            m.Get();
        }
        catch
        {
            // recovered
        }
        a.Set(2);
        int got = m.Get();
        Assert.True(got == 20, $"memo = {got} after its computation panicked and a changed, want 20");
    }

    // A disposed memo neither computes again nor follows its sources, even
    // read by an effect outside its owner.
    private static void TestDisposedMemoStaysDisposed()
    {
        var a = NewSignal(0);
        var branch = NewRoot();
        Memo<int> m = null!;
        int computes = 0;
        branch.Run(() => m = NewMemo(() => { computes++; return a.Get(); }));
        Root(() =>
        {
            NewEffect(() =>
            {
                if (a.Get() == 1) branch.Dispose();
            });
            var inner = NewOwner();
            inner.Run(() => NewEffect(() => m.Get()));
        });
        computes = 0;
        a.Set(1);
        Assert.True(computes == 0, $"a disposed memo computed {computes} times");
        for (Link? l = a.N.Subs; l != null; l = l.NextSub)
        {
            if (ReferenceEquals(l.Obs, m.N))
            {
                Assert.True(false, "a disposed memo still follows its source");
            }
        }
    }

    // An effect disposed while it runs keeps none of what it read after.
    private static void TestEffectDisposingItselfLeaksNothing()
    {
        var a = NewSignal(0);
        var b = NewSignal(0);
        var o = NewOwner();
        o.Run(() =>
        {
            NewEffect(() =>
            {
                if (a.Get() == 1)
                {
                    o.Dispose();
                    b.Get();
                }
            });
        });
        a.Set(1);
        int n = Subscribers(b.N);
        Assert.True(n == 0, $"b has {n} readers after its only one went");
        n = Subscribers(a.N);
        Assert.True(n == 0, $"a has {n} readers after its only one went");
    }

    // A memo that writes a signal an effect reading the memo reads is no
    // cycle: the write waits for the computations to end.
    private static void TestMemoWritingIsNoCycle()
    {
        var a = NewSignal(0);
        var side = NewSignal(0);
        var seen = new List<int>();
        Root(() =>
        {
            var m = NewMemo(() => { int v = a.Get(); side.Set(v); return v * 2; });
            NewEffect(() => seen.Add(side.Get() + m.Get()));
        });
        a.Set(1);
        int last = seen[^1];
        Assert.True(last == 3, $"effect saw [{string.Join(" ", seen)}], want it to end at 3");
    }

    // What reads a source and a selector's answer of it sees them agree, and
    // runs once. Go binds a [2]any, compared whole; here a tuple of the two
    // values is compared instead.
    private static void TestSelectorDoesNotTear()
    {
        var src = NewSignal(0);
        var seen = new List<(int, bool)>();
        Root(() =>
        {
            Selector<int> s = null!;
            var inner = NewOwner();
            inner.Run(() => s = NewSelector<int>(src));
            Bind(() => (src.Get(), s.Is(1)), v => seen.Add(v));
        });
        seen.Clear();
        src.Set(1);
        EqualSeq([(1, true)], seen, $"wrote [{string.Join(" ", seen)}], want [[1 True]] once");
    }

    // A selector's reader running again for another reason allocates
    // nothing: its entry stays.
    private static void TestSelectorRerunAllocatesNothing()
    {
        var src = NewSignal(0);
        var other = NewSignal(0);
        Root(() =>
        {
            var s = NewSelector<int>(src);
            Bind(() => { other.Get(); return s.Is(5); }, _ => { });
        });
        int i = 0;
        long n = AllocBytesPerRun(100, () => { i++; other.Set(i); });
        Assert.True(n == 0, $"a rerun allocated {n} bytes");
    }

    // An owner of things that go on their own keeps no more of them than it
    // has live.
    private static void TestOwnerDropsWhatWent()
    {
        var s = NewSignal(0);
        var o = Root(() => { });
        o.Run(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                var c = NewOwner();
                c.Run(() => Bind(s.Get, _ => { }));
                c.Dispose();
                var e = NewEffect(() => s.Get());
                e.Dispose();
            }
        });
        int n = o.Owned.Count;
        Assert.True(n <= 64, $"the owner holds {n} things after 2,000 went");
        n = Subscribers(s.N);
        Assert.True(n == 0, $"s has {n} readers after they all went");
    }

    // What is made with a disposed owner is disposed: it does not run.
    private static void TestDisposedOwnerMakesNothingLive()
    {
        var a = NewSignal(0);
        var o = NewOwner();
        o.Dispose();
        int runs = 0;
        o.Run(() => NewEffect(() => { a.Get(); runs++; }));
        a.Set(1);
        Assert.True(runs == 0, $"an effect made with a disposed owner ran {runs} times");
    }

    // A memo whose value does not change runs none of its readers, and
    // checks them in no time: the change stops at it.
    private static void TestUnchangedMemoStopsTheChange()
    {
        var theme = NewSignal(0);
        int runs = 0;
        Root(() =>
        {
            var dark = NewMemo(() => theme.Get() > 5);
            for (int i = 0; i < 1000; i++)
            {
                Bind(() => { runs++; return dark.Get(); }, _ => { });
            }
        });
        runs = 0;
        var before = ReadStats();
        theme.Set(1);
        Assert.True(runs == 0, $"{runs} readers ran for a memo that did not change");
        int d = ReadStats().Effects - before.Effects;
        Assert.True(d == 0, $"{d} effects ran");
        theme.Set(10);
        Assert.True(runs == 1000, $"{runs} readers ran for a memo that changed, want 1000");
    }

    // A memo read by an effect at a shallower depth than the memo's readers,
    // computed by that read, still tells them it changed.
    private static void TestMemoPulledEarlyStillNotifies()
    {
        var a = NewSignal(0);
        int deep = 0;
        Root(() =>
        {
            Memo<int> m = null!;
            var inner = NewOwner();
            inner.Run(() =>
            {
                m = NewMemo(() => a.Get() * 2);
                var deeper = NewOwner();
                deeper.Run(() => NewEffect(() => deep = m.Get()));
            });
            NewEffect(() => { a.Get(); m.Get(); });
        });
        a.Set(3);
        Assert.True(deep == 6, $"the deeper reader saw {deep}, want 6");
    }
}
