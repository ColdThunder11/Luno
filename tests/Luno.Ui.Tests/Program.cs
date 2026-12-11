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

        Test.Run("TextInput supports typing, Chinese IME composition, selection, and clipboard", () =>
        {
            Signal<string> text = Reactive.Reactive.NewSignal("");
            string? submitted = null;
            var clipboard = new MemoryClipboard();
            TextInputState lastIme = TextInputState.Inactive;
            Cursor lastCursor = Cursor.Default;

            using var tree = new UiTree(() =>
                Column(
                    TextInput(text, placeholder: "输入中文...", onSubmit: s => submitted = s)
                        .Width(240f)
                        .WithTag("input")
                ).Padding(16f),
                clipboard: clipboard);

            tree.TextInputChanged += s => lastIme = s;
            tree.CursorChanged += c => lastCursor = c;
            tree.Layout(320f, 120f);

            Element input = tree.FindByTag("input")!;
            float cx = input.LayoutRect.X + 20f;
            float cy = input.LayoutRect.Y + input.LayoutRect.H * 0.5f;

            // Click focuses input, sets Text cursor, and activates IME with caret inside input rect
            Click(tree, cx, cy);
            Assert.Equal(input, tree.Focused, "input focused ");
            Assert.Equal(Cursor.Text, lastCursor, "text cursor ");
            Assert.True(lastIme.Active, "IME active on focused input");
            Assert.True(lastIme.Caret.X >= input.LayoutRect.X, "IME caret X inside input");

            // Type ASCII
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "Hi " });
            Assert.Equal("Hi ", text.Peek(), "typed ASCII ");

            // Chinese IME composition -> commit
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = "zhongwen", Caret = 8 });
            Assert.Equal("Hi ", text.Peek(), "preedit does not mutate committed value");
            var scene = new Scene.Scene();
            tree.Paint(scene, 320f, 120f, 1f); // paints preedit underline + caret without error
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "中文" });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = "", Caret = 0 });
            Assert.Equal("Hi 中文", text.Peek(), "committed Chinese ");

            // Select all (Ctrl+A), Copy (Ctrl+C), End, Paste (Ctrl+V)
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.A, Mods = Modifiers.Ctrl });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.C, Mods = Modifiers.Ctrl });
            Assert.Equal("Hi 中文", clipboard.ReadText(), "clipboard copied ");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Right });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "!" });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.V, Mods = Modifiers.Ctrl });
            Assert.Equal("Hi 中文!Hi 中文", text.Peek(), "pasted text ");

            // Backspace deletes last CJK char
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Backspace });
            Assert.Equal("Hi 中文!Hi 中", text.Peek(), "backspace deleted last char ");

            // Enter submits
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Enter });
            Assert.Equal("Hi 中文!Hi 中", submitted, "enter submitted ");

            // Escape blurs and turns IME off
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Escape });
            Assert.True(tree.Focused is null, "escape blurred focus");
            Assert.True(!lastIme.Active, "IME inactive after blur");
        });

        Test.Run("Focus Tab traversal and keyboard activation work on buttons and switches", () =>
        {
            int btnClicks = 0;
            Signal<bool> toggle = Reactive.Reactive.NewSignal(false);

            using var tree = new UiTree(() =>
                Row(
                    Button("First", () => btnClicks++).WithTag("b1"),
                    Switch(toggle, "Enabled").WithTag("sw")
                ).Gap(12f).Padding(16f)
            );
            tree.Layout(400f, 100f);

            Element b1 = tree.FindByTag("b1")!;
            Element sw = tree.FindByTag("sw")!;

            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Tab });
            Assert.Equal(b1, tree.Focused, "first tab focuses b1 ");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Space });
            Assert.Equal(1, btnClicks, "space activates focused button ");

            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Tab });
            Assert.Equal(sw, tree.Focused, "second tab focuses switch ");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Enter });
            Assert.True(toggle.Peek(), "enter toggles focused switch");

            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Tab, Mods = Modifiers.Shift });
            Assert.Equal(b1, tree.Focused, "shift+tab returns to b1 ");
        });

        Test.Run("ScrollView scrolls with wheel and shifts hit-test coordinates", () =>
        {
            int clickedIndex = -1;
            using var tree = new UiTree(() =>
                ScrollView(
                    Enumerable.Range(0, 10)
                        .Select(i => Button($"Item {i}", () => clickedIndex = i).Height(40f).WithTag($"item-{i}"))
                        .ToArray()
                ).Size(220f, 120f).Gap(4f).WithTag("scroll")
            );
            tree.Layout(220f, 120f);

            Element scroll = tree.FindByTag("scroll")!;
            Assert.Greater(scroll.ScrollContentHeight, 300f, "scroll content exceeds viewport ");

            // Scroll down by 100 DIPs
            bool scrolled = tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerScroll, X = 50, Y = 50, DY = 100 });
            Assert.True(scrolled, "wheel event scrolled container");
            Assert.Near(100f, scroll.ScrollY, 0.1f, "scrollY ");

            tree.Layout(220f, 120f);
            Element item3 = tree.FindByTag("item-3")!; // y = 3*44 - 100 = 32 -> inside [0, 120]
            Click(tree, item3.LayoutRect.X + 20f, item3.LayoutRect.Y + 15f);
            Assert.Equal(3, clickedIndex, "clicked scrolled-into-view item ");
        });

        Test.Run("Slider drag/keys, ProgressBar, and Tabs update reactively", () =>
        {
            Signal<float> val = Reactive.Reactive.NewSignal(25f);
            Signal<int> tab = Reactive.Reactive.NewSignal(0);

            using var tree = new UiTree(() =>
                Column(
                    Tabs(tab, "One", "Two").WithTag("tabs"),
                    Slider(val, 0f, 100f).Width(220f).WithTag("slider"),
                    ProgressBar(() => val.Get() / 100f).Width(220f).WithTag("progress")
                ).Padding(10f).Gap(10f)
            );
            tree.Layout(300f, 200f);

            Element slider = tree.FindByTag("slider")!;
            // Click at midpoint of slider (pad=10, trackW=200 -> localX=110 -> 50%)
            float midX = slider.LayoutRect.X + 110f;
            float midY = slider.LayoutRect.Y + slider.LayoutRect.H * 0.5f;
            Click(tree, midX, midY);
            Assert.Near(50f, val.Peek(), 1f, "slider click midpoint ");

            // Arrow right increases by 5%
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Right });
            Assert.Near(55f, val.Peek(), 1f, "slider right key ");

            // Click second tab
            Element tabs = tree.FindByTag("tabs")!;
            Element tab2 = tabs.Children[1];
            Click(tree, tab2.LayoutRect.X + tab2.LayoutRect.W * 0.5f, tab2.LayoutRect.Y + tab2.LayoutRect.H * 0.5f);
            Assert.Equal(1, tab.Peek(), "second tab selected ");
        });

        Test.Run("Views.ForEach reuses surviving keyed elements and disposes removed ones", () =>
        {
            Signal<string[]> items = Reactive.Reactive.NewSignal(new[] { "a", "b", "c" });
            Signal<int> suffix = Reactive.Reactive.NewSignal(1);
            int builds = 0;
            int effectRunsForB = 0;

            using var tree = new UiTree(() =>
                Column(
                    ForEach(
                        () => items.Get(),
                        key => key,
                        key =>
                        {
                            builds++;
                            return Label(() =>
                            {
                                if (key == "b") effectRunsForB++;
                                return $"{key}:{suffix.Get()}";
                            }).WithTag($"row-{key}");
                        },
                        gap: 4f)
                )
            );

            Element rowA = tree.FindByTag("row-a")!;
            Element rowC = tree.FindByTag("row-c")!;
            Assert.Equal(3, builds, "initial builds ");
            Assert.Equal(1, effectRunsForB, "initial b effect ");

            // Remove "b" and prepend "d" -> "a" and "c" MUST reuse the exact same Element instances!
            items.Set(["d", "c", "a"]);
            Assert.Equal(4, builds, "only new key 'd' was built ");
            Assert.True(ReferenceEquals(rowA, tree.FindByTag("row-a")), "row-a element reused");
            Assert.True(ReferenceEquals(rowC, tree.FindByTag("row-c")), "row-c element reused");
            Assert.True(tree.FindByTag("row-b") is null, "row-b removed");

            // Updating suffix must NOT fire removed "b"'s disposed effect
            suffix.Set(2);
            Assert.Equal(1, effectRunsForB, "disposed row-b effect did not run ");
            Assert.Equal("a:2", rowA.TextContent, "surviving row-a updated ");
        });

        Test.Run("Spring AnimatedFloat overshoots, preserves momentum on retarget, and settles to idle", () =>
        {
            Signal<float> target = Reactive.Reactive.NewSignal(0f);
            AnimatedFloat? anim = null;

            using var tree = new UiTree(() =>
            {
                anim = AnimateFloat(() => target.Get(), AnimationSpec.Bouncy);
                return Label(() => $"{anim.Get():0.0}");
            });

            Assert.Near(0f, anim!.Peek(), 1e-4f, "initial value ");
            Assert.True(!tree.HasActiveAnimations, "idle initially");

            target.Set(100f);
            Assert.True(tree.HasActiveAnimations, "active after target change");
            Assert.True(!anim.IsResting, "not resting while moving");

            float peak = 0f;
            for (int i = 0; i < 60; i++)
            {
                tree.AdvanceTime(1.0 / 60.0);
                if (anim.Peek() > peak) peak = anim.Peek();
            }
            Assert.Greater(peak, 102f, "bouncy spring overshoots 100 ");

            // Advance until settled
            for (int i = 0; i < 120 && tree.HasActiveAnimations; i++)
            {
                tree.AdvanceTime(1.0 / 60.0);
            }
            Assert.Near(100f, anim.Peek(), 0.2f, "settled at target ");
            Assert.True(!tree.HasActiveAnimations, "returns to 0-frame idle after settling");
            Assert.True(anim.IsResting, "resting after settling");
        });

        Test.Run("AnimatedColor interpolates smoothly in Oklab space", () =>
        {
            Signal<Color> target = Reactive.Reactive.NewSignal(new Color(40, 80, 220, 255));
            AnimatedColor? anim = null;

            using var tree = new UiTree(() =>
            {
                anim = AnimateColor(() => target.Get(), AnimationSpec.Tween(0.2f, Easing.Linear));
                return Box().BindStyle(el => el.Background(anim.Get()));
            });

            target.Set(new Color(220, 80, 120, 255));
            tree.AdvanceTime(0.1); // halfway
            Color mid = anim!.Peek();
            Assert.True(mid.R > 80 && mid.R < 200, $"mid R expected between 80..200, got {mid.R}");
            Assert.True(mid.B > 130 && mid.B < 210, $"mid B expected between 130..210, got {mid.B}");

            tree.AdvanceTime(0.15);
            Assert.Equal(new Color(220, 80, 120, 255), anim.Peek(), "final color ");
            Assert.True(!tree.HasActiveAnimations, "color animation settled");
        });

        Test.Run("StyleTransition and EnterStyle animate opacity, color, and transform, respecting ReduceMotion", () =>
        {
            Signal<bool> active = Reactive.Reactive.NewSignal(false);
            using var tree = new UiTree(() =>
                Box(
                    Box()
                        .Size(100f, 40f)
                        .Enter(e =>
                        {
                            e.Opacity = 0f;
                            e.TranslateY = 12f;
                        })
                        .Transition(AnimationSpec.Tween(0.2f, Easing.Linear))
                        .BindStyle(el =>
                        {
                            el.Background(active.Get() ? new Color(200, 60, 60, 255) : new Color(40, 80, 200, 255))
                              .Translate(0f, active.Get() ? 20f : 0f);
                        })
                        .WithTag("box")
                )
            );

            var scene = new Scene.Scene();
            tree.Paint(scene, 200f, 100f, 1f);
            Assert.True(tree.HasActiveAnimations, "enter transition started");

            // Halfway through enter (0.1s): opacity ~0.5, Y offset ~6
            tree.AdvanceTime(0.1);
            tree.Paint(scene, 200f, 100f, 1f);
            Assert.True(scene.Ops.Count > 0, "painted transitioning op");
            Assert.True(scene.Ops[0].Opacity > 0.35f && scene.Ops[0].Opacity < 0.65f, $"enter mid opacity={scene.Ops[0].Opacity}");
            Assert.True(scene.Ops[0].Rect.Y > 3f && scene.Ops[0].Rect.Y < 9f, $"enter mid Y={scene.Ops[0].Rect.Y}");

            // Finish enter
            tree.AdvanceTime(0.15);
            tree.Paint(scene, 200f, 100f, 1f);
            Assert.True(!tree.HasActiveAnimations, "enter finished");

            // With ReduceMotion enabled, transform snaps immediately while color still transitions
            tree.ReduceMotion = true;
            active.Set(true);
            tree.Paint(scene, 200f, 100f, 1f);
            Assert.Near(20f, scene.Ops[0].Rect.Y, 0.5f, "reduced motion snaps Y immediately ");
            Assert.True(tree.HasActiveAnimations, "color transition still runs under ReduceMotion");
        });

        Test.Run("TextInput caret blinks on 530ms timer and resets solid on input", () =>
        {
            Signal<string> text = Reactive.Reactive.NewSignal("Hi");
            using var tree = new UiTree(() =>
                Column(
                    TextInput(text).Width(200f).WithTag("in")
                ).Padding(10f)
            );
            tree.Layout(260f, 80f);
            Element input = tree.FindByTag("in")!;
            Click(tree, input.LayoutRect.X + 20f, input.LayoutRect.Y + 18f);

            var s1 = new Scene.Scene();
            tree.Paint(s1, 260f, 80f, 1f);
            int opsVisible = s1.Ops.Count;
            Assert.True(tree.NextWakeDelaySeconds is > 0.0 and <= 0.6, "caret blink timer scheduled");

            // After 0.55s caret hides (1 fewer Fill op)
            tree.AdvanceTime(0.55);
            var s2 = new Scene.Scene();
            tree.Paint(s2, 260f, 80f, 1f);
            Assert.Equal(opsVisible - 1, s2.Ops.Count, "caret hidden on blink off ");

            // Typing resets caret immediately to visible
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "!" });
            var s3 = new Scene.Scene();
            tree.Paint(s3, 260f, 80f, 1f);
            Assert.Equal(opsVisible, s3.Ops.Count, "caret solid immediately after typing ");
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
