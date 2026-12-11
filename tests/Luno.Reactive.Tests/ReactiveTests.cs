// Ported from MyGo (MIT), internal/reactive/reactive_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class ReactiveTests
{
    internal static void Register()
    {
        Run("TestEffectRunsOnChange", TestEffectRunsOnChange);
        Run("TestDiamondIsGlitchFree", TestDiamondIsGlitchFree);
        Run("TestMemoCutsOff", TestMemoCutsOff);
        Run("TestMemoIsLazy", TestMemoIsLazy);
        Run("TestDynamicDependencies", TestDynamicDependencies);
        Run("TestBatch", TestBatch);
        Run("TestDisposeStopsAndCleansUp", TestDisposeStopsAndCleansUp);
        Run("TestOwnerRunsBeforeWhatItOwns", TestOwnerRunsBeforeWhatItOwns);
        Run("TestEffectWritesCascade", TestEffectWritesCascade);
        Run("TestEffectsThatWakeEachOtherPanic", TestEffectsThatWakeEachOtherPanic);
        Run("TestUntrackedReadIsReported", TestUntrackedReadIsReported);
        Run("TestBindWritesOnlyChanges", TestBindWritesOnlyChanges);
        Run("TestSteadyWritesAllocateNothing", TestSteadyWritesAllocateNothing);
        Run("TestRereadMakesNoLink", TestRereadMakesNoLink);
        Run("TestSelectorWakesTwo", TestSelectorWakesTwo);
    }

    private static void TestEffectRunsOnChange()
    {
        var s = NewSignal(1);
        var seen = new List<int>();
        Root(() => NewEffect(() => seen.Add(s.Get())));
        s.Set(2);
        s.Set(2); // equal: wakes nothing
        s.Set(3);
        EqualSeq([1, 2, 3], seen, $"effect saw [{string.Join(" ", seen)}]");
    }

    // A diamond runs its effect once per write, and the effect never sees one
    // side updated and the other not.
    private static void TestDiamondIsGlitchFree()
    {
        var a = NewSignal(1);
        int bRuns = 0, cRuns = 0;
        var seen = new List<string>();
        Root(() =>
        {
            var b = NewMemo(() => { bRuns++; return a.Get() * 2; });
            var c = NewMemo(() => { cRuns++; return a.Get() * 3; });
            NewEffect(() => seen.Add(new string('x', b.Get() + c.Get())));
        });
        a.Set(2);
        if (seen.Count != 2 || seen[1].Length != 10)
        {
            Assert.True(false, $"effect saw {seen.Count} runs, last {seen[^1].Length}, want 2 runs, last 10");
        }
        if (bRuns != 2 || cRuns != 2)
        {
            Assert.True(false, $"memos computed {bRuns} and {cRuns} times, want 2 each");
        }
    }

    // A memo whose value does not change stops what reads it from running.
    private static void TestMemoCutsOff()
    {
        var n = NewSignal(1);
        int runs = 0;
        Root(() =>
        {
            var odd = NewMemo(() => n.Get() % 2 == 1);
            NewEffect(() => { odd.Get(); runs++; });
        });
        n.Set(3);
        n.Set(5);
        Assert.True(runs == 1, $"effect ran {runs} times, want 1");
        n.Set(4);
        Assert.True(runs == 2, $"effect ran {runs} times after the memo changed, want 2");
    }

    private static void TestMemoIsLazy()
    {
        var n = NewSignal(1);
        int computed = 0;
        var m = NewMemo(() => { computed++; return n.Get() + 1; });
        Assert.True(computed == 0, "memo computed before it was read");
        n.Set(2);
        n.Set(3);
        int got = m.Get();
        Assert.True(got == 4 && computed == 1, $"memo = {got} after {computed} computations, want 4 after 1");
        m.Get();
        Assert.True(computed == 1, "memo computed again with nothing changed");
    }

    // An effect follows what it reads in its last run only.
    private static void TestDynamicDependencies()
    {
        var useA = NewSignal(true);
        var a = NewSignal(0);
        var b = NewSignal(0);
        int runs = 0;
        Root(() =>
        {
            NewEffect(() =>
            {
                runs++;
                if (useA.Get()) a.Get();
                else b.Get();
            });
        });
        useA.Set(false);
        runs = 0;
        a.Set(1);
        Assert.True(runs == 0, "effect ran for a signal it no longer reads");
        b.Set(1);
        Assert.True(runs == 1, $"effect ran {runs} times for the signal it reads, want 1");
    }

    private static void TestBatch()
    {
        var a = NewSignal(0);
        var b = NewSignal(0);
        int runs = 0;
        Root(() => NewEffect(() => { a.Get(); b.Get(); runs++; }));
        Batch(() =>
        {
            a.Set(1);
            b.Set(1);
            a.Set(2);
        });
        Assert.True(runs == 2, $"effect ran {runs} times, want 2 (once made, once for the batch)");
    }

    private static void TestDisposeStopsAndCleansUp()
    {
        var s = NewSignal(0);
        var log = new List<string>();
        var o = NewOwner();
        o.Run(() =>
        {
            OnCleanup(() => log.Add("first"));
            NewEffect(() =>
            {
                s.Get();
                OnCleanup(() => log.Add("effect"));
            });
            OnCleanup(() => log.Add("second"));
        });
        s.Set(1); // the effect's cleanup runs before it runs again
        o.Dispose();
        s.Set(2);
        EqualSeq(["effect", "effect", "second", "first"], log, $"cleanups ran as [{string.Join(" ", log)}]");
        Assert.True(s.N.Subs == null, "a disposed effect is still subscribed");
    }

    // What an effect made goes before it runs again, as a Show's branch goes
    // when its condition changes, and does not run for the change that made
    // its parent dispose of it.
    private static void TestOwnerRunsBeforeWhatItOwns()
    {
        var show = NewSignal(true);
        var inner = new List<bool>();
        Root(() =>
        {
            NewEffect(() =>
            {
                if (show.Get())
                {
                    NewEffect(() => inner.Add(show.Get()));
                }
            });
        });
        show.Set(false);
        EqualSeq([true], inner, $"inner effect saw [{string.Join(" ", inner)}]: it ran after its parent disposed of it");
    }

    // An effect's write wakes other effects in the same flush.
    private static void TestEffectWritesCascade()
    {
        var a = NewSignal(0);
        var b = NewSignal(0);
        var seen = new List<int>();
        Root(() =>
        {
            NewEffect(() => b.Set(a.Get() * 10));
            NewEffect(() => seen.Add(b.Get()));
        });
        a.Set(1);
        EqualSeq([0, 10], seen, $"effect saw [{string.Join(" ", seen)}]");
    }

    private static void TestEffectsThatWakeEachOtherPanic()
    {
        var s = NewSignal(0);
        bool panicked = false;
        try
        {
            Root(() => NewEffect(() => s.Set(s.Get() + 1)));
            s.Set(100);
        }
        catch (Exception)
        {
            panicked = true;
        }
        Assert.True(panicked, "no panic");
    }

    private static void TestUntrackedReadIsReported()
    {
        var s = NewSignal(0);
        int reports = 0;
        UntrackedRead = () => reports++;
        try
        {
            Root(() =>
            {
                s.Get();  // a component's body: reported
                s.Peek(); // meant
                Untrack(() => s.Get());
                NewEffect(() => s.Get()); // tracked
            });
            s.Get(); // no owner: an event handler
            Assert.True(reports == 1, $"{reports} untracked reads reported, want 1");
        }
        finally
        {
            UntrackedRead = null;
        }
    }

    private static void TestBindWritesOnlyChanges()
    {
        var n = NewSignal(1);
        var writes = new List<bool>();
        Root(() =>
        {
            Bind(() => n.Get() > 2, v => writes.Add(v));
        });
        n.Set(2);
        n.Set(3);
        n.Set(4);
        EqualSeq([false, true], writes, $"binding wrote [{string.Join(" ", writes)}]");
    }

    // A steady graph reuses its links: a write allocates nothing.
    private static void TestSteadyWritesAllocateNothing()
    {
        var a = NewSignal(0);
        Root(() =>
        {
            var b = NewMemo(() => a.Get() + 1);
            NewEffect(() => { a.Get(); b.Get(); });
        });
        int links = ReadStats().Links;
        int i = 0;
        long allocs = AllocBytesPerRun(100, () => { i++; a.Set(i); });
        Assert.True(allocs == 0, $"a write allocated {allocs} bytes, want 0");
        int n = ReadStats().Links - links;
        Assert.True(n == 0, $"writes made {n} links, want 0");
    }

    // Reading a source again after a memo computed in between makes no second
    // link.
    private static void TestRereadMakesNoLink()
    {
        var a = NewSignal(0);
        var b = NewSignal(0);
        Root(() =>
        {
            var m = NewMemo(() => b.Get());
            NewEffect(() => { a.Get(); m.Get(); a.Get(); });
        });
        int n = LinksOf(a.N);
        Assert.True(n == 1, $"a has {n} subscribers, want 1");
    }

    private static void TestSelectorWakesTwo()
    {
        var selected = NewSignal(0);
        var runs = new int[10];
        var marks = new bool[10];
        Selector<int> sel = null!;
        var o = Root(() =>
        {
            sel = NewSelector<int>(selected);
            for (int i = 0; i < marks.Length; i++)
            {
                var ii = i;
                NewEffect(() => { runs[ii]++; marks[ii] = sel.Is(ii); });
            }
        });
        selected.Set(3);
        selected.Set(7);
        for (int i = 0; i < runs.Length; i++)
        {
            int want = 1;
            if (i == 0 || i == 3 || i == 7) want = 2;
            if (i == 3) want = 3;
            Assert.True(runs[i] == want, $"row {i} ran {runs[i]} times, want {want}");
        }
        Assert.True(marks[7] && !marks[3] && !marks[0], $"marks [{string.Join(" ", marks)}], want only 7");
        o.Dispose();
        Assert.True(sel.Entries.Count == 0, $"{sel.Entries.Count} entries left after the rows went");
    }
}
