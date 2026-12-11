// Ported from MyGo (MIT), internal/reactive/store_test.go.

using System;
using System.Collections.Generic;
using Luno.Testing;
using static Luno.Reactive.Reactive;
using static Luno.Reactive.Tests.Helpers;

namespace Luno.Reactive.Tests;

// The parts the tests find in the model: Go writes them as closures
// returning pointers; C#'s lambdas cannot return by reference, so they
// are methods (see StorePart).
internal static class StoreParts
{
    internal static ref StoreSettings PartSettings(ref StoreModel m) => ref m.Settings;

    internal static ref string PartSettingsTheme(ref StoreModel m) => ref m.Settings.Theme;

    internal static ref string PartTheme(ref StoreSettings s) => ref s.Theme;

    internal static ref StoreSettings? PartOwner(ref StoreModel m) => ref m.Owner;

    internal static ref StoreTodo PartFirstTodo(ref StoreModel m) => ref m.Todos[0];

    internal static ref string PartName(ref StoreModel m) => ref m.Name;

    internal static ref StoreTodo PartRow0(ref StoreTodo[] l) => ref l[0];

    internal static ref StoreTodo PartRow1(ref StoreTodo[] l) => ref l[1];

    // How the tests tell entries and their keys: Go's id, ==, and the
    // copy a pointer's contents take, which reflection gave it.
    internal static int TodoId(StoreTodo t) => t.Id;

    internal static bool TodoEqual(StoreTodo a, StoreTodo b) => a.Equals(b);

    internal static void CopyTodo(StoreTodo o, StoreTodo n)
    {
        o.Id = n.Id;
        o.Title = n.Title;
        o.Done = n.Done;
    }
}

internal static class StoreTests
{
    private static int _allocN;

    internal static void Register()
    {
        Run("TestStoreUpdateWakesChangedParts", TestStoreUpdateWakesChangedParts);
        Run("TestStoreFieldUpdate", TestStoreFieldUpdate);
        Run("TestStorePointerPart", TestStorePointerPart);
        Run("TestStoreReadsAndWritesReported", TestStoreReadsAndWritesReported);
        Run("TestReconcile", TestReconcile);
        Run("TestReconcileInStore", TestReconcileInStore);
        Run("TestStoreItem", TestStoreItem);
        Run("TestStoreUpdateAllocatesNothing", TestStoreUpdateAllocatesNothing);
        Run("TestStoreFieldsGoWithOwners", TestStoreFieldsGoWithOwners);
    }

    // An Update wakes only the readers of the parts that changed, once,
    // however many parts it changed.
    private static void TestStoreUpdateWakesChangedParts()
    {
        var st = NewStore(new StoreModel { Name = "a", Settings = new StoreSettings("light", 12) },
            StoreKind<StoreModel>.DeepKind());
        int themeRuns = 0, sizeRuns = 0, nameRuns = 0, bothRuns = 0;
        int memos = 0;
        Root(() =>
        {
            var set = st.Field(StoreParts.PartSettings, StoreKind<StoreSettings>.FlatKind());
            var theme = set.Select(s => { memos++; return s.Theme; });
            var size = set.Select(s => s.Size);
            var name = st.Select(m => m.Name);
            Follow(() => themeRuns++, theme.Get);
            Follow(() => sizeRuns++, size.Get);
            Follow(() => nameRuns++, name.Get);
            Follow(() => bothRuns++, () => theme.Get().Length + size.Get());
        });
        memos = 0;
        st.Update((ref StoreModel m) => m.Settings.Size = 14);
        if (themeRuns != 1 || sizeRuns != 2 || nameRuns != 1 || bothRuns != 2)
        {
            Assert.True(false, $"size changed: theme ran {themeRuns}, size {sizeRuns}, name {nameRuns}, both {bothRuns}; want 1, 2, 1, 2");
        }
        if (memos != 1)
        {
            Assert.True(false, $"the theme's Select computed {memos} times, want 1 (its node changed, its value did not)");
        }
        // Two parts in one Update: what reads both runs once.
        st.Update((ref StoreModel m) =>
        {
            m.Settings.Size = 15;
            m.Settings.Theme = "dark";
        });
        if (themeRuns != 2 || bothRuns != 3)
        {
            Assert.True(false, $"both changed: theme ran {themeRuns}, both {bothRuns}; want 2, 3");
        }
        // Nothing the settings hold: their Selects do not even compute.
        memos = 0;
        st.Update((ref StoreModel m) => m.Name = "b");
        if (memos != 0 || nameRuns != 2 || sizeRuns != 3)
        {
            Assert.True(false, $"name changed: theme computed {memos}, name ran {nameRuns}, size {sizeRuns}; want 0, 2, 3");
        }
        // An Update changing nothing wakes nothing.
        st.Update((ref StoreModel m) => { });
        if (themeRuns != 2 || sizeRuns != 3 || nameRuns != 2 || bothRuns != 3)
        {
            Assert.True(false, "an Update changing nothing ran effects");
        }
    }

    // A part's own Update writes the store: the parts it overlaps, and the
    // readers of the whole, follow.
    private static void TestStoreFieldUpdate()
    {
        var st = NewStore(new StoreModel { Settings = new StoreSettings("light", 0) },
            StoreKind<StoreModel>.DeepKind());
        Store<string> set = null!, theme = null!;
        int setRuns = 0, themeRuns = 0, rootRuns = 0, sizeRuns = 0;
        Root(() =>
        {
            var s = st.Field(StoreParts.PartSettings, StoreKind<StoreSettings>.FlatKind());
            theme = st.Field(StoreParts.PartSettingsTheme, StoreKind<string>.FlatKind());
            set = s.Field(StoreParts.PartTheme, StoreKind<string>.FlatKind());
            Follow(() => setRuns++, set.Get);
            Follow(() => themeRuns++, theme.Get);
            Follow(() => sizeRuns++, s.Select(x => x.Size).Get);
            Follow(() => rootRuns++, st.Select(m => m.Settings.Theme).Get);
        });
        set.Update((ref string v) => v = "dark");
        if (setRuns != 2 || themeRuns != 2 || rootRuns != 2 || sizeRuns != 1)
        {
            Assert.True(false, $"runs {setRuns} {themeRuns} {rootRuns} {sizeRuns}, want 2 2 2 1");
        }
        string got = st.Peek().Settings.Theme;
        Assert.True(got == "dark", $"the store holds {got}, want dark");
        theme.Set("dim");
        if (setRuns != 3 || themeRuns != 3 || rootRuns != 3)
        {
            Assert.True(false, $"runs {setRuns} {themeRuns} {rootRuns}, want 3 3 3");
        }
    }

    // A pointer to a flat value is compared by what it points to: editing it
    // in place in a draft wakes its readers.
    private static void TestStorePointerPart()
    {
        var st = NewStore(new StoreModel { Owner = new StoreSettings("a", 0) },
            StoreKind<StoreModel>.DeepKind());
        int runs = 0;
        Store<StoreSettings?> owner = null!;
        Root(() =>
        {
            owner = st.Field(StoreParts.PartOwner, StoreKind<StoreSettings?>.FlatKind());
            Follow(() => runs++, owner.Get);
        });
        st.Update((ref StoreModel m) =>
        {
            var v = m.Owner!.Value;
            v.Theme = "b";
            m.Owner = v;
        });
        Assert.True(runs == 2, $"edited in place: ran {runs}, want 2");
        st.Update((ref StoreModel m) => m.Name = "x");
        Assert.True(runs == 2, $"unchanged: ran {runs}, want 2");
        st.Update((ref StoreModel m) => m.Owner = null);
        Assert.True(runs == 3, $"nil: ran {runs}, want 3");
    }

    // Reads in a component's body are reported, as a signal's; a write in
    // one, or in an effect, too; and a part a view reads changed outside
    // Update is reported as the next Update starts.
    private static void TestStoreReadsAndWritesReported()
    {
        var st = NewStore(new StoreModel { Todos = [new StoreTodo { Id = 1, Title = "a" }] },
            StoreKind<StoreModel>.DeepKind());
        int reads = 0, writes = 0, stray = 0;
        UntrackedRead = () => reads++;
        WriteInOwnedScope = () => writes++;
        StoreWrittenOutside = () => stray++;
        try
        {
            Store<StoreTodo> first = null!;
            Root(() =>
            {
                st.Get();  // read once: reported
                st.Peek(); // meant
                first = st.Field(StoreParts.PartFirstTodo, StoreKind<StoreTodo>.FlatKind(v => v.Clone()));
                NewEffect(() => first.Get());
                st.Update((ref StoreModel m) => m.Name = "body"); // reported
            });
            if (reads != 1 || writes != 1)
            {
                Assert.True(false, $"{reads} reads and {writes} writes reported, want 1 and 1");
            }
            // A slice that Peek handed out, written: nothing is told...
            st.Peek().Todos[0].Title = "stray";
            if (stray != 0)
            {
                Assert.True(false, "reported before an Update");
            }
            // ...until the next Update finds it.
            st.Update((ref StoreModel m) => m.Name = "handler");
            Assert.True(stray == 1, $"{stray} stray writes reported, want 1");
            st.Update((ref StoreModel m) => m.Name = "again");
            Assert.True(stray == 1, $"{stray} stray writes reported after the Update told them, want 1");
        }
        finally
        {
            UntrackedRead = null;
            WriteInOwnedScope = null;
            StoreWrittenOutside = null;
        }
    }

    // Reconcile keeps the identity of the entries whose keys stay, and of
    // the slice when nothing changed; ReconcileByIndex matches by position.
    private static void TestReconcile()
    {
        var a = new StoreTodo { Id = 1, Title = "a" };
        var b = new StoreTodo { Id = 2, Title = "b" };
        var c = new StoreTodo { Id = 3, Title = "c" };
        StoreTodo[] list = [a, b, c];
        var before = list[0];
        Reconcile(ref list,
            [new StoreTodo { Id = 1, Title = "a" }, new StoreTodo { Id = 2, Title = "b" }, new StoreTodo { Id = 3, Title = "c" }],
            StoreParts.TodoId, StoreParts.TodoEqual, StoreParts.CopyTodo);
        if (!ReferenceEquals(list[0], before) || !ReferenceEquals(list[0], a)
            || !ReferenceEquals(list[1], b) || !ReferenceEquals(list[2], c))
        {
            Assert.True(false, "reconciling equal entries changed the slice");
        }
        Reconcile(ref list,
            [new StoreTodo { Id = 3, Title = "c" }, new StoreTodo { Id = 4, Title = "d" }, new StoreTodo { Id = 1, Title = "A" }],
            StoreParts.TodoId, StoreParts.TodoEqual, StoreParts.CopyTodo);
        if (list.Length != 3 || !ReferenceEquals(list[0], c) || !ReferenceEquals(list[2], a) || list[1].Id != 4)
        {
            Assert.True(false, $"reconciled to [{string.Join(" ", list)}]");
        }
        if (a.Title != "A" || c.Title != "c")
        {
            Assert.True(false, $"a kept entry took {a.Title}, want A");
        }

        var vals = new StoreTodo[] { new() { Id = 1, Title = "a" }, new() { Id = 2, Title = "b" } };
        ReconcileByIndex(ref vals,
            [new() { Id = 9, Title = "x", Done = true }, new() { Id = 2, Title = "b" }, new() { Id = 3, Title = "c" }],
            StoreParts.TodoEqual, null);
        if (!IsTodo(vals[0], 9, "x", true) || !IsTodo(vals[1], 2, "b", false) || !IsTodo(vals[2], 3, "c", false))
        {
            Assert.True(false, $"by index: [{string.Join(" ", vals)}]");
        }
        StoreTodo[] ptrs = [a, b];
        ReconcileByIndex(ref ptrs, [new() { Id = 7 }, new() { Id = 2, Title = "b" }],
            StoreParts.TodoEqual, StoreParts.CopyTodo);
        if (!ReferenceEquals(ptrs[0], a) || a.Id != 7 || !ReferenceEquals(ptrs[1], b))
        {
            Assert.True(false, $"by index, pointers: [{string.Join(" ", ptrs)}]");
        }
    }

    private static bool IsTodo(StoreTodo t, int id, string title, bool done) =>
        t.Id == id && t.Title == title && t.Done == done;

    // Reconciling a store's slice in an Update wakes only the readers of the
    // entries that changed.
    private static void TestReconcileInStore()
    {
        var st = NewStore<StoreTodo[]>(
            [new StoreTodo { Id = 1, Title = "a" }, new StoreTodo { Id = 2, Title = "b" }],
            StoreKind<StoreTodo[]>.DeepKind());
        var runs = new int[2];
        Root(() =>
        {
            var e0 = st.Field(StoreParts.PartRow0, StoreKind<StoreTodo>.FlatKind(v => v.Clone()));
            Follow(() => runs[0]++, e0.Select(t => t.Title).Get);
            var e1 = st.Field(StoreParts.PartRow1, StoreKind<StoreTodo>.FlatKind(v => v.Clone()));
            Follow(() => runs[1]++, e1.Select(t => t.Title).Get);
        });
        st.Update((ref StoreTodo[] l) =>
        {
            Reconcile(ref l,
                [new StoreTodo { Id = 1, Title = "a" }, new StoreTodo { Id = 2, Title = "B" }],
                StoreParts.TodoId, StoreParts.TodoEqual, StoreParts.CopyTodo);
        });
        if (runs[0] != 1 || runs[1] != 2)
        {
            Assert.True(false, $"runs [{string.Join(" ", runs)}], want [1 2]");
        }
    }

    // An item's store changes with SetItem, and is not written by Update.
    private static void TestStoreItem()
    {
        var it = NewItem(new StoreTodo { Id = 1 }, StoreKind<StoreTodo>.FlatKind(v => v.Clone()),
            (a, b) => a.Equals(b));
        int runs = 0;
        Root(() =>
        {
            Follow(() => runs++, it.Select(t => t.Done).Get);
        });
        SetItem(it, new StoreTodo { Id = 1, Title = "x" });
        SetItem(it, new StoreTodo { Id = 1, Title = "x", Done = true });
        Assert.True(runs == 2, $"ran {runs}, want 2");
        Assert.Throws<Exception>(() => it.Update((ref StoreTodo _) => { }),
            "Update of an item did not panic");
    }

    // A Select of a flat part allocates nothing as its part changes.
    private static void TestStoreUpdateAllocatesNothing()
    {
        var st = NewStore(new StoreSettings("a", 0), StoreKind<StoreSettings>.FlatKind());
        Root(() =>
        {
            Follow(() => { }, st.Select(s => s.Size).Get);
        });
        _allocN = 0;
        long allocs = AllocBytesPerRun(100, () =>
        {
            _allocN++;
            st.Update((ref StoreSettings s) => s.Size = _allocN);
        });
        Assert.True(allocs == 0, $"an Update allocated {allocs} bytes");
    }

    // Fields go with the owner that made them, in any order.
    private static void TestStoreFieldsGoWithOwners()
    {
        var st = NewStore(new StoreModel(), StoreKind<StoreModel>.DeepKind());
        var owners = new List<Owner>();
        for (int i = 0; i < 50; i++)
        {
            owners.Add(Root(() => st.Field(StoreParts.PartName, StoreKind<string>.FlatKind())));
        }
        int runs = 0;
        Root(() =>
        {
            var f = st.Field(StoreParts.PartName, StoreKind<string>.FlatKind());
            Follow(() => runs++, f.Get);
        });
        for (int i = owners.Count - 1; i >= 0; i -= 2) owners[i].Dispose();
        for (int i = 0; i < owners.Count; i += 2) owners[i].Dispose();
        Assert.True(st.Kids.Count == 1, $"{st.Kids.Count} kids, want 1");
        st.Update((ref StoreModel m) => m.Name = "x");
        Assert.True(runs == 2, $"the field kept ran {runs} times, want 2");
    }
}
