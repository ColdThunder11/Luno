// Headless unit and integration tests for Luno.Ui: retained tree, fine-grained
// reactive bindings, Flex layout, pointer hit-testing, widgets, and Scene painting.

using System;
using System.Linq;
using Luno.Core;
using Luno.Platform;
using Luno.Raster;
using Luno.Reactive;
using Luno.Testing;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Ui.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("View runs once and signal updates only bound elements", () =>
        {
            int viewRuns = 0;
            int labelUpdates = 0;
            Signal<int> count = Reactive.Reactive.NewSignal(0);

            using var tree = new UiTree(() =>
            {
                viewRuns++;
                return Column(
                    Label(() =>
                    {
                        labelUpdates++;
                        return $"Count: {count.Get()}";
                    }).WithTag("label")
                );
            });

            Element label = tree.FindByTag("label")!;
            Assert.Equal(1, viewRuns, "view runs initially ");
            Assert.Equal(1, labelUpdates, "label effect initial run ");
            Assert.Equal("Count: 0", label.TextContent, "initial text ");

            int dirtyNotifications = 0;
            tree.DirtyChanged += () => dirtyNotifications++;
            tree.Paint(new Scene.Scene(), 300f, 200f, 1f);

            count.Set(42);
            Assert.Equal(1, viewRuns, "view must NOT re-run on signal update ");
            Assert.Equal(2, labelUpdates, "label effect ran once more ");
            Assert.Equal("Count: 42", label.TextContent, "updated text ");
            Assert.Greater(dirtyNotifications, 0, "dirty notification fired ");
        });

        Test.Run("Flex Row and Column layout with padding, gap, grow, and justify", () =>
        {
            using var tree = new UiTree(() =>
                Column(
                    Row(
                        Box().Size(50f, 30f).WithTag("left"),
                        Spacer().WithTag("spacer"),
                        Box().Size(70f, 30f).WithTag("right")
                    ).Gap(10f).Height(40f).WithTag("row"),
                    Box().FlexGrow(1f).WithTag("body")
                ).Padding(20f).Gap(12f)
            );

            tree.Layout(400f, 300f);

            Rect row = tree.FindByTag("row")!.LayoutRect;
            Rect left = tree.FindByTag("left")!.LayoutRect;
            Rect spacer = tree.FindByTag("spacer")!.LayoutRect;
            Rect right = tree.FindByTag("right")!.LayoutRect;
            Rect body = tree.FindByTag("body")!.LayoutRect;

            Assert.Near(20f, row.X, 0.1f, "row.X ");
            Assert.Near(20f, row.Y, 0.1f, "row.Y ");
            Assert.Near(360f, row.W, 0.1f, "row.W ");
            Assert.Near(40f, row.H, 0.1f, "row.H ");

            Assert.Near(20f, left.X, 0.1f, "left.X ");
            Assert.Near(50f, left.W, 0.1f, "left.W ");
            Assert.Near(25f, left.Y, 0.1f, "left centered Y ");

            // 360 - 50 - 70 - 2*10(gap) = 220
            Assert.Near(220f, spacer.W, 0.1f, "spacer.W ");
            Assert.Near(310f, right.X, 0.1f, "right.X ");
            Assert.Near(70f, right.W, 0.1f, "right.W ");

            // body fills remaining height: 300 - 40(pad) - 40(row) - 12(gap) = 208
            Assert.Near(72f, body.Y, 0.1f, "body.Y ");
            Assert.Near(208f, body.H, 0.1f, "body.H ");
        });

        Test.Run("Pointer hit-test, hover, press capture, click, and disabled state", () =>
        {
            int clicks = 0;
            int enters = 0;
            int leaves = 0;
            Signal<bool> disabled = Reactive.Reactive.NewSignal(false);

            using var tree = new UiTree(() =>
                Column(
                    PrimaryButton("Click Me", () => clicks++)
                        .Size(120f, 40f)
                        .OnPointerEnter(() => enters++)
                        .OnPointerLeave(() => leaves++)
                        .BindDisabled(() => disabled.Get())
                        .WithTag("btn")
                ).Padding(10f)
            );

            tree.Layout(300f, 200f);
            Element btn = tree.FindByTag("btn")!;
            float cx = btn.LayoutRect.X + btn.LayoutRect.W * 0.5f;
            float cy = btn.LayoutRect.Y + btn.LayoutRect.H * 0.5f;

            // Hover enter
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = cx, Y = cy });
            Assert.True(btn.IsHovered, "button hovered");
            Assert.Equal(1, enters, "enter count ");

            // Click inside
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = cx, Y = cy, Button = 0 });
            Assert.True(btn.IsPressed, "button pressed");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = cx, Y = cy, Button = 0 });
            Assert.True(!btn.IsPressed, "button released");
            Assert.Equal(1, clicks, "click fired ");

            // Press inside, release outside -> must NOT fire click
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = cx, Y = cy, Button = 0 });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = 280f, Y = 180f, Button = 0 });
            Assert.Equal(1, clicks, "release outside does not click ");
            Assert.Equal(1, leaves, "leave fired on outside move ");

            // Disable -> must ignore clicks
            disabled.Set(true);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = cx, Y = cy, Button = 0 });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = cx, Y = cy, Button = 0 });
            Assert.Equal(1, clicks, "disabled button ignores click ");
        });

        Test.Run("Checkbox widget toggles Signal<bool> on click", () =>
        {
            Signal<bool> flag = Reactive.Reactive.NewSignal(false);
            using var tree = new UiTree(() =>
                Column(
                    Checkbox(flag, "Double step").WithTag("chk")
                ).Padding(12f)
            );

            tree.Layout(300f, 120f);
            Element chk = tree.FindByTag("chk")!;
            float cx = chk.LayoutRect.X + chk.LayoutRect.W * 0.5f;
            float cy = chk.LayoutRect.Y + chk.LayoutRect.H * 0.5f;

            Assert.True(!flag.Peek(), "initially false");
            Click(tree, cx, cy);
            Assert.True(flag.Peek(), "toggled to true");
            Click(tree, cx, cy);
            Assert.True(!flag.Peek(), "toggled back to false");
        });

        Test.Run("Ui.Show mounts and unmounts branch and disposes reactive effects", () =>
        {
            Signal<bool> visible = Reactive.Reactive.NewSignal(false);
            Signal<int> innerValue = Reactive.Reactive.NewSignal(1);
            int innerEffectRuns = 0;

            using var tree = new UiTree(() =>
                Column(
                    Show(
                        () => visible.Get(),
                        () => Label(() =>
                        {
                            innerEffectRuns++;
                            return $"Inner {innerValue.Get()}";
                        }).WithTag("inner"))
                )
            );

            Assert.True(tree.FindByTag("inner") is null, "initially unmounted");
            Assert.Equal(0, innerEffectRuns, "no inner effect runs yet ");

            // Mount branch
            visible.Set(true);
            Element? inner = tree.FindByTag("inner");
            Assert.True(inner is not null, "mounted inner element");
            Assert.Equal("Inner 1", inner!.TextContent, "initial inner text ");
            Assert.Equal(1, innerEffectRuns, "inner effect ran once ");

            // Update signal while mounted
            innerValue.Set(2);
            Assert.Equal("Inner 2", inner.TextContent, "updated inner text ");
            Assert.Equal(2, innerEffectRuns, "inner effect ran twice ");

            // Unmount branch -> inner effect must be disposed and stop reacting!
            visible.Set(false);
            Assert.True(tree.FindByTag("inner") is null, "unmounted inner element");
            innerValue.Set(3);
            Assert.Equal(2, innerEffectRuns, "disposed inner effect must NOT run ");
        });

        Test.Run("UiTree paints Scene and renders via RasterRenderer with theme switching", () =>
        {
            using var tree = new UiTree(() =>
                Column(
                    Card(
                        Label("Hello Luno.Ui").FontSize(20f),
                        PrimaryButton("Action")
                    )
                ).Padding(20f)
            );

            var scene = new Scene.Scene();
            var raster = new RasterRenderer();
            var imgDark = new RasterImage(320, 200);
            tree.Paint(scene, 320f, 200f, 1f);
            Assert.Greater(scene.Ops.Count, 2, "painted scene ops ");
            Assert.Greater(scene.Glyphs.Count, 5, "painted scene glyphs ");
            raster.Render(imgDark, scene);

            // Switch to Light theme and verify background corner pixel flips from dark to light.
            tree.Theme.Set(Theme.Light);
            var imgLight = new RasterImage(320, 200);
            tree.Paint(scene, 320f, 200f, 1f);
            raster.Render(imgLight, scene);

            byte darkR = imgDark.Pixels[2];  // BGRA -> R at index 2
            byte lightR = imgLight.Pixels[2];
            Assert.True(darkR < 40, $"dark corner R expected < 40, got {darkR}");
            Assert.True(lightR > 220, $"light corner R expected > 220, got {lightR}");
        });

        return Test.Exit();
    }

    private static void Click(UiTree tree, float x, float y)
    {
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = x, Y = y });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = x, Y = y, Button = 0 });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = x, Y = y, Button = 0 });
    }
}
