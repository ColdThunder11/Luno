using System;
using System.Collections.Generic;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Testing;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Ui.Tests;

internal static class PerfOptimizationTests
{
    private sealed record RowItem(int Id, string Title);

    private sealed class CountingTicker(int maxSteps) : IAnimationTicker
    {
        public int Steps { get; private set; }
        public bool Step(double nowSeconds)
        {
            Steps++;
            return Steps < maxSteps;
        }
    }

    internal static void Run()
    {
        Test.Run("Item 1: Element style setters short-circuit equal values and Reactive.Bind avoids redundant writes", () =>
        {
            var tick = State(0);
            var constantWidth = Computed(() => tick.Value >= 0 ? 120f : 80f);
            using var tree = new UiTree(() =>
                Row(
                    Box().Width(constantWidth).Height(40f).Padding(6f).Radius(8f).Opacity(0.9f)
                        .Background(Color.White).Border(1f, Color.Black).WithTag("target"),
                    Label("Sibling").FontSize(14f).WithTag("sibling")
                ).Gap(8f));

            var s1 = new Scene.Scene();
            var s2 = new Scene.Scene();
            tree.Paint(s1, 300f, 120f, 1f);
            Assert.Equal(DirtyFlags.None, tree.Root.Dirty, "root clean after initial paint");

            Element target = tree.FindByTag("target")!;
            // Re-applying identical style values must not dirty layout or paint
            target.Width(120f)
                  .Height(40f)
                  .Padding(6f)
                  .Radius(8f)
                  .Opacity(0.9f)
                  .Background(Color.White)
                  .Border(1f, Color.Black)
                  .Translate(0f, 0f)
                  .Scale(1f);
            // Note: Translate(0, 0) / Scale(1) changed from null -> value on first set; second set must be clean!
            tree.Paint(s2, 300f, 120f, 1f);
            Assert.Equal(DirtyFlags.None, tree.Root.Dirty, "clean after first translate/scale");

            target.Width(120f)
                  .Height(40f)
                  .Padding(6f)
                  .Radius(8f)
                  .Opacity(0.9f)
                  .Background(Color.White)
                  .Border(1f, Color.Black)
                  .Translate(0f, 0f)
                  .Scale(1f);
            Assert.Equal(DirtyFlags.None, target.Dirty, "identical style setters leave element clean");
            Assert.Equal(DirtyFlags.None, tree.Root.Dirty, "identical style setters leave root clean");

            // Reactive tick that produces the same derived width must not dirty target or invalidate Scene.Kept
            tick.Value = 1;
            Assert.Equal(DirtyFlags.None, target.Dirty, "unchanged Reactive.Bind value does not dirty target");
            tree.Paint(s1, 300f, 120f, 1f);
            Assert.Equal(0, tree.Painter.PaintedElements, "entire clean tree reused via Scene.Kept");
            Assert.Greater(tree.Painter.KeptSubtrees, 0, "KeptSubtrees recorded reuse");
        });

        Test.Run("Item 2: ForEachLive same-order fast path preserves list host layout and sibling Kept caches", () =>
        {
            var items = State<IReadOnlyList<RowItem>>([
                new(1, "Alpha"),
                new(2, "Beta"),
                new(3, "Gamma"),
            ]);
            using var tree = new UiTree(() =>
                ForEachLive(items, x => x.Id, (item, index) =>
                    Row(Label(() => $"{index.Value}:{item.Value.Title}")).Height(28f).Width(160f))
                .WithTag("list"));

            var s1 = new Scene.Scene();
            var s2 = new Scene.Scene();
            tree.Paint(s1, 300f, 200f, 1f);
            Element list = tree.FindByTag("list")!;
            Assert.Equal(DirtyFlags.None, list.Dirty);

            // Update only row 1 in-place without changing keys or order
            items.Value = [new(1, "Alpha"), new(2, "Beta-Edited"), new(3, "Gamma")];
            // List host itself must NOT have DirtyFlags.Layout set by SyncChildOrder
            Assert.Equal(DirtyFlags.None, list.Dirty & DirtyFlags.Layout, "same-order ForEachLive skips list host Layout dirty");

            tree.Paint(s2, 300f, 200f, 1f);
            Assert.Greater(tree.Painter.KeptSubtrees, 0, "unchanged sibling rows reused via Scene.Kept");
            Assert.Equal("1:Beta-Edited", list.Children[1].Children[0].TextContent);
        });

        Test.Run("Item 2: VirtualizingPanel sub-row scroll skips items() re-evaluation and row rebuilds", () =>
        {
            var data = State<IReadOnlyList<int>>(Enumerable.Range(0, 500).ToArray());
            int itemsReads = 0;
            int rowBuilds = 0;
            var scroll = new ScrollController();
            using var tree = new UiTree(() =>
                VirtualizingPanel.Create(() =>
                {
                    itemsReads++;
                    return data.Get();
                }, i => i, (i, _) =>
                {
                    rowBuilds++;
                    return Label($"Row {i}").WithTag($"r{i}");
                }, rowHeight: 40f, scroll: scroll, overscan: 1));

            tree.Layout(300f, 160f);
            // Scroll 5px off y=0 so the partial bottom row is already in [first, end) = [0, 6)
            scroll.ScrollTo(0f, 5f);
            tree.Layout(300f, 160f);
            int readsBefore = itemsReads;
            int buildsBefore = rowBuilds;
            Assert.Greater(buildsBefore, 0);

            // Sub-row scroll strictly within the same [0, 6) window (sy: 5 -> 15 -> 30): 0 extra items() reads and 0 row rebuilds!
            scroll.ScrollBy(0f, 10f);
            tree.Layout(300f, 160f);
            scroll.ScrollBy(0f, 15f);
            tree.Layout(300f, 160f);
            Assert.Equal(readsBefore, itemsReads, "sub-row scrolling does not re-evaluate items()");
            Assert.Equal(buildsBefore, rowBuilds, "sub-row scrolling does not rebuild visible rows");

            // Verify row hit-test / LayoutRect actually shifted by -30px
            Element row0 = tree.FindByTag("r0")!;
            Assert.Near(-30f, row0.LayoutRect.Y, 0.5f, "row0 shifted with container scroll offset");

            // Scrolling across multiple rows mounts new rows cleanly
            scroll.ScrollTo(0f, 400f);
            tree.Layout(300f, 160f);
            Assert.NotNull(tree.FindByTag("r10"), "row 10 mounted after deep scroll");
            Assert.Null(tree.FindByTag("r0"), "row 0 unmounted after deep scroll");

            // Mutating source still updates visible rows
            data.Value = Enumerable.Range(1000, 500).ToArray();
            tree.Layout(300f, 160f);
            Assert.NotNull(tree.FindByTag("r1010"), "updated source reflects in visible window");
        });

        Test.Run("Item 3: ThemeColor tokens create zero per-widget Effects and switch themes live", () =>
        {
            var red = new Color(220, 40, 40, 255);
            var before = Reactive.Reactive.ReadStats();
            using var tree = new UiTree(() =>
                Column(
                    Card(
                        Label("Muted").Muted().WithTag("muted"),
                        Label("Accent").Accent().WithTag("accent"),
                        Label("Danger").Danger().WithTag("danger"),
                        Badge("Tag").WithTag("badge"),
                        Divider().WithTag("div"),
                        Button("Normal", () => { }).WithTag("btn"),
                        PrimaryButton("Primary", () => { }).WithTag("pbtn"),
                        Box().Surface().WithTag("surf"),
                        Box().Surface().Background(red).WithTag("override")
                    ).WithTag("card")
                ));
            var after = Reactive.Reactive.ReadStats();

            // Only UiTree's single root Theme effect should have run!
            Assert.Equal(1, after.Effects - before.Effects,
                $"token-based widgets create 0 per-widget Effects (only 1 root theme effect), got {after.Effects - before.Effects}");

            Element card = tree.FindByTag("card")!;
            Element btn = tree.FindByTag("btn")!;
            Element pbtn = tree.FindByTag("pbtn")!;
            Element ov = tree.FindByTag("override")!;
            Assert.Equal(Theme.Dark.CardBackground, card.Style.Background!.Value);
            Assert.Equal(Theme.Dark.Shadow, card.Style.Shadow!.Value.Color);
            Assert.Equal(Theme.Dark.SurfaceHover, btn.HoverStyle!.Background!.Value);
            Assert.Equal(Theme.Dark.AccentHover, pbtn.HoverStyle!.Background!.Value);
            Assert.Equal(red, ov.Style.Background!.Value);

            tree.Theme.Set(Theme.Light);
            Assert.Equal(Theme.Light.CardBackground, card.Style.Background!.Value);
            Assert.Equal(Theme.Light.Border, card.Style.BorderColor!.Value);
            Assert.Equal(Theme.Light.Shadow, card.Style.Shadow!.Value.Color);
            Assert.Equal(Theme.Light.SurfaceHover, btn.HoverStyle!.Background!.Value);
            Assert.Equal(Theme.Light.AccentHover, pbtn.HoverStyle!.Background!.Value);
            Assert.Equal(Theme.Light.Danger, tree.FindByTag("danger")!.Style.TextColor!.Value);
            Assert.Equal(Theme.Light.BadgeBackground, tree.FindByTag("badge")!.Style.Background!.Value);
            Assert.Equal(Theme.Light.BorderSubtle, tree.FindByTag("div")!.Style.Background!.Value);
            Assert.Equal(red, ov.Style.Background!.Value, "explicit Color override stays pinned across theme switch");
        });

        Test.Run("Item 4: Match and Show LRU keepAlive preserves state, suspends hidden branches, and evicts LRU", () =>
        {
            var route = State("A");
            var hiddenSignal = State(0);
            var builds = new Dictionary<string, int> { ["A"] = 0, ["B"] = 0, ["C"] = 0 };
            var disposes = new Dictionary<string, int> { ["A"] = 0, ["B"] = 0, ["C"] = 0 };
            var builtNodes = new Dictionary<string, Element>();

            using (var tree = new UiTree(() =>
                Match(route, key =>
                {
                    builds[key]++;
                    Reactive.Reactive.OnCleanup(() => disposes[key]++);
                    Element el = key == "A"
                        ? Label(() => $"A:{hiddenSignal.Value}").WithTag("branch-A")
                        : Label($"Page {key}").WithTag($"branch-{key}");
                    builtNodes[key] = el;
                    return el;
                }, keepAlive: 2)))
            {
                var scene = new Scene.Scene();
                tree.Paint(scene, 300f, 120f, 1f);
                Element nodeA = builtNodes["A"];
                Assert.Equal(1, builds["A"]);
                Assert.NotNull(tree.FindByTag("branch-A"));

                // Switch A -> B (cache: [B, A], capacity 2)
                route.Value = "B";
                tree.Paint(scene, 300f, 120f, 1f);
                Assert.Equal(1, builds["B"]);
                Assert.Equal(0, disposes["A"], "A stays alive in LRU cache");
                Assert.Null(tree.FindByTag("branch-A"), "suspended branch A is invisible to FindByTag");
                Assert.NotNull(tree.FindByTag("branch-B"));

                // Mutating signal observed by suspended branch A must NOT schedule a frame!
                Assert.False(tree.NeedsFrame, "tree clean before hidden signal mutation");
                hiddenSignal.Value = 42;
                Assert.False(tree.NeedsFrame, "suspended branch mutation does not wake tree");

                // Switch B -> A: cache HIT! A promoted to MRU ([A, B]), same Element instance reused with updated text!
                route.Value = "A";
                Assert.Equal(1, builds["A"], "A reused from LRU cache without rebuild");
                Assert.True(ReferenceEquals(nodeA, tree.FindByTag("branch-A")), "same Element instance resumed");
                Assert.Equal("A:42", nodeA.TextContent, "suspended reactive binding kept state fresh");

                // Switch A -> C: capacity 2 exceeded -> LRU entry B is evicted and disposed; A stays alive!
                route.Value = "C";
                Assert.Equal(1, builds["C"]);
                Assert.Equal(1, disposes["B"], "LRU branch B evicted and disposed");
                Assert.Equal(0, disposes["A"], "MRU branch A retained");

                // Switch C -> B: cache MISS (rebuilt) -> LRU entry A evicted!
                route.Value = "B";
                Assert.Equal(2, builds["B"], "evicted branch B rebuilt on revisit");
                Assert.Equal(1, disposes["A"], "LRU branch A evicted when B re-entered");
                Assert.Equal(0, disposes["C"], "MRU branch C retained");
            }

            // Disposing UiTree must dispose all remaining cached entries (B and C)
            Assert.Equal(2, disposes["B"], "remaining cached B disposed with tree");
            Assert.Equal(1, disposes["C"], "remaining cached C disposed with tree");

            // Show(keepAlive: true) retains both branches
            var show = State(true);
            int trueBuilds = 0, falseBuilds = 0;
            using var showTree = new UiTree(() => Show(show,
                () => { trueBuilds++; return Label("ON").WithTag("on"); },
                () => { falseBuilds++; return Label("OFF").WithTag("off"); },
                keepAlive: true));
            Assert.Equal(1, trueBuilds);
            show.Value = false;
            Assert.Equal(1, falseBuilds);
            Assert.Null(showTree.FindByTag("on"));
            Assert.NotNull(showTree.FindByTag("off"));
            show.Value = true;
            Assert.Equal(1, trueBuilds, "Show keepAlive reuses true branch");
            show.Value = false;
            Assert.Equal(1, falseBuilds, "Show keepAlive reuses false branch");
        });

        Test.Run("Item 4: TabView LRU keepAlive preserves open tabs and immediately disposes closed tabs", () =>
        {
            var tabs = State<IReadOnlyList<string>>(["A", "B", "C"]);
            var active = State("A");
            var builds = new Dictionary<string, int> { ["A"] = 0, ["B"] = 0, ["C"] = 0 };
            var disposes = new Dictionary<string, int> { ["A"] = 0, ["B"] = 0, ["C"] = 0 };

            using (var tree = new UiTree(() => TabView(tabs, t => t, t => t, active, t =>
            {
                builds[t]++;
                Reactive.Reactive.OnCleanup(() => disposes[t]++);
                return Label($"Tab {t}").WithTag($"tab-{t}");
            }, keepAlive: 2)))
            {
                tree.Layout(520f, 200f);
                Assert.Equal(1, builds["A"]);

                // Switch A -> B -> A (cache HIT on A)
                active.Value = "B";
                active.Value = "A";
                Assert.Equal(1, builds["A"], "Tab A reused via LRU");
                Assert.Equal(1, builds["B"]);
                Assert.Equal(0, disposes["B"], "Tab B retained in LRU");

                // Closing inactive cached tab B must dispose it immediately!
                tabs.Value = ["A", "C"];
                Assert.Equal(1, disposes["B"], "closed inactive cached tab disposed immediately");

                // Switch A -> C (cache: [C, A], fits capacity 2)
                active.Value = "C";
                Assert.Equal(1, builds["C"]);
                Assert.Equal(0, disposes["A"], "Tab A still retained after B closed");

                // Closing active tab C disposes C immediately
                Reactive.Reactive.Batch(() =>
                {
                    active.Value = "A";
                    tabs.Value = ["A"];
                });
                Assert.Equal(1, disposes["C"], "closed active tab disposed immediately");
                Assert.Equal(1, builds["A"], "switching back to A hit LRU cache");
            }
            Assert.Equal(1, disposes["A"], "remaining Tab A disposed on tree teardown");
        });

        Test.Run("Item 5: CollectionView reusable index view preserves stable sort and ping-pong snapshot safety", () =>
        {
            var source = State<IReadOnlyList<(int Group, int Id)>>([(2, 1), (1, 2), (2, 3), (1, 4), (2, 5)]);
            CollectionView<(int Group, int Id)> view = null!;
            using var tree = new UiTree(() =>
            {
                view = new(source.Get);
                return Label(() => view.Get().Count.ToString());
            });

            view.Sort.Set((a, b) => a.Group.CompareTo(b.Group));
            var snap1 = view.Get();
            Assert.Equal(5, snap1.Count);
            // Stable sort: Group 1 items remain in original order (2, 4); Group 2 items remain (1, 3, 5)
            Assert.Equal(2, snap1[0].Id);
            Assert.Equal(4, snap1[1].Id);
            Assert.Equal(1, snap1[2].Id);
            Assert.Equal(3, snap1[3].Id);
            Assert.Equal(5, snap1[4].Id);

            // Apply filter: ping-pong index buffer means snap1 stays intact while snap2 updates
            view.Filter.Set(x => x.Group == 2);
            var snap2 = view.Get();
            Assert.Equal(3, snap2.Count);
            Assert.Equal(1, snap2[0].Id);
            Assert.Equal(3, snap2[1].Id);
            Assert.Equal(5, snap2[2].Id);
            Assert.Equal(5, snap1.Count, "previous snapshot intact during ping-pong transition");
            Assert.Equal(2, snap1[0].Id, "previous snapshot indices not clobbered by immediate next update");
        });

        Test.Run("Item 6: FrameClock min-heap ordering/cancellation and steady-state zero-alloc tick", () =>
        {
            var clock = new FrameClock();
            var fired = new List<string>();
            clock.Advance(0.0); // pin manual clock

            int t3 = clock.ScheduleAfter(0.30, () => fired.Add("t3"));
            int t1 = clock.ScheduleAfter(0.10, () => fired.Add("t1"));
            int t2 = clock.ScheduleAfter(0.20, () => fired.Add("t2"));
            int tCancel = clock.ScheduleAfter(0.05, () => fired.Add("cancelled"));

            Assert.Near(0.05, clock.NextWakeDelaySeconds!.Value, 1e-6, "min-heap root reflects earliest timer");
            clock.CancelTimer(tCancel);
            Assert.Near(0.10, clock.NextWakeDelaySeconds!.Value, 1e-6, "cancelling root promotes next earliest timer");

            clock.Advance(0.35);
            Assert.Equal(3, fired.Count);
            Assert.Equal("t1", fired[0]);
            Assert.Equal("t2", fired[1]);
            Assert.Equal("t3", fired[2]);
            Assert.Null(clock.NextWakeDelaySeconds, "idle clock reports null next wake");
            _ = (t1, t2, t3);

            // Active animation ticker steady-state Tick allocates 0 bytes
            var ticker = new CountingTicker(200);
            clock.Register(ticker);
            clock.Advance(0.016); // warm up snapshot buffer capacity
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(0.016);
            }
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, allocAfter - allocBefore, $"FrameClock 60 animation ticks allocated {allocAfter - allocBefore} bytes");
        });

        Test.Run("Item 6: ZIndex paint and hit-test work for small (stackalloc) and large (>32 ArrayPool) child lists", () =>
        {
            var children = new Element[40];
            for (int i = 0; i < children.Length; i++)
            {
                int z = 40 - i;
                children[i] = Box()
                    .Absolute(0f, 0f)
                    .Size(100f, 100f)
                    .ZIndex(z)
                    .Background(new Color((byte)(i * 5), 100, 150, 255))
                    .OnClick(() => { })
                    .WithTag($"z-{i}");
            }
            using var tree = new UiTree(() => Box(children).Size(100f, 100f));
            var scene = new Scene.Scene();
            tree.Paint(scene, 100f, 100f, 1f);

            // Highest ZIndex is child 0 (z = 40), so it must be hit-tested first and painted last
            Element? hit = tree.HitTest(50f, 50f);
            Assert.Equal("z-0", hit?.Tag, "highest ZIndex wins hit-test in >32 children container");
            Assert.Equal(new Color(0, 100, 150, 255), scene.Ops[^1].Color, "highest ZIndex painted last");

            // Steady-state HitTest on small (<=32) ZIndex container allocates 0 bytes
            using var smallTree = new UiTree(() => Box(
                Box().Absolute(0f, 0f).Size(80f, 80f).ZIndex(5).OnClick(() => { }).WithTag("top"),
                Box().Absolute(0f, 0f).Size(80f, 80f).ZIndex(1).OnClick(() => { }).WithTag("bot")
            ).Size(80f, 80f));
            smallTree.Layout(80f, 80f);
            _ = smallTree.HitTest(40f, 40f); // warm up
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                var h = smallTree.HitTest(40f, 40f);
                if (h?.Tag != "top") throw new Exception("unexpected hit");
            }
            long b1 = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, b1 - b0, $"100 HitTest calls over ZIndex container allocated {b1 - b0} bytes");
        });

        Test.Run("ComputeMinContentSize caches clean subtrees and LayoutEngine pools >64 child buffers", () =>
        {
            var widthA = State(80f);
            using var tree = new UiTree(() =>
                Row(
                    Box().Width(widthA).Height(30f).WithTag("a"),
                    Column(
                        Button("Keep Me Visible", () => { }).NoEllipsis(),
                        Label("Static child")
                    ).WithTag("b")
                ).Gap(10f));

            (float w1, float h1) = tree.ComputeMinContentSize(out bool ne1);
            Assert.True(ne1, "detected NoEllipsis in branch b");
            Assert.Greater(w1, 80f);

            // Second call with no dirty nodes hits root MinSize cache in O(1)
            tree.LayoutEngine.ResetStats();
            (float w2, float h2) = tree.ComputeMinContentSize(out bool ne2);
            Assert.True(ne2);
            Assert.Near(w1, w2, 0.01f);
            Assert.Near(h1, h2, 0.01f);
            Assert.Equal(1, tree.LayoutEngine.MinSizeCacheHits, "root hit MinSize cache");

            // Mutate only branch a -> branch b hits MinSize cache while result updates accurately
            tree.LayoutEngine.ResetStats();
            widthA.Value = 140f;
            (float w3, _) = tree.ComputeMinContentSize(out bool ne3);
            Assert.True(ne3, "cached branch b still propagates NoEllipsis");
            Assert.Near(w1 + 60f, w3, 0.5f, "min width increased by 60");
            Assert.Greater(tree.LayoutEngine.MinSizeCacheHits, 0, "clean sibling branch hit MinSize cache");

            // Container with >64 grow/shrink children uses ArrayPool cleanly
            var many = new Element[80];
            for (int i = 0; i < many.Length; i++)
            {
                many[i] = Box().Width(20f).Height(12f).FlexGrow(i % 2 == 0 ? 1f : 0f);
            }
            using var bigTree = new UiTree(() => Row(many).Width(2000f).Height(40f));
            bigTree.Layout(2000f, 40f);
            Assert.Greater(many[0].LayoutRect.W, 20f, ">64 grow children distributed space via pooled buffers");
            bigTree.Layout(800f, 40f);
            Assert.True(many[0].LayoutRect.W < 20f, ">64 shrink children reclaimed deficit via pooled buffers");
        });

        Test.Run("Accessibility activates reactive watchers on demand and TreeView preserves folder rows on expand", () =>
        {
            var checkedSig = State(false);
            var textSig = State("hello");
            var before = Reactive.Reactive.ReadStats();
            using var tree = new UiTree(() => Column(
                Checkbox(checkedSig, "Check").WithTag("chk"),
                TextInput(textSig).WithTag("inp")));
            // Toggle checkedSig and update textSig with no Accessibility.Changed listener
            var mid = Reactive.Reactive.ReadStats();
            checkedSig.Value = true;
            textSig.Value = "world";
            var afterNoListener = Reactive.Reactive.ReadStats();
            int effectsNoListener = afterNoListener.Effects - mid.Effects;

            // Subscribe a listener -> live accessibility events fire on changes
            var events = new List<AccessibilityEvent>();
            Action<AccessibilityEvent> handler = ev => events.Add(ev);
            tree.Accessibility.Changed += handler;
            checkedSig.Value = false;
            textSig.Value = "hello2";
            Assert.True(events.Any(e => e.Kind == AccessibilityEventKind.StateChanged), "StateChanged fired with listener");
            Assert.True(events.Any(e => e.Kind == AccessibilityEventKind.ValueChanged), "ValueChanged fired with listener");

            // Unsubscribe listener -> watchers disposed and effect count drops back
            tree.Accessibility.Changed -= handler;
            events.Clear();
            var beforeUnsub = Reactive.Reactive.ReadStats();
            checkedSig.Value = true;
            textSig.Value = "hello3";
            var afterUnsub = Reactive.Reactive.ReadStats();
            Assert.Equal(0, events.Count, "no events after unsubscribe");
            Assert.Equal(effectsNoListener, afterUnsub.Effects - beforeUnsub.Effects, "effect overhead returns to zero-a11y baseline");
            _ = before;

            // TreeView preserves folder Element instance when expanding/collapsing
            var sel = new SelectionModel<int>();
            var tState = new TreeViewState<int>();
            int folderBuilds = 0;
            using var tvTree = new UiTree(() => TreeView<int, int>(
                () => [1], i => i, _ => [2, 3], i => i == 1,
                i => { if (i == 1) folderBuilds++; return Label($"Item {i}").WithTag($"tv-{i}"); },
                sel, tState));
            tvTree.Layout(300f, 180f);
            Element folderNode = tvTree.FindByTag("tv-1")!;
            Assert.Equal(1, folderBuilds);
            tState.Expand(1, true);
            tvTree.Layout(300f, 180f);
            Assert.Equal(1, folderBuilds, "expanding folder does not rebuild folder row");
            Assert.True(ReferenceEquals(folderNode, tvTree.FindByTag("tv-1")), "same folder Element preserved across expand");
            Assert.NotNull(tvTree.FindByTag("tv-2"), "child node mounted on expand");
            tState.Expand(1, false);
            tvTree.Layout(300f, 180f);
            Assert.Equal(1, folderBuilds, "collapsing folder does not rebuild folder row");
            Assert.Null(tvTree.FindByTag("tv-2"), "child node unmounted on collapse");
        });

        Test.Run("Steady-state UiTree.Paint on clean retained tree allocates 0 bytes", () =>
        {
            using var tree = new UiTree(() =>
                Column(
                    Card(
                        Label("Dashboard").Title(),
                        Row(Button("Save", () => { }), PrimaryButton("Run", () => { })).Gap(8f),
                        Divider(),
                        Label("Ready").Muted()
                    )
                ).Padding(12f));

            var s1 = new Scene.Scene();
            var s2 = new Scene.Scene();
            tree.Paint(s1, 480f, 320f, 1f);
            tree.Paint(s2, 480f, 320f, 1f);
            tree.Paint(s1, 480f, 320f, 1f);

            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 40; i++)
            {
                tree.Paint((i & 1) == 0 ? s2 : s1, 480f, 320f, 1f);
            }
            long b1 = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, b1 - b0, $"40 clean steady-state Paint frames allocated {b1 - b0} bytes");
        });

        Test.Run("DataGrid preserves unchanged rows across index shifts and column resizes", () =>
        {
            var items = State<IReadOnlyList<(int Id, string Name)>>([
                (1, "Alpha"),
                (2, "Beta"),
                (3, "Gamma"),
                (4, "Delta"),
            ]);
            int builds = 0;
            var colName = new DataColumn<(int Id, string Name)>("Name", 140f, item =>
            {
                builds++;
                return Label(item.Name).WithTag($"dg-row-{item.Id}");
            });
            var colId = new DataColumn<(int Id, string Name)>("ID", 80f, item => Label(item.Id.ToString()));
            var gridState = new DataGridState<(int Id, string Name)>(colName, colId);
            var sel = new SelectionModel<int>();

            using var tree = new UiTree(() => DataGrid(items.Get, x => x.Id, sel, gridState, rowHeight: 32f));
            tree.Layout(320f, 240f);
            Assert.Equal(4, builds, "initial 4 visible rows built");
            Element betaBefore = tree.FindByTag("dg-row-2")!;
            Element gammaBefore = tree.FindByTag("dg-row-3")!;
            float betaYBefore = betaBefore.LayoutRect.Y;

            // Insert a new item at index 0 -> rows 1..4 shift down by +1 index with identical item values!
            items.Set([
                (99, "Top"),
                (1, "Alpha"),
                (2, "Beta"),
                (3, "Gamma"),
                (4, "Delta"),
            ]);
            tree.Layout(320f, 240f);

            Assert.Equal(5, builds, "only the 1 newly inserted row should be built; shifted unchanged rows reuse their Elements");
            Assert.True(ReferenceEquals(betaBefore, tree.FindByTag("dg-row-2")), "Beta Element preserved across index shift");
            Assert.True(ReferenceEquals(gammaBefore, tree.FindByTag("dg-row-3")), "Gamma Element preserved across index shift");
            Assert.Near(betaYBefore + 32f, betaBefore.LayoutRect.Y, 0.5f, "Beta moved down by 1 row height");

            // Resizing a column updates width without rebuilding any cells
            colName.Width.Set(180f);
            tree.Layout(320f, 240f);
            Assert.Equal(5, builds, "column width resize does not rebuild any cells");
        });

        Test.Run("TextContent updates skip full relayout when size is unchanged or width-locked, and relayout otherwise", () =>
        {
            var gridVal = State("12.3%");
            var statusVal = State("Ready 00:01");
            var autoVal = State("Hi");
            var wrapVal = State("Short");
            var noEllipVal = State("Run");

            using var tree = new UiTree(() => Column(
                Grid(2,
                    Column(
                        Label("CPU").FontSize(11f),
                        Label(gridVal.Get).FontSize(16f).MaxLines(1, ellipsis: true).WithTag("grid-lbl")
                    ).Padding(8f),
                    Column(
                        Label("MEM").FontSize(11f),
                        Label("50%").FontSize(16f).MaxLines(1, ellipsis: true)
                    ).Padding(8f)
                ).Gap(8f),
                Row(
                    Label(statusVal.Get).MaxLines(1, ellipsis: true).Grow().MinWidth(0f).WithTag("status-lbl")
                ).Height(24f),
                Row(
                    Label(autoVal.Get).WithTag("auto-lbl")
                ),
                Column(
                    Label(wrapVal.Get).WithTag("wrap-lbl")
                ).Width(80f),
                Button(noEllipVal.Get, () => { }).NoEllipsis().WithTag("noellip-btn")
            ).Padding(10f));

            var scene = new Scene.Scene();
            tree.Paint(scene, 400f, 300f, 1f);
            ulong v0 = tree.LayoutVersion;

            // 1. Width-locked Grid tile & Grow status bar text updates must NOT trigger full relayout!
            gridVal.Set("98.765%");
            statusVal.Set("Processes: 512 | Threads: 8192 | Uptime: 10:20:30");
            tree.Paint(scene, 400f, 300f, 1f);
            Assert.Equal(v0, tree.LayoutVersion, "width-locked single-line text updates skip relayout");

            // 2. Auto-sized label growing wider MUST trigger relayout and expand LayoutRect.W
            float autoWBefore = tree.FindByTag("auto-lbl")!.LayoutRect.W;
            autoVal.Set("A much wider auto-sized label");
            tree.Paint(scene, 400f, 300f, 1f);
            Assert.True(tree.LayoutVersion > v0, "auto-sized text growth triggers relayout");
            Assert.True(tree.FindByTag("auto-lbl")!.LayoutRect.W > autoWBefore + 20f, "auto-sized label grew wider");

            // 3. Wrapping label increasing line count MUST trigger relayout and expand LayoutRect.H
            ulong v1 = tree.LayoutVersion;
            float wrapHBefore = tree.FindByTag("wrap-lbl")!.LayoutRect.H;
            wrapVal.Set("This text is long enough to wrap across several lines inside 80 DIPs");
            tree.Paint(scene, 400f, 300f, 1f);
            Assert.True(tree.LayoutVersion > v1, "multi-line wrap growth triggers relayout");
            Assert.True(tree.FindByTag("wrap-lbl")!.LayoutRect.H > wrapHBefore + 10f, "wrapping label grew taller");

            // 4. NoEllipsis text change MUST trigger relayout so ComputeMinContentSize stays accurate
            ulong v2 = tree.LayoutVersion;
            (float minWBefore, _) = tree.ComputeMinContentSize();
            noEllipVal.Set("Run A Very Long Unclipped Action Name");
            tree.Paint(scene, 400f, 300f, 1f);
            (float minWAfter, _) = tree.ComputeMinContentSize();
            Assert.True(tree.LayoutVersion > v2, "NoEllipsis label triggers relayout");
            Assert.True(minWAfter > minWBefore + 20f, "ComputeMinContentSize reflects wider NoEllipsis text");
        });
    }
}
