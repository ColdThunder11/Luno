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

        Test.Run("Element OnSecondaryClick and OnContextMenu bubble and suppress tree fallback when handled", () =>
        {
            int childHits = 0, parentHits = 0, treeFallbackHits = 0, menuClicks = 0;
            using var tree = new UiTree(() =>
                Box(
                    Box(Label("inner")).Size(80, 40)
                        .OnSecondaryClick(e => { childHits++; e.Handled = true; }),
                    Box(Label("menu-target")).Size(80, 40)
                        .OnContextMenu(() => [new MenuItem("Delete", () => menuClicks++)]),
                    Box(Label("passthrough")).Size(80, 40)
                ).Direction(Direction.Row).Size(240, 40)
                 .OnSecondaryClick(_ => parentHits++));
            tree.SecondaryClick += (_, _, _) => treeFallbackHits++;
            tree.Layout(300, 120);

            // Child handles -> stops bubbling and skips tree fallback
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 20, Y = 20, Button = 1 });
            Assert.Equal(1, childHits);
            Assert.Equal(0, parentHits);
            Assert.Equal(0, treeFallbackHits);

            // OnContextMenu opens overlay menu and suppresses fallback
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 120, Y = 20, Button = 1 });
            Assert.Equal(1, tree.OverlayRoot.Children.Count);
            Assert.Equal(0, treeFallbackHits);
            tree.Layout(300, 120);
            // Right-clicking outside dismisses active context menu without falling through
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 280, Y = 100, Button = 1 });
            Assert.Equal(0, tree.OverlayRoot.Children.Count);
            Assert.Equal(0, treeFallbackHits);

            // Unhandled child bubbles to parent (which leaves Handled=false) -> falls through to tree fallback
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 200, Y = 20, Button = 1 });
            Assert.Equal(1, parentHits);
            Assert.Equal(1, treeFallbackHits);
            Assert.Equal(0, menuClicks);
        });

        Test.Run("DataGrid, VirtualGrid and TreeView invoke secondaryClick with item selection semantics", () =>
        {
            var col = new DataColumn<int>("Item", 180, i => Label($"Row {i}"));
            var gridState = new DataGridState<int>(col);
            var sel = new SelectionModel<int>();
            int[] rows = [10, 20, 30];
            int rightClickedItem = -1;
            float rx = -1, ry = -1;
            int fallback = 0;

            using var tree = new UiTree(() => DataGrid(() => rows, i => i, sel, gridState,
                rowHeight: 32,
                secondaryClick: (item, x, y) => { rightClickedItem = item; rx = x; ry = y; }));
            tree.SecondaryClick += (_, _, _) => fallback++;
            tree.Layout(240, 240);

            // Right-click row 1 (Y = 32 header + 16 = 48 -> item 10; Y = 32 + 32 + 6 = 70 -> item 20 near top padding)
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 40, Y = 70, Button = 1 });
            Assert.Equal(20, rightClickedItem);
            Assert.Near(40f, rx);
            Assert.Near(70f, ry);
            Assert.True(sel.Selected.SetEquals([20]), "unselected row auto-selected on right-click");
            Assert.Equal(0, fallback, "row secondaryClick suppresses fallback");

            // Multi-select rows 10 and 20, then right-click row 20 -> preserves multi-selection
            sel.SelectAll([10, 20]);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 40, Y = 70, Button = 1 });
            Assert.True(sel.Selected.SetEquals([10, 20]), "multi-selection preserved when right-clicking selected row");

            // Right-click empty area below all 3 rows (Y = 32 + 96 + 40 = 168) -> falls through to tree fallback
            rightClickedItem = -1;
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 40, Y = 168, Button = 1 });
            Assert.Equal(-1, rightClickedItem);
            Assert.Equal(1, fallback, "empty space falls through to tree fallback");

            // TreeView secondaryClick passes unwrapped node item
            var treeSel = new SelectionModel<string>();
            string? treeHit = null;
            using var tTree = new UiTree(() => TreeView<string, string>(
                () => ["root"], s => s, _ => [], _ => false, s => Label(s), treeSel,
                rowHeight: 30, secondaryClick: (item, _, _) => treeHit = item));
            tTree.Layout(200, 120);
            tTree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 30, Y = 15, Button = 1 });
            Assert.Equal("root", treeHit);
            Assert.True(treeSel.Contains("root"));

            // VirtualGrid secondaryClick selects tile and fires callback
            var vgSel = new SelectionModel<int>();
            int vgHit = -1;
            using var vgTree = new UiTree(() => VirtualGrid(() => rows, i => i, vgSel,
                i => Label(i.ToString()), cellWidth: 80, cellHeight: 60,
                secondaryClick: (item, _, _) => vgHit = item));
            vgTree.Layout(260, 140);
            vgTree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = 110, Y = 30, Button = 1 });
            Assert.Equal(20, vgHit);
            Assert.True(vgSel.Contains(20));
        });

        Test.Run("DataColumn defaultDescending sorts descending on first click and ascending on second click", () =>
        {
            var col = new DataColumn<int>("CPU", 160, i => Label(i.ToString()).WithTag($"r{i}"),
                (a, b) => a.CompareTo(b), defaultDescending: true);
            var gridState = new DataGridState<int>(col);
            var sel = new SelectionModel<int>();
            int[] rows = [5, 42, 18];

            using var tree = new UiTree(() => DataGrid(() => rows, i => i, sel, gridState));
            tree.Layout(200, 160);

            // First click -> descending (42 at top)
            Click(tree, 40, 12);
            tree.Layout(200, 160);
            Assert.True(gridState.Order.Peek()[0].Descending);
            Assert.True(tree.FindByTag("r42")!.LayoutRect.Y < tree.FindByTag("r5")!.LayoutRect.Y);

            // Second click -> ascending (5 at top)
            Click(tree, 40, 12);
            tree.Layout(200, 160);
            Assert.False(gridState.Order.Peek()[0].Descending);
            Assert.True(tree.FindByTag("r5")!.LayoutRect.Y < tree.FindByTag("r42")!.LayoutRect.Y);
        });

        Test.Run("TitleBar supports drag-move, double-click maximize, center slot and caption buttons", () =>
        {
            int drags = 0, mins = 0, maxes = 0, closes = 0;
            var isMax = State(false);
            var isAct = State(true);
            var query = State("");

            using var tree = new UiTree(() => Column(
                TitleBar(
                    title: "任务管理器",
                    center: TextInput(query, placeholder: "搜索").Width(200).WithTag("tb-search"),
                    onDragMove: () => drags++,
                    onMinimize: () => mins++,
                    onToggleMaximize: () => { maxes++; isMax.Set(!isMax.Peek()); },
                    onClose: () => closes++,
                    isMaximized: isMax,
                    isActive: isAct,
                    height: 40f),
                Box().Grow()
            ));
            tree.Layout(800, 500);

            // Click on empty drag spacer -> BeginDragMove
            Pointer(tree, SurfaceEventKind.PointerDown, 200, 20, clicks: 1);
            Assert.Equal(1, drags);
            Assert.Equal(0, maxes);

            // Double-click on drag spacer -> ToggleMaximize
            Pointer(tree, SurfaceEventKind.PointerDown, 200, 20, clicks: 2);
            Assert.Equal(1, maxes);
            Assert.True(isMax.Peek());

            // Click center TextInput -> focuses input without triggering window drag
            Element search = tree.FindByTag("tb-search")!;
            float sx = search.LayoutRect.X + search.LayoutRect.W * 0.5f;
            Click(tree, sx, 20);
            Assert.Equal(1, drags);

            // Click caption buttons: top-left traffic lights on macOS (Close, Minimize, Maximize),
            // top-right caption buttons on Windows/Linux (Minimize, Maximize, Close)
            if (OperatingSystem.IsMacOS())
            {
                // leftSlot padding=12, each traffic light box is 14px wide with 6px gap:
                // Close center = 12 + 7 = 19, Minimize center = 12 + 14 + 6 + 7 = 39, Maximize center = 12 + 28 + 12 + 7 = 59
                Click(tree, 19, 20);
                Click(tree, 39, 20);
                Click(tree, 59, 20);
            }
            else
            {
                // Minimize (800 - 46*2.5 = 685), Maximize (800 - 46*1.5 = 731), Close (800 - 23 = 777)
                Click(tree, 685, 20);
                Click(tree, 731, 20);
                Click(tree, 777, 20);
            }
            Assert.Equal(1, mins);
            Assert.Equal(2, maxes);
            Assert.False(isMax.Peek());
            Assert.Equal(1, closes);

            // Paints cleanly in both maximized/restored and inactive states
            isAct.Set(false);
            isMax.Set(true);
            var scene = new Scene.Scene();
            tree.Paint(scene, 800, 500, 1f);
            Assert.Greater(scene.Ops.Count, 5);
        });

        Test.Run("Dialog scrolls tall body instead of shrinking/overlapping children when viewport height is short", () =>
        {
            var open = State(true);
            using var tree = new UiTree(() => Box(
                Dialog(
                    open,
                    "进程属性",
                    body: () => Column(
                        Grid(2, Enumerable.Range(0, 12).Select(i =>
                            Column(Label($"Key {i}"), Label($"Value {i}")).Padding(8f).Height(50f).WithTag($"cell-{i}")).ToArray()).Gap(8f),
                        Box(Label("Executable Path")).Height(48f).WithTag("after-grid")
                    ).Gap(10f),
                    footer: () => Row(Spacer(), Button("关闭", () => open.Set(false))).WithTag("dlg-footer"),
                    maxWidth: 520f)));

            // Short viewport: natural dialog height (~560px) exceeds viewport height (420px)
            tree.Layout(700, 420);

            Element card = tree.FindByTag("dialog-card")!;
            Element body = tree.FindByTag("dialog-body")!;
            Element lastCell = tree.FindByTag("cell-11")!;
            Element afterGrid = tree.FindByTag("after-grid")!;
            Element footer = tree.FindByTag("dlg-footer")!;

            Assert.True(card.LayoutRect.H <= 420f - 48f + 0.5f, "dialog card fits within backdrop padding");
            Assert.Greater(body.ScrollContentHeight, body.LayoutRect.H + 10f, "dialog body overflows and becomes scrollable");
            Assert.True(afterGrid.LayoutRect.Y >= lastCell.LayoutRect.Y + lastCell.LayoutRect.H - 0.5f,
                "element after Grid must not overlap last Grid row");
            Assert.Greater(footer.LayoutRect.H, 20f, "dialog footer preserves full height");

            // Wheel scrolling advances ScrollY inside dialog body
            float bx = body.LayoutRect.X + body.LayoutRect.W * 0.5f;
            float by = body.LayoutRect.Y + body.LayoutRect.H * 0.5f;
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerScroll, X = bx, Y = by, DY = 80f });
            Assert.Greater(body.ScrollY, 0f, "dialog body scrolls on mouse wheel");
        });

        Test.Run("DataGrid externalSort updates state.Order without flat-resorting caller items", () =>
        {
            var col = new DataColumn<int>("Val", 160, i => Label(i.ToString()).WithTag($"e{i}"),
                (a, b) => a.CompareTo(b), defaultDescending: true);
            var gridState = new DataGridState<int>(col);
            var sel = new SelectionModel<int>();
            // Deliberately non-monotonic tree-like order (parent 10, child 2, sibling 30)
            int[] rows = [10, 2, 30];

            using var tree = new UiTree(() => DataGrid(() => rows, i => i, sel, gridState, externalSort: true));
            tree.Layout(200, 160);

            Click(tree, 40, 12);
            tree.Layout(200, 160);
            Assert.Equal(1, gridState.Order.Peek().Count);
            Assert.True(gridState.Order.Peek()[0].Descending);
            // Order preserved verbatim because caller owns hierarchical sorting
            Assert.True(tree.FindByTag("e10")!.LayoutRect.Y < tree.FindByTag("e2")!.LayoutRect.Y);
            Assert.True(tree.FindByTag("e2")!.LayoutRect.Y < tree.FindByTag("e30")!.LayoutRect.Y);
        });

        Test.Run("Tabs accepts reactive label getters and updates text in place", () =>
        {
            var active = State(0);
            var count = State(12);
            using var tree = new UiTree(() => Tabs(active, () => $"All ({count.Get()})", () => "Apps (3)"));
            tree.Layout(300, 48);
            Assert.True(CollectAllText(tree.Root).Contains("All (12)"));
            count.Set(45);
            Assert.True(CollectAllText(tree.Root).Contains("All (45)"));
        });

        Test.Run("Row re-measures wrapped height of shrunk text siblings so they do not overlap next Column row", () =>
        {
            using var tree = new UiTree(() => Column(
                Row(
                    Label("vEthernet (WSL (Hyper-V firewall))-Npcap Packet Driver (NPCAP)-0000").FontSize(13.5f).WithTag("long-name"),
                    Badge("已连接"),
                    Spacer(),
                    Label("↓ 0 Kbps  ↑ 3 Kbps").FontSize(12.5f).WithTag("speed")
                ).Gap(8f).WithTag("header-row"),
                Label("Hyper-V Virtual Ethernet Adapter").FontSize(12f).WithTag("desc-line")
            ).Gap(4f).Padding(10f, 12f).Width(360f));

            tree.Layout(400, 300);

            Element longName = tree.FindByTag("long-name")!;
            Element headerRow = tree.FindByTag("header-row")!;
            Element descLine = tree.FindByTag("desc-line")!;

            Assert.Greater(longName.LayoutRect.H, 24f, "long name wrapped to multiple lines");
            Assert.True(headerRow.LayoutRect.H >= longName.LayoutRect.H - 0.5f,
                "Row height grows to encompass wrapped text child");
            Assert.True(descLine.LayoutRect.Y >= longName.LayoutRect.Y + longName.LayoutRect.H - 0.5f,
                "next sibling below Row must not overlap wrapped text");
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
