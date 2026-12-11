// Ported from MyGo (MIT), internal/reactive/set_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class SetTests
{
    internal static void Register()
    {
        Run("TestSetWakesTheKeysThatChange", TestSetWakesTheKeysThatChange);
        Run("TestSetForgetsKeysNoOneReads", TestSetForgetsKeysNoOneReads);
    }

    private static void TestSetWakesTheKeysThatChange()
    {
        var s = NewSet(1, 2);
        var runs = new Dictionary<int, int>();
        var got = new Dictionary<int, bool>();
        var o = NewOwner();
        int lens = 0;
        o.Run(() =>
        {
            for (int k = 0; k < 5; k++)
            {
                var kk = k;
                Bind(() => { runs[kk] = runs.GetValueOrDefault(kk) + 1; return s.Has(kk); },
                    v => got[kk] = v);
            }
            NewEffect(() => { s.Len(); lens++; });
        });
        Cleanup(o.Dispose);
        runs.Clear();
        s.Add(3);
        Assert.True(runs.GetValueOrDefault(3) == 1 && runs.Count == 1
            && got.GetValueOrDefault(3) && lens == 2,
            $"adding 3 ran [{string.Join(" ", runs)}], len ran {lens}");
        runs.Clear();
        s.Add(3); // already in: nothing
        s.Replace(2, 4);
        Assert.True(runs.GetValueOrDefault(1) == 1 && runs.GetValueOrDefault(3) == 1
            && runs.GetValueOrDefault(4) == 1 && runs.GetValueOrDefault(2) == 0
            && !got.GetValueOrDefault(1) && got.GetValueOrDefault(4),
            $"replacing ran [{string.Join(" ", runs)}], got [{string.Join(" ", got)}]");
        runs.Clear();
        Assert.True(s.Clear() && runs.GetValueOrDefault(2) == 1 && runs.GetValueOrDefault(4) == 1
            && runs.Count == 2 && s.PeekLen() == 0,
            $"clearing ran [{string.Join(" ", runs)}]");
        s.Toggle(0);
        var k1 = s.PeekKeys();
        EqualSeq([0], k1, $"keys [{string.Join(" ", k1)}]");
        Assert.True(got.GetValueOrDefault(0), "the reader of 0 did not run");
    }

    private static void TestSetForgetsKeysNoOneReads()
    {
        var s = NewSet<int>();
        var o = NewOwner();
        o.Run(() =>
        {
            for (int k = 0; k < 100; k++)
            {
                var kk = k;
                Bind(() => s.Has(kk), _ => { });
            }
        });
        Assert.True(s.Entries.Count == 100, $"{s.Entries.Count} entries");
        o.Dispose();
        Assert.True(s.Entries.Count == 0, $"{s.Entries.Count} entries after their readers went");
    }
}
