using Luno.Platform;
using Luno.Testing;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Ui.Tests;

internal static class DesktopTests
{
    private static void Pointer(UiTree tree, SurfaceEventKind kind, float x, float y, Modifiers mods = 0, int clicks = 1) =>
        tree.DispatchEvent(new SurfaceEvent { Kind = kind, X = x, Y = y, Mods = mods, Clicks = clicks });
    private static void Click(UiTree tree, float x, float y, Modifiers mods = 0, int clicks = 1)
    {
        Pointer(tree, SurfaceEventKind.PointerDown, x, y, mods, clicks);
        Pointer(tree, SurfaceEventKind.PointerUp, x, y, mods, clicks);
    }
    private static void Press(UiTree tree, Key key, Modifiers mods = 0) =>
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = key, Mods = mods });

    internal static void Run()
    {
        Test.Run("selection ranges use stable keys and the current visible order", () =>
        {
            var selection = new SelectionModel<int>();
            int[] list = [4, 2, 3, 1];
            selection.Select(2);
            selection.Choose(list, 3, i => i, Modifiers.Shift);
            Assert.True(selection.Selected.SetEquals([1, 2, 3]));
            selection.Choose(list, 0, i => i, Modifiers.Shift);
            Assert.True(selection.Selected.SetEquals([4, 2]));
            selection.Choose(list, 1, i => i, Modifiers.Super);
            selection.Retain([2, 3]);
            Assert.Equal(0, selection.Selected.Count);
            var single = new SelectionModel<int>(false);
            single.SelectAll(list);
            Assert.Equal(1, single.Selected.Count);
        });

        Test.Run("VirtualGrid wraps, virtualizes, box-selects and scrolls keyboard focus into view", () =>
        {
            int[] list = Enumerable.Range(0, 10000).ToArray();
            int opened = -1, built = 0;
            var selection = new SelectionModel<int>();
            var scroll = new ScrollController();
            using var tree = new UiTree(() => VirtualGrid(() => list, i => i, selection,
                i => { built++; return Label(i.ToString()).WithTag($"cell{i}"); }, 90, 50, i => opened = i, scroll));
            tree.Layout(300, 160);
            Assert.Equal(3, scroll.Columns);
            Assert.Less(built, 25);
            Click(tree, 20, 22);
            Click(tree, 110, 77, Modifiers.Shift);
            Assert.True(selection.Selected.SetEquals([0, 1, 2, 3, 4]));
            Click(tree, 210, 20, clicks: 2);
            Assert.Equal(2, opened);
            Pointer(tree, SurfaceEventKind.PointerDown, 1, 1);
            Pointer(tree, SurfaceEventKind.PointerMove, 130, 78);
            Pointer(tree, SurfaceEventKind.PointerUp, 130, 78);
            Assert.True(selection.Selected.SetEquals([0, 1, 3, 4]));
            Press(tree, Key.End);
            tree.Layout(300, 160);
            Assert.True(selection.Contains(9999));
            Assert.NotNull(tree.FindByTag("cell9999"));
            Assert.Null(tree.FindByTag("cell0"));
            tree.Layout(210, 200);
            Assert.Equal(2, scroll.Columns);
            Press(tree, Key.Home);
            Press(tree, Key.Down);
            Assert.True(selection.Contains(2));
            Assert.Equal(0f, scroll.Y);
        });

        Test.Run("DataGrid sorts, resizes, hides and reorders columns with a fixed header", () =>
        {
            var name = new DataColumn<int>("Name", 120, i => Label(i.ToString()).WithTag($"n{i}"), (a,b) => a.CompareTo(b));
            var size = new DataColumn<int>("Size", 180, i => Label($"{i} B").WithTag($"s{i}"), (a,b) => a.CompareTo(b));
            var state = new DataGridState<int>(name, size);
            var selected = new SelectionModel<int>();
            int[] list = Enumerable.Range(1, 100).Reverse().ToArray();
            using var tree = new UiTree(() => DataGrid(() => list, i => i, selected, state));
            tree.Layout(250, 200);
            Click(tree, 25, 48);
            Assert.True(selected.Contains(100));
            Click(tree, 22, 12);
            tree.Layout(250, 200);
            Assert.NotNull(tree.FindByTag("n1"));
            Assert.True(selected.Contains(100));
            Click(tree, 140, 12, Modifiers.Shift);
            Assert.Equal(2, state.Order.Peek().Count);
            Pointer(tree, SurfaceEventKind.PointerDown, 118, 10);
            Pointer(tree, SurfaceEventKind.PointerMove, 150, 10);
            Pointer(tree, SurfaceEventKind.PointerUp, 150, 10);
            Assert.Near(152, name.Width.Peek());
            tree.Layout(250, 200);
            Pointer(tree, SurfaceEventKind.PointerDown, 20, 195);
            Pointer(tree, SurfaceEventKind.PointerMove, 52, 195);
            Pointer(tree, SurfaceEventKind.PointerUp, 52, 195);
            Assert.True(state.Scroll.X > 30);
            state.Scroll.ScrollTo(30, 320);
            tree.Layout(250, 200);
            Assert.Near(0, tree.Root.Children[0].LayoutRect.Y);
            Assert.Near(-30, tree.Root.Children[0].Children[0].LayoutRect.X);
            Assert.NotNull(tree.FindByTag("n11"));
            state.Move(name, 1);
            tree.Layout(250, 200);
            Assert.True(tree.FindByTag("s11")!.LayoutRect.X < tree.FindByTag("n11")!.LayoutRect.X);
            size.Visible.Set(false);
            tree.Layout(250, 200);
            Assert.Null(tree.FindByTag("s11"));
            Assert.Equal(0f, state.Scroll.X);
        });

        Test.Run("A shrinking collection clamps a scrolled viewport", () =>
        {
            var source = State<IReadOnlyList<int>>(Enumerable.Range(0, 500).ToArray());
            var scroll = new ScrollController();
            using var tree = new UiTree(() => VirtualizingPanel.Create(source.Get, i => i,
                (i, _) => Label(i.ToString()).WithTag($"item{i}"), 24, scroll));
            tree.Layout(240, 160);
            scroll.ScrollIntoView(499);
            Assert.True(scroll.Y > 0);
            source.Set([5]);
            tree.Layout(240, 160);
            Assert.Equal(0f, scroll.Y);
            Assert.NotNull(tree.FindByTag("item5"));
        });

        Test.Run("AsyncChildren discards cancelled loads, exposes errors and caches successful loads", () =>
        {
            var pending = new Queue<Action>();
            using var source = new AsyncChildren<int>((id, _) => id < 0
                ? Task.FromException<IReadOnlyList<int>>(new InvalidOperationException())
                : Task.FromResult<IReadOnlyList<int>>([id]), pending.Enqueue);
            source.SetExpanded(1, true);
            source.SetExpanded(1, false);
            source.Reload(-1);
            pending.Dequeue()();
            Assert.True(source.Loading.Get());
            Assert.Equal(0, source.Items.Get().Count);
            pending.Dequeue()();
            Assert.NotNull(source.Error.Get());
            source.Reload(2);
            pending.Dequeue()();
            Assert.Null(source.Error.Get());
            Assert.False(source.Loading.Get());
            Assert.Equal(2, source.Items.Get()[0]);
            source.SetExpanded(2, false);
            source.SetExpanded(2, true);
            Assert.Equal(0, pending.Count);
        });

        Test.Run("TreeView lazily expands and uses arrow keys to visit a child and its parent", () =>
        {
            var selection = new SelectionModel<int>();
            var state = new TreeViewState<int>();
            int calls = 0;
            using var tree = new UiTree(() => TreeView<int,int>(() => [1], i => i,
                _ => { calls++; return [2,3]; }, i => i == 1, i => Label(i.ToString()).WithTag($"node{i}"), selection, state));
            tree.Layout(300, 180);
            Assert.Equal(0, calls);
            Click(tree, 70, 15);
            Press(tree, Key.Right);
            tree.Layout(300, 180);
            Assert.Equal(1, calls);
            Assert.NotNull(tree.FindByTag("node2"));
            Press(tree, Key.Right);
            Assert.True(selection.Contains(2));
            Press(tree, Key.Left);
            Assert.True(selection.Contains(1));
            Press(tree, Key.Left);
            Assert.Null(tree.FindByTag("node2"));
        });

        Test.Run("SplitView captures drags, clamps the other pane and resets", () =>
        {
            var state = new SplitViewState(120);
            using var tree = new UiTree(() => SplitView(Box(), Box(), state, 80, 320, 100));
            tree.Layout(400, 200);
            Pointer(tree, SurfaceEventKind.PointerDown, 122, 55);
            Assert.NotNull(tree.PointerCapture);
            Pointer(tree, SurfaceEventKind.PointerMove, 520, 55);
            Pointer(tree, SurfaceEventKind.PointerUp, 520, 55);
            tree.Layout(400, 200);
            Assert.Null(tree.PointerCapture);
            Assert.Near(294, tree.Root.Children[0].LayoutRect.W);
            Press(tree, Key.Home);
            tree.Layout(400, 200);
            Assert.Near(120, tree.Root.Children[0].LayoutRect.W);
            Press(tree, Key.Enter);
            tree.Layout(400, 200);
            Assert.Near(394, tree.Root.Children[2].LayoutRect.W);
        });

        Test.Run("EditableLabel protects extensions, validates, cancels and consumes Enter", () =>
        {
            int submitted = 0, bubbled = 0;
            var name = State("sample.txt");
            using var tree = new UiTree(() => Column(EditableLabel(name, s => s.Length > 0,
                _ => submitted++, selectStem: true).WithTag("name")).OnKeyDown(_ => bubbled++));
            tree.Layout(250, 100);
            var label = tree.FindByTag("name")!;
            label.Focus();
            Press(tree, Key.F2);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "draft" });
            Press(tree, Key.Escape);
            Assert.Equal("sample.txt", name.Peek());
            label.BeginEdit();
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "文档" });
            Press(tree, Key.Enter);
            Assert.Equal("文档.txt", name.Peek());
            Assert.Equal(1, submitted);
            Assert.Equal(0, bubbled);
            Assert.True(tree.Focused == label);
        });

        Test.Run("Command routing gives focused scopes priority and restores focus", () =>
        {
            int value = 0;
            var enabled = State(false);
            var shortcut = Shortcut.Primary(Key.K);
            var command = new Command("action", () => value++, enabled.Get);
            using var tree = new UiTree(() => Row(command.Button(), Box().Focusable().BindCommand(shortcut, command)));
            tree.Commands.Bind(shortcut, new Command("global", () => value += 10));
            Assert.True(tree.Root.Children[0].IsDisabled);
            enabled.Set(true);
            Assert.False(tree.Root.Children[0].IsDisabled);
            tree.FocusManager.FocusFirst(tree.Root);
            var restore = tree.FocusManager.Save();
            tree.Root.Children[1].Focus();
            Press(tree, Key.K, shortcut.Modifiers);
            Assert.Equal(1, value);
            restore();
            Press(tree, Key.K, shortcut.Modifiers);
            Assert.Equal(11, value);
            command.ToMenuItem().OnClick!();
            Assert.Equal(12, value);
        });

        Test.Run("DragDrop routes to nested targets and cancels clicks on drag or Escape", () =>
        {
            int drops = 0, clicks = 0;
            using var tree = new UiTree(() => Row(
                Box().Size(100).OnClick(() => clicks++).Draggable(() => new("payload")),
                Box().Size(100).DropTarget(e => { Assert.Equal("payload", e.Data.Value as string); drops++; })));
            tree.Layout(200, 100);
            for (int i = 0; i < 2; i++)
            {
                Pointer(tree, SurfaceEventKind.PointerDown, 20, 50);
                Pointer(tree, SurfaceEventKind.PointerMove, 150, 50);
                Assert.True(tree.DragDrop.Active);
                if (i == 1) Press(tree, Key.Escape);
                Pointer(tree, SurfaceEventKind.PointerUp, 150, 50);
            }
            Assert.Equal(1, drops);
            Assert.Equal(0, clicks);
            Assert.False(tree.DragDrop.Active);
        });

        Test.Run("TabView activates, reorders and closes by identity", () =>
        {
            var tabs = State<IReadOnlyList<string>>(["A","B","C"]);
            var active = State("A");
            using var tree = new UiTree(() => TabView(tabs, t => t, t => t, active, t => Label(t).WithTag(t)));
            tree.Layout(520, 200);
            Click(tree, 190, 18);
            Assert.Equal("B", active.Peek());
            Pointer(tree, SurfaceEventKind.PointerDown, 190, 18);
            Pointer(tree, SurfaceEventKind.PointerMove, 30, 18);
            Pointer(tree, SurfaceEventKind.PointerUp, 30, 18);
            Assert.Equal("B", tabs.Peek()[0]);
            Press(tree, Key.Delete);
            Assert.Equal(2, tabs.Peek().Count);
            Assert.Equal("A", active.Peek());
            Assert.NotNull(tree.FindByTag("A"));
        });

        Test.Run("CollectionView filters, sorts and groups live data, breadcrumb navigates", () =>
        {
            var source = State<IReadOnlyList<int>>([1, 3, 2]);
            CollectionView<int> view = null!;
            int selected = 0;
            using var tree = new UiTree(() =>
            {
                view = new(source.Get);
                return Breadcrumb(view.Get, i => i, i => i.ToString(), i => selected = i);
            });
            view.Filter.Set(i => i > 1);
            view.Sort.Set((a,b) => b.CompareTo(a));
            tree.Layout(320, 48);
            Click(tree, 10, 19);
            Assert.Equal(3, selected);
            source.Set([4, 2, 0]);
            Assert.Equal(1, view.Groups(x => x % 2).Count);
            Assert.Equal(4, view.Get()[0]);
        });

        Test.Run("Layout subtree caching skips clean branches and invalidates on dirty child", () =>
        {
            var widthA = State(80f);
            using var tree = new UiTree(() =>
                Row(
                    Box().Width(widthA).Height(40f).WithTag("branchA"),
                    Column(
                        Label("Static child 1"),
                        Label("Static child 2"),
                        Label("Static child 3")
                    ).Width(160f).WithTag("branchB")
                ).Gap(10f));

            tree.Layout(400f, 200f);
            tree.LayoutEngine.ResetStats();

            // Mutate only branchA -> branchB subtree should hit both Measure & Arrange caches.
            widthA.Set(120f);
            tree.Layout(400f, 200f);

            Assert.Near(120f, tree.FindByTag("branchA")!.LayoutRect.W, 0.5f, "branchA resized ");
            Assert.Near(130f, tree.FindByTag("branchB")!.LayoutRect.X, 0.5f, "branchB shifted ");
            Assert.Greater(tree.LayoutEngine.MeasureCacheHits, 0, "clean subtree hit Measure cache ");

            // Second mutation that keeps branchB at same rect (e.g. inside branchA child) -> Arrange cache hits too.
            tree.LayoutEngine.ResetStats();
            tree.FindByTag("branchA")!.MarkLayoutDirty();
            tree.Layout(400f, 200f);
            Assert.Greater(tree.LayoutEngine.ArrangeCacheHits, 0, "clean subtree hit Arrange cache ");
        });

        Test.Run("UiPainter culls off-screen children inside scrolled containers", () =>
        {
            var items = new Element[80];
            for (int i = 0; i < items.Length; i++)
            {
                items[i] = Box(Label($"Item #{i}")).Height(30f);
            }
            using var tree = new UiTree(() =>
                ScrollView(Column(items).Gap(4f)).Size(300f, 120f));

            var scene = new Scene.Scene();
            tree.Paint(scene, 300f, 120f, 1f);
            Assert.Greater(tree.Painter.CulledElements, 60, "most off-screen scroll items culled ");
        });

        Test.Run("TextInput and TextArea support coalesced Undo/Redo (Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z)", () =>
        {
            var mod = OperatingSystem.IsMacOS() ? Modifiers.Super : Modifiers.Ctrl;
            var single = State("hi");
            var multi = State("line1");
            using var tree = new UiTree(() => Column(
                TextInput(single).Size(240f, 38f).WithTag("in"),
                TextArea(multi).Size(240f, 100f).WithTag("area")
            ).Gap(8f));
            tree.Layout(300f, 200f);

            Element input = tree.FindByTag("in")!;
            tree.Focus(input);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = " " });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "a" });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "b" });
            Assert.Equal("hi ab", single.Peek(), "typed text ");

            // Undo coalesced word "ab", then space " "
            Press(tree, Key.Z, mod);
            Assert.Equal("hi ", single.Peek(), "undo word ");
            Press(tree, Key.Z, mod);
            Assert.Equal("hi", single.Peek(), "undo space ");

            // Redo with Ctrl+Y and Ctrl+Shift+Z
            Press(tree, Key.Y, mod);
            Assert.Equal("hi ", single.Peek(), "redo Ctrl+Y ");
            Press(tree, Key.Z, mod | Modifiers.Shift);
            Assert.Equal("hi ab", single.Peek(), "redo Ctrl+Shift+Z ");

            // TextArea undo/redo across newline
            Element area = tree.FindByTag("area")!;
            tree.Focus(area);
            Press(tree, Key.Enter);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "line2" });
            Assert.Equal("line1\nline2", multi.Peek(), "area edited ");
            Press(tree, Key.Z, mod);
            Assert.Equal("line1\n", multi.Peek(), "area undo line2 ");
            Press(tree, Key.Z, mod);
            Assert.Equal("line1", multi.Peek(), "area undo newline ");
            Press(tree, Key.Y, mod);
            Assert.Equal("line1\n", multi.Peek(), "area redo newline ");
        });

        Test.Run("SplitView drags divider with min-size clamping and double-click reset", () =>
        {
            var ratio = State(0.5f);
            using var tree = new UiTree(() =>
                SplitView(
                    Box().WithTag("left"),
                    Box().WithTag("right"),
                    Direction.Row,
                    initialRatio: 0.4f,
                    minFirst: 80f,
                    minSecond: 100f,
                    splitterSize: 6f,
                    ratio: ratio).Size(406f, 200f));

            tree.Layout(406f, 200f);
            tree.Layout(406f, 200f); // settle reactive Arranging span
            Assert.Near(200f, tree.FindByTag("left")!.LayoutRect.W, 1f, "initial 50% width ");

            // Drag handle from x=203 to x=50 (should clamp at minFirst=80)
            Pointer(tree, SurfaceEventKind.PointerDown, 203f, 100f);
            Pointer(tree, SurfaceEventKind.PointerMove, 50f, 100f);
            Pointer(tree, SurfaceEventKind.PointerUp, 50f, 100f);
            tree.Layout(406f, 200f);
            Assert.Near(80f, tree.FindByTag("left")!.LayoutRect.W, 1f, "clamped minFirst ");

            // Double-click handle resets to initialRatio (0.4 -> 160px)
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 83f, Y = 100f, Button = 0, Clicks = 2 });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = 83f, Y = 100f, Button = 0 });
            tree.Layout(406f, 200f);
            Assert.Near(160f, tree.FindByTag("left")!.LayoutRect.W, 1f, "double-click reset to 0.4 ");
        });

        Test.Run("RichText renders inline spans, triggers LinkSpan clicks, and updates reactively", () =>
        {
            int linkClicks = 0;
            var highlight = State("v1");
            using var tree = new UiTree(() =>
                RichText(() =>
                [
                    Span("Hello "),
                    CodeSpan(highlight.Get()),
                    Span(" "),
                    LinkSpan("docs", () => linkClicks++),
                ]).Width(300f));

            var scene = new Scene.Scene();
            tree.Paint(scene, 300f, 100f, 1f);
            Assert.Greater(scene.Ops.Count, 0, "RichText painted ops ");

            // Find the clickable link token and click its center
            Element? linkEl = FindInteractive(tree.Root);
            Assert.NotNull(linkEl, "LinkSpan interactive element found ");
            var lr = linkEl!.LayoutRect;
            Click(tree, lr.X + lr.W * 0.5f, lr.Y + lr.H * 0.5f);
            Assert.Equal(1, linkClicks, "LinkSpan clicked ");

            highlight.Set("v2");
            tree.Paint(scene, 300f, 100f, 1f);
            Assert.True(CollectAllText(tree.Root).Contains("v2"), "reactive RichText updated to v2");
        });

        Test.Run("UiWindowHost recovers from SurfaceDeviceLostException via fallback renderer and respects ShouldCloseHandler", () =>
        {
            int primaryCreates = 0;
            int fallbackRenders = 0;
            var host = new UiWindowHost(
                buildView: () => Label("Recovery Test"),
                rendererFactory: _ =>
                {
                    primaryCreates++;
                    return new FailingGpuRenderer(failOnRender: primaryCreates == 1, throwOnCreate: primaryCreates > 1);
                },
                fallbackRendererFactory: _ => new CountingFallbackRenderer(() => fallbackRenders++));

            host.ShouldCloseHandler = () => false;
            Assert.False(host.ShouldClose(), "ShouldCloseHandler vetoed close");

            var fakeWin = new FakeRecoveryWindow();
            host.Attach(fakeWin);
            host.SurfaceEvent(new SurfaceEvent { Kind = SurfaceEventKind.Frame });

            Assert.Equal(2, primaryCreates, "retried primary renderer once before falling back ");
            Assert.Equal(1, fallbackRenders, "fallback CPU renderer rendered frame ");
            Assert.Equal("CPU Fallback", host.RendererName, "active renderer switched to fallback ");
            Assert.Equal(1, host.FramesDrawn, "frame presented cleanly ");
            host.Closed();
        });

        Test.Run("UiAccessibilityTree exposes semantic widgets, flattens layout boxes, hit-tests, and performs actions", () =>
        {
            int clicks = 0;
            var checkedSig = State(false);
            var switchSig = State(true);
            var sliderSig = State(25f);
            var textSig = State("hello");
            var tabSig = State(0);
            var events = new List<AccessibilityEvent>();

            using var tree = new UiTree(() =>
                Column(
                    Box(Box(PrimaryButton("Save", () => clicks++).WithTag("btn-save").Size(100f, 36f))),
                    Checkbox(checkedSig, "Remember").WithTag("chk-rem"),
                    Switch(switchSig, "Dark").WithTag("sw-dark"),
                    Slider(sliderSig, 0f, 100f).WithTag("sl-vol").Size(160f, 28f),
                    TextInput(textSig, "Name").WithTag("in-name").Size(180f, 36f),
                    Tabs(tabSig, "One", "Two").WithTag("tabs"),
                    Box(Label("Decorative")).AccessibleHidden()
                ).Gap(8f).Padding(10f));

            tree.Accessibility.Changed += e => events.Add(e);
            tree.Layout(400f, 400f);

            AccessibilityNode root = tree.Accessibility.GetNode(tree.Accessibility.RootId)!;
            Assert.Equal(AccessibilityRole.Window, root.Role, "root role ");
            // Wrapper Box(Box(Button)) flattened; hidden Box excluded -> 6 top-level semantic nodes!
            Assert.Equal(6, root.ChildIds.Length, "flattened semantic child count ");

            AccessibilityNode btn = tree.Accessibility.GetNode(root.ChildIds[0])!;
            Assert.Equal(AccessibilityRole.Button, btn.Role, "button role ");
            Assert.Equal("Save", btn.Name, "button auto-name ");
            Assert.Equal("btn-save", btn.AutomationId, "button automationId ");
            Assert.Equal(0, btn.ChildIds.Length, "leaf button hides inner text node ");
            Assert.True(tree.Accessibility.PerformAction(btn.Id, AccessibilityAction.Click), "a11y click button");
            Assert.Equal(1, clicks, "button click invoked via a11y ");

            // HitTest finds button at its layout center
            int hitId = tree.Accessibility.HitTest(btn.BoundsDip.X + 10, btn.BoundsDip.Y + 10);
            Assert.Equal(btn.Id, hitId, "a11y HitTest hits button ");

            // Toggle Checkbox & Switch via a11y
            AccessibilityNode chk = tree.Accessibility.GetNode(root.ChildIds[1])!;
            Assert.Equal(AccessibilityRole.CheckBox, chk.Role, "checkbox role ");
            Assert.False((chk.State & AccessibilityState.Checked) != 0, "checkbox initially unchecked");
            Assert.True(tree.Accessibility.PerformAction(chk.Id, AccessibilityAction.Toggle), "a11y toggle checkbox");
            Assert.True(checkedSig.Peek(), "checkbox signal toggled true");
            Assert.True((tree.Accessibility.GetNode(chk.Id)!.State & AccessibilityState.Checked) != 0, "checkbox state now checked");

            AccessibilityNode sw = tree.Accessibility.GetNode(root.ChildIds[2])!;
            Assert.Equal(AccessibilityRole.Switch, sw.Role, "switch role ");
            Assert.True(tree.Accessibility.PerformAction(sw.Id, AccessibilityAction.Toggle), "a11y toggle switch");
            Assert.False(switchSig.Peek(), "switch toggled false");

            // Slider SetNumericValue & Increment via a11y
            AccessibilityNode sl = tree.Accessibility.GetNode(root.ChildIds[3])!;
            Assert.Equal(AccessibilityRole.Slider, sl.Role, "slider role ");
            Assert.True(tree.Accessibility.PerformAction(sl.Id, AccessibilityAction.SetNumericValue, numericArg: 60.0), "a11y set slider");
            Assert.Near(60f, sliderSig.Peek(), 0.01f, "slider value 60 ");
            Assert.True(tree.Accessibility.PerformAction(sl.Id, AccessibilityAction.Increment), "a11y increment slider");
            Assert.Near(65f, sliderSig.Peek(), 0.01f, "slider incremented to 65 ");

            // TextInput Focus & SetValue via a11y
            AccessibilityNode input = tree.Accessibility.GetNode(root.ChildIds[4])!;
            Assert.Equal(AccessibilityRole.TextInput, input.Role, "input role ");
            Assert.Equal("hello", input.Value, "input initial value ");
            Assert.True(tree.Accessibility.PerformAction(input.Id, AccessibilityAction.Focus), "a11y focus input");
            Assert.Equal(input.Id, tree.Accessibility.FocusedId, "a11y FocusedId tracks focus ");
            Assert.True(events.Any(e => e.Kind == AccessibilityEventKind.FocusChanged && e.NodeId == input.Id), "FocusChanged event fired");
            Assert.True(tree.Accessibility.PerformAction(input.Id, AccessibilityAction.SetValue, stringArg: "world"), "a11y set input value");
            Assert.Equal("world", textSig.Peek(), "input signal updated ");

            // Tabs exposes TabList -> Tab children with Selected state
            AccessibilityNode tabList = tree.Accessibility.GetNode(root.ChildIds[5])!;
            Assert.Equal(AccessibilityRole.TabList, tabList.Role, "tabList role ");
            Assert.Equal(2, tabList.ChildIds.Length, "2 tab children ");
            AccessibilityNode tab0 = tree.Accessibility.GetNode(tabList.ChildIds[0])!;
            AccessibilityNode tab1 = tree.Accessibility.GetNode(tabList.ChildIds[1])!;
            Assert.Equal(AccessibilityRole.Tab, tab0.Role, "tab0 role ");
            Assert.True((tab0.State & AccessibilityState.Selected) != 0, "tab0 selected");
            Assert.False((tab1.State & AccessibilityState.Selected) != 0, "tab1 unselected");
        });
    }

    private static Element? FindInteractive(Element root)
    {
        if (root.ClickHandler is not null) return root;
        for (int i = 0; i < root.Children.Count; i++)
        {
            if (FindInteractive(root.Children[i]) is { } hit) return hit;
        }
        return null;
    }

    private static string CollectAllText(Element root)
    {
        string s = root.TextContent;
        for (int i = 0; i < root.Children.Count; i++) s += CollectAllText(root.Children[i]);
        return s;
    }

    private sealed class FailingGpuRenderer(bool failOnRender, bool throwOnCreate) : Scene.ISurfaceRenderer
    {
        public string Name => "MockGPU";
        public void InvalidateSize() { }
        public bool Render(Scene.Scene scene)
        {
            if (throwOnCreate) throw new InvalidOperationException("GPU permanently unavailable");
            if (failOnRender) throw new Scene.SurfaceDeviceLostException("VK_ERROR_DEVICE_LOST");
            return true;
        }
        public void Dispose() { }
    }

    private sealed class CountingFallbackRenderer(Action onRender) : Scene.ISurfaceRenderer
    {
        public string Name => "CPU Fallback";
        public void InvalidateSize() { }
        public bool Render(Scene.Scene scene) { onRender(); return true; }
        public void Dispose() { }
    }

    private sealed class FakeRecoverySurface : ISurface
    {
        public SurfaceNative Native => default;
        public SurfaceSize Size() => new(320, 200, 1);
        public void RequestFrame() { }
        public double RefreshRate() => 60;
        public void PresentPixels(ReadOnlySpan<byte> pixels, int stride, int width, int height) { }
        public void MarkPresented() { }
        public void SetTextInput(in TextInputState state) { }
        public void SetCursor(Cursor cursor) { }
        public void Dispose() { }
    }

    private sealed class FakeRecoveryWindow : IWindow
    {
        public nint Handle => 0;
        public ISurface? Surface { get; } = new FakeRecoverySurface();
        public string Title { get; set; } = "";
        public bool IsVisible => true;
        public void Show() { }
        public void ShowInactive() { }
        public void Hide() { }
        public void Close() { }
        public void Activate() { }
        public DipRect Bounds { get; set; }
        public DipSize ContentSize { get; set; }
        public DipSize MinSize { get; set; }
        public bool IsResizable => true;
        public bool IsMinimized => false;
        public bool IsMaximized => false;
        public void BeginDragMove() { }
        public void Minimize() { }
        public void ToggleMaximize() { }
        public void Dispose() { }
    }
}
