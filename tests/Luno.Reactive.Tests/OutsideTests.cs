// Ported from MyGo (MIT), internal/reactive/outside_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

internal static class OutsideTests
{
    internal static void Register()
    {
        Run("TestOutsideRunsReaders", TestOutsideRunsReaders);
        Run("TestOutsideUntrackAndBodies", TestOutsideUntrackAndBodies);
        Run("TestOutsideEnteredBodies", TestOutsideEnteredBodies);
        Run("TestOutsideBoundReads", TestOutsideBoundReads);
    }

    // UseOutside sets an outside value for the test, read with Read, and
    // returns the function telling of its changes and the owners of the
    // bodies that read it. Go names it useOutside.
    private static (Func<string> Read, Action Change, List<Owner> Bodies) UseOutside()
    {
        var reads = new AtomicU64();
        string lang = "en";
        var seen = new List<Owner>();
        var tell = Outside(reads, o => seen.Add(o));
        Cleanup(() => Outside(null, null));
        string Read()
        {
            reads.Add(1);
            return lang;
        }
        void Change()
        {
            lang = "de";
            tell?.Invoke();
        }
        return (Read, Change, seen);
    }

    // A memo or effect that reads the outside value runs again as it
    // changes; one that does not, and a memo read by one that does, do not.
    private static void TestOutsideRunsReaders()
    {
        var (read, change, _) = UseOutside();
        var plain = NewSignal(1);
        int said = 0, other = 0, outer = 0;
        var inner = NewMemo(() => { other++; return plain.Get(); });
        NewEffect(() => { said++; read(); });
        NewEffect(() => { outer++; inner.Get(); });
        // One that reads it only in a memo it makes depends on it, not the
        // memo's reader.
        int nestedOuter = 0, nestedInner = 0;
        NewEffect(() =>
        {
            nestedOuter++;
            NewEffect(() => { nestedInner++; read(); });
        });
        change();
        Assert.True(said == 2, $"the reader ran {said} times, want 2");
        Assert.True(other == 1 && outer == 1, $"what did not read it ran: memo {other}, effect {outer}");
        Assert.True(nestedOuter == 1 && nestedInner == 2,
            $"the effect making a reader ran {nestedOuter} times, the reader {nestedInner}");
    }

    // Untrack's reads make nothing depend on the value, and a body that
    // reads it is told of with its owner, its reads not its maker's.
    private static void TestOutsideUntrackAndBodies()
    {
        var (read, change, bodies) = UseOutside();
        int untracked = 0, maker = 0;
        NewEffect(() =>
        {
            untracked++;
            Untrack((Func<string>)read); // Go: Untrack(func() string { return read() })
        });
        Owner body = null!;
        NewEffect(() =>
        {
            maker++;
            body = NewOwner();
            body.Run(() => read());
        });
        if (bodies.Count != 1 || !ReferenceEquals(bodies[0], body))
        {
            Assert.True(false, $"bodies told of: {bodies.Count}, want the one run");
        }
        change();
        Assert.True(untracked == 1 && maker == 1,
            $"ran again: Untrack's reader {untracked} times, the body's maker {maker}");
    }

    // A body made in no other, entered with EnterBody, as a Show's branch
    // made as its condition changes, counts its reads of the outside value
    // as one Owner.Run runs does; one entered in an effect leaves them to the
    // effect, which runs again.
    private static void TestOutsideEnteredBodies()
    {
        var (read, change, bodies) = UseOutside();
        var o = NewRoot();
        o.Within(() =>
        {
            var b = EnterBody();
            read();
            ExitBody(b);
        });
        if (bodies.Count != 1 || !ReferenceEquals(bodies[0], o))
        {
            Assert.True(false, $"a body entered in no other was told of: {bodies.Count}");
        }
        bodies.Clear();
        int runs = 0;
        NewEffect(() =>
        {
            runs++;
            var b = EnterBody();
            read();
            ExitBody(b);
        });
        change();
        Assert.True(bodies.Count == 0 && runs == 2,
            $"a body entered in an effect: told of {bodies.Count} times, the effect ran {runs} times");
    }

    // A body's read it bound (BindOutside) is no reason to make it anew, one
    // it did not bind is, and a read made before it is none of its own.
    private static void TestOutsideBoundReads()
    {
        var (read, _, bodies) = UseOutside();
        ulong Reads() => Rt.OutReads.Read();
        var o = NewRoot();
        o.Run(() =>
        {
            read();
            if (!BindOutside(Reads()))
            {
                Assert.True(false, "the body's read was not bound");
            }
            if (BindOutside(Reads()))
            {
                Assert.True(false, "one read was bound twice");
            }
        });
        Assert.True(bodies.Count == 0, $"a body that bound its read was told of: {bodies.Count}");
        o.Run(() =>
        {
            read();
            read();
            BindOutside(Reads());
        });
        Assert.True(bodies.Count == 1, $"a body with a read it did not bind was told of {bodies.Count} times");
        read();
        ulong before = Reads();
        o.Run(() =>
        {
            if (BindOutside(before))
            {
                Assert.True(false, "a read made before the body was bound as its own");
            }
        });
        if (BindOutside(Reads()))
        {
            Assert.True(false, "a read outside any body was bound");
        }
    }
}
