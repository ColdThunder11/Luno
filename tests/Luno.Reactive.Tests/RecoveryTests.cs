// Ported from MyGo (MIT), internal/reactive/recovery_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class RecoveryTests
{
    internal static void Register()
    {
        Run("TestUntrackedReadInsideWatchBranch", TestUntrackedReadInsideWatchBranch);
        Run("TestCaughtMemoPanicRecovers", TestCaughtMemoPanicRecovers);
        Run("TestDisposeSurvivesChildCleanupPanic", TestDisposeSurvivesChildCleanupPanic);
        Run("TestCleanupRunsUntracked", TestCleanupRunsUntracked);
        Run("TestEffectCleanupPanicIsCaught", TestEffectCleanupPanicIsCaught);
        Run("TestSetClearReplaceWakeChangedKeys", TestSetClearReplaceWakeChangedKeys);
    }

    // A branch made by a watch's apply, as a Show's, is a component's body:
    // a read there is reported as untracked, as at the top.
    private static void TestUntrackedReadInsideWatchBranch()
    {
        var s = NewSignal(0);
        var show = NewSignal(true);
        int reports = 0;
        UntrackedRead = () => reports++;
        try
        {
            Root(() =>
            {
                NewWatch(show.Get, (on, _) =>
                {
                    var branch = NewOwner();
                    branch.Run(() => s.Get());
                }, (a, b) => a == b);
            });
            Assert.True(reports == 1, $"reads in a branch reported {reports} times, want 1");
            // Untrack still keeps it quiet.
            reports = 0;
            Root(() => Untrack(() => s.Get()));
            Assert.True(reports == 0, $"an untracked read reported {reports} times, want 0");
        }
        finally
        {
            UntrackedRead = null;
        }
    }

    // A memo whose computation panics in its turn of a flush, the panic taken
    // by an error boundary, computes again when what it read changes.
    private static void TestCaughtMemoPanicRecovers()
    {
        var a = NewSignal(0);
        var got = new List<int>();
        Root(() =>
        {
            var b = NewOwner();
            b.OnError(_ => { });
            b.Run(() =>
            {
                var m = NewMemo(() =>
                {
                    if (a.Get() == 1) throw new Exception("boom");
                    return a.Get() * 10;
                });
                NewEffect(() => got.Add(m.Get()));
            });
        });
        a.Set(1);
        a.Set(2);
        if (got.Count != 2 || got[1] != 20)
        {
            Assert.True(false, $"effect saw [{string.Join(" ", got)}], want [0 20]");
        }
    }

    // A child whose cleanup panics does not keep its siblings or its parent's
    // cleanups from going, and the parent ends disposed.
    private static void TestDisposeSurvivesChildCleanupPanic()
    {
        var parent = NewRoot();
        var ran = new List<string>();
        parent.Run(() =>
        {
            OnCleanup(() => ran.Add("parent"));
            var a = NewOwner();
            a.Run(() => OnCleanup(() => ran.Add("a")));
            var b = NewOwner();
            b.Run(() => OnCleanup(() => throw new Exception("boom")));
        });
        bool recovered = false;
        try
        {
            parent.Dispose();
        }
        catch (Exception r)
        {
            recovered = true;
            Assert.True(r.Message == "boom", $"recovered {r.Message}, want boom");
        }
        Assert.True(recovered, "recovered nothing, want boom");
        Assert.True(parent.Disposed, "the parent is not disposed");
        EqualSeq(["a", "parent"], ran, $"cleanups ran [{string.Join(" ", ran)}]");
    }

    // A cleanup that reads a signal, run as an effect disposes an owner,
    // subscribes the effect to nothing.
    private static void TestCleanupRunsUntracked()
    {
        var a = NewSignal(0);
        var other = NewSignal(0);
        int runs = 0;
        var branch = NewRoot();
        branch.Run(() => OnCleanup(() => other.Get()));
        Root(() =>
        {
            NewEffect(() =>
            {
                runs++;
                if (a.Get() == 1) branch.Dispose();
            });
        });
        a.Set(1);
        runs = 0;
        other.Set(1);
        Assert.True(runs == 0, $"the effect ran {runs} times for a signal only a cleanup read");
    }

    // A cleanup of an effect that panics goes to the effect's error boundary.
    private static void TestEffectCleanupPanicIsCaught()
    {
        var a = NewSignal(0);
        var caught = new List<object?>();
        Root(() =>
        {
            var b = NewOwner();
            b.OnError(err => caught.Add(err));
            b.Run(() =>
            {
                NewEffect(() =>
                {
                    if (a.Get() == 0)
                    {
                        OnCleanup(() => throw new Exception("boom"));
                    }
                });
            });
        });
        try
        {
            a.Set(1);
        }
        catch (Exception)
        {
            Assert.True(false, "the panic went on");
        }
        Assert.True(caught.Count == 1 && ((Exception)caught[0]!).Message == "boom",
            $"caught [{string.Join(" ", caught)}], want [boom]");
    }

    // Clearing or replacing a set wakes only the readers of keys that
    // changed, whatever other keys are followed.
    private static void TestSetClearReplaceWakeChangedKeys()
    {
        var s = NewSet(1, 2);
        var runs = new Dictionary<int, int>();
        Root(() =>
        {
            for (int k = 0; k < 5; k++)
            {
                var kk = k;
                NewEffect(() => { s.Has(kk); runs[kk] = runs.GetValueOrDefault(kk) + 1; });
            }
        });
        runs.Clear();
        s.Replace(2, 3);
        Assert.True(runs.GetValueOrDefault(1) == 1 && runs.GetValueOrDefault(2) == 0
            && runs.GetValueOrDefault(3) == 1 && runs.GetValueOrDefault(0) + runs.GetValueOrDefault(4) == 0,
            $"Replace woke [{string.Join(" ", runs)}]");
        runs.Clear();
        s.Clear();
        Assert.True(runs.GetValueOrDefault(2) == 1 && runs.GetValueOrDefault(3) == 1
            && runs.GetValueOrDefault(0) + runs.GetValueOrDefault(1) + runs.GetValueOrDefault(4) == 0,
            $"Clear woke [{string.Join(" ", runs)}]");
    }
}
