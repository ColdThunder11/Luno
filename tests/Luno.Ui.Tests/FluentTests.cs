using Luno.Core;
using Luno.Testing;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Ui.Tests;

internal static class FluentTests
{
    private sealed record Item(int Id, string Name);

    internal static void Run()
    {
        Test.Run("ForEach replaces stale snapshots, tracks position and scopes empty content", () =>
        {
            var items = State(new List<Item> { new(1, "one"), new(2, "two") });
            int disposed = 0;
            using var tree = new UiTree(() => ForEach(items, x => x.Id, (item, index) =>
            {
                Reactive.Reactive.OnCleanup(() => disposed++);
                return Label(() => $"{index.Value}:{item.Name}");
            }, empty: () => Label("empty")));
            var second = tree.Root.Children[1];
            items.Value = [items.Peek()[1], new(1, "new")];
            Assert.True(ReferenceEquals(second, tree.Root.Children[0]));
            Assert.Equal("0:two", second.TextContent);
            Assert.Equal("1:new", tree.Root.Children[1].TextContent);
            Assert.Equal(1, disposed);
            items.Value = [];
            Assert.Equal(3, disposed);
            Assert.Equal("empty", tree.Root.Children.Single().TextContent);
            items.Value = [new(3, "three")];
            Assert.Equal("0:three", tree.Root.Children.Single().TextContent);
        });

        Test.Run("ForEachLive keeps the focused row and refreshes its item and index", () =>
        {
            var items = State<Item[]>([new(1, "one")]);
            int builds = 0;
            using var tree = new UiTree(() => ForEachLive(items, x => x.Id, (item, index) =>
            {
                builds++;
                return Label(() => $"{index.Value}:{item.Value.Name}").Focusable();
            }));
            var row = tree.Root.Children.Single();
            tree.Focus(row);
            items.Value = [new(2, "two"), new(1, "changed")];
            Assert.Equal(2, builds);
            Assert.True(ReferenceEquals(row, tree.Focused));
            Assert.Equal("1:changed", row.TextContent);
            items.Value = [];
            Assert.Null(tree.Focused);
        });

        Test.Run("Context shadows and restores providers across delayed branches and lists", () =>
        {
            var show = State(false);
            var items = State<int[]>([]);
            using var tree = new UiTree(() => Provide("outer", () => Column(
                Provide("inner", () => Show(show, () => ForEach(items, i => i, _ => Label(Use<string>())))),
                Label(Use<string>()))));
            Assert.Equal("outer", tree.Root.Children[1].TextContent);
            show.Value = true;
            items.Value = [1];
            Assert.Equal("inner", tree.Root.Children[0].Children.Single().Children.Single().TextContent);
            Assert.Throws<InvalidOperationException>(() => Use<string>());
        });

        Test.Run("Reactive fluent properties, theme changes, decoration and modifier independence", () =>
        {
            var width = State(120f);
            var done = State(false);
            var shared = Modifier.Create().Padding(3).Gap(2);
            var color = State(Color.White);
            using var tree = new UiTree(() => Column(
                Label("item").Apply(shared.Radius(4)).Width(width).Muted(done).Strikethrough(done),
                Box().Apply(shared).Padding(5).Disabled(done).Visible(() => !done.Value).Background(color)));
            var label = tree.Root.Children[0];
            var box = tree.Root.Children[1];
            Assert.Near(3, label.Style.Padding!.Value.Left);
            Assert.Near(5, box.Style.Padding!.Value.Left);
            Assert.Null(box.Style.Radius);
            Assert.Equal(Color.White, box.Style.Background!.Value);
            width.Value = 150;
            done.Value = true;
            tree.Theme.Value = Theme.Light;
            Assert.True(box.IsDisabled && box.Style.Visible == false);
            Assert.Equal(Theme.Light.TextMuted, label.Style.TextColor!.Value);
            var scene = new Scene.Scene();
            tree.Paint(scene, 300, 200, 1);
            Assert.Near(150, label.LayoutRect.W);
            Assert.True(scene.Ops.Any(op => op.Kind == Scene.OpKind.Fill && op.Color == Theme.Light.TextMuted));
            done.Value = false;
            Assert.Equal(Theme.Light.Text, label.Style.TextColor!.Value);
            Assert.False(label.Style.Strikethrough!.Value);
        });

        Test.Run("Deferred dialogs and image placeholders retain their own context", () =>
        {
            var open = State(false);
            var image = State<Scene.Image?>(null);
            using var tree = new UiTree(() => Provide("page", () => Column(
                Dialog(open, "test", () => Label(Use<string>()).WithTag("body")),
                Image(image, placeholder: () => Label(Use<string>()).WithTag("loading")).Cover().Size(100))));
            Assert.Equal("page", tree.FindByTag("loading")!.TextContent);
            open.Value = true;
            Assert.Equal("page", tree.FindByTag("body")!.TextContent);
            image.Value = new Scene.Image { W = 200, H = 100, Pix = new byte[80000] };
            var scene = new Scene.Scene();
            tree.Paint(scene, 300, 200, 1);
            Assert.Near(100, scene.Ops.Single(op => op.Kind == Scene.OpKind.Image).Src.W);
        });

        Test.Run("Grid ignores hidden cells and Stack layers and positions children", () =>
        {
            using var tree = new UiTree(() => Grid(2,
                Box().Height(20), Box().Visible(false), Box().Height(40),
                Stack(Box(), Box().Size(8).Bottom(2).Right(4)).Height(30)
            ).Gap(10).Padding(5));
            tree.Layout(220, 120);
            var cells = tree.Root.Children;
            Assert.Near(100, cells[0].LayoutRect.W);
            Assert.Near(115, cells[2].LayoutRect.X);
            Assert.Near(55, cells[3].LayoutRect.Y);
            Assert.Near(100, cells[3].Children[0].LayoutRect.W);
            Assert.Near(93, cells[3].Children[1].LayoutRect.X);
            Assert.Near(75, cells[3].Children[1].LayoutRect.Y);
            Assert.Throws<ArgumentOutOfRangeException>(() => Grid(0));
        });
    }
}
