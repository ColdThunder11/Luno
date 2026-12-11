// Ported from MyGo (MIT), internal/reactive: the helpers the test files
// share, and the test-local types the store's tests use.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;

namespace Luno.Reactive.Tests;

internal static class Helpers
{
    private static readonly List<Owner> Roots = [];
    private static readonly List<Action> Cleanups = [];

    // Run runs a test body under Test.Run, and disposes the owners made
    // under Root and runs the cleanups made under Cleanup when it ends, as
    // Go's t.Cleanup does. It is named Run, not Register, so that the test
    // classes' Register methods may call it unqualified.
    internal static void Run(string name, Action body) =>
        Test.Run(name, () =>
        {
            try
            {
                body();
            }
            finally
            {
                Finish();
            }
        });

    // Root runs fn under a new root owner, and disposes it when the test
    // ends.
    internal static Owner Root(Action fn)
    {
        var o = NewOwner();
        Roots.Add(o);
        o.Run(fn);
        return o;
    }

    // Cleanup runs fn when the test ends: Go's t.Cleanup.
    internal static void Cleanup(Action fn) => Cleanups.Add(fn);

    private static void Finish()
    {
        for (int i = Cleanups.Count - 1; i >= 0; i--) Cleanups[i]();
        Cleanups.Clear();
        for (int i = Roots.Count - 1; i >= 0; i--) Roots[i].Dispose();
        Roots.Clear();
    }

    // Follow counts the runs of effects reading what it is given. Go names
    // it follow.
    internal static void Follow<T>(Action bump, Func<T> read) =>
        NewEffect(() =>
        {
            read();
            bump();
        });

    // AllocBytesPerRun returns how many bytes one run of body allocates,
    // after one warm-up run: Go's testing.AllocsPerRun, in bytes instead
    // of allocations.
    internal static long AllocBytesPerRun(int runs, Action body)
    {
        body();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < runs; i++) body();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // EqualSeq asserts that got holds exactly want.
    internal static void EqualSeq<T>(T[] want, IReadOnlyList<T> got, string message)
    {
        if (got.Count != want.Length)
        {
            Assert.True(false, $"{message}: expected {want.Length} entries, got {got.Count}");
        }
        for (int i = 0; i < want.Length; i++)
        {
            if (!EqualityComparer<T>.Default.Equals(want[i], got[i]))
            {
                Assert.True(false, $"{message}: at {i}, expected {want[i]}, got {got[i]}");
            }
        }
    }

    // Subscribers counts the readers of n. Go names it subscribers, in
    // robust_test.go.
    internal static int Subscribers(GNode n)
    {
        int c = 0;
        for (Link? l = n.Subs; l != null; l = l.NextSub) c++;
        return c;
    }

    // LinksOf counts the readers of n. Go names it linksOf, in
    // reactive_test.go.
    internal static int LinksOf(GNode n) => Subscribers(n);

    // DepsOf counts the sources n read. Go names it depsOf, in
    // states_test.go.
    internal static int DepsOf(GNode n)
    {
        int c = 0;
        for (Link? l = n.Deps; l != null; l = l.NextDep) c++;
        return c;
    }
}

// Boundary records what an owner's boundary is told. Go declares it in
// async_test.go, and the states, recovery and features tests share it.
internal sealed class BoundaryRecorder
{
    internal readonly List<object?> Fails = [];
    internal int Recovers, Waits, Readies;
    internal readonly List<Node> Failed = [];
    internal readonly List<Node> Recovered = [];

    internal void Set(Owner o) =>
        o.SetBoundary(new Boundary
        {
            Fail = (n, err) => { Fails.Add(err); Failed.Add(n); },
            Recover = n => { Recovers++; Recovered.Add(n); },
            Wait = _ => Waits++,
            Ready = _ => Readies++,
        });
}

// The types the store's tests hold: Go declares them in store_test.go,
// where their fields are compared whole (==) or pointed to. Record is a
// record of a list, whose identity a Reconcile keeps; the settings are
// compared whole.

// StoreTodo is Go's storeTodo, a record of a list.
internal sealed class StoreTodo
{
    public int Id;
    public string Title = "";
    public bool Done;

    public bool Equals(StoreTodo? o) =>
        o != null && Id == o.Id && Title == o.Title && Done == o.Done;

    public override bool Equals(object? o) => o is StoreTodo t && Equals(t);

    public override int GetHashCode() => HashCode.Combine(Id, Title, Done);

    // Clone returns a copy of the record, for a store of it to snapshot
    // what was told: Go's storeTodo is a value, whose snap is a copy.
    public StoreTodo Clone() => new() { Id = Id, Title = Title, Done = Done };
}

// StoreSettings is Go's storeSettings, a value compared whole: a C#
// struct, so that a store's snapshot of it is a copy, as Go's is, and an
// edit in place in a draft changes what was told.
internal struct StoreSettings : IEquatable<StoreSettings>
{
    public string Theme;
    public int Size;

    public StoreSettings(string theme, int size)
    {
        Theme = theme;
        Size = size;
    }

    public bool Equals(StoreSettings o) => Theme == o.Theme && Size == o.Size;

    public override bool Equals(object? o) => o is StoreSettings s && Equals(s);

    public override int GetHashCode() => HashCode.Combine(Theme, Size);
}

// StoreModel is Go's storeModel, the root the fields are parts of.
internal sealed class StoreModel
{
    public string Name = "";
    public StoreSettings Settings = new();
    public StoreTodo[] Todos = [];
    public StoreSettings? Owner;
}
