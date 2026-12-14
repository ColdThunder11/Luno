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
    }
}
