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
        DesktopTests.Run();
        var shortcut = OperatingSystem.IsMacOS() ? Modifiers.Super : Modifiers.Ctrl;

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

            // Select all, copy, End, paste
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.A, Mods = shortcut });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.C, Mods = shortcut });
            Assert.Equal("Hi 中文", clipboard.ReadText(), "clipboard copied ");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Right });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "!" });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.V, Mods = shortcut });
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
            Element tab2 = tabs.Children[1].Children[1];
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

        Test.Run("FlexWrap wraps row items onto multiple lines cleanly", () =>
        {
            using var tree = new UiTree(() =>
                Box(
                    Row(
                        Box().Size(80f, 24f).WithTag("a"),
                        Box().Size(80f, 24f).WithTag("b"),
                        Box().Size(80f, 24f).WithTag("c")
                    ).Wrap().Gap(10f).Width(180f)
                )
            );
            tree.Layout(300f, 200f);

            Rect a = tree.FindByTag("a")!.LayoutRect;
            Rect b = tree.FindByTag("b")!.LayoutRect;
            Rect c = tree.FindByTag("c")!.LayoutRect;

            Assert.Near(0f, a.X, 0.5f, "a.X ");
            Assert.Near(0f, a.Y, 0.5f, "a.Y ");
            Assert.Near(90f, b.X, 0.5f, "b.X ");
            Assert.Near(0f, b.Y, 0.5f, "b.Y ");
            Assert.Near(0f, c.X, 0.5f, "c wrapped to line 2 X ");
            Assert.Near(34f, c.Y, 0.5f, "c wrapped to line 2 Y ");
        });

        Test.Run("Absolute positioning and ZIndex control paint order and reverse hit-testing", () =>
        {
            string clicked = "";
            using var tree = new UiTree(() =>
                Box(
                    Box().Absolute(left: 10f, top: 10f).Size(80f, 80f).ZIndex(10)
                        .Background(new Color(200, 50, 50, 255))
                        .OnClick(() => clicked = "front")
                        .WithTag("front"),
                    Box().Absolute(left: 10f, top: 10f).Size(80f, 80f).ZIndex(1)
                        .Background(new Color(50, 50, 200, 255))
                        .OnClick(() => clicked = "back")
                        .WithTag("back"),
                    Box().Absolute(right: 12f, bottom: 14f).Size(40f, 20f).WithTag("corner")
                ).Size(200f, 150f)
            );

            var scene = new Scene.Scene();
            tree.Paint(scene, 200f, 150f, 1f);

            Rect corner = tree.FindByTag("corner")!.LayoutRect;
            Assert.Near(148f, corner.X, 0.5f, "right-anchored X ");
            Assert.Near(116f, corner.Y, 0.5f, "bottom-anchored Y ");

            // Higher ZIndex paints LAST (on top) and receives clicks FIRST.
            Assert.Equal(2, scene.Ops.Count, "two colored boxes painted ");
            Assert.Equal(new Color(50, 50, 200, 255), scene.Ops[0].Color, "back painted first ");
            Assert.Equal(new Color(200, 50, 50, 255), scene.Ops[1].Color, "front painted second ");

            Click(tree, 40f, 40f);
            Assert.Equal("front", clicked, "higher ZIndex wins hit-test ");
        });

        Test.Run("ExitStyle keeps Views.Show ghost element alive until exit animation finishes", () =>
        {
            Signal<bool> shown = Reactive.Reactive.NewSignal(true);
            int clicks = 0;
            bool cleanedUp = false;

            using var tree = new UiTree(() =>
                Box(
                    Show(() => shown.Get(), () =>
                    {
                        Reactive.Reactive.OnCleanup(() => cleanedUp = true);
                        return Box()
                            .Size(100f, 40f)
                            .Background(new Color(40, 120, 220, 255))
                            .Exit(e => { e.Opacity = 0f; e.TranslateY = 16f; })
                            .Transition(AnimationSpec.Tween(0.2f, Easing.Linear))
                            .OnClick(() => clicks++)
                            .WithTag("ghost");
                    })
                ).Size(200f, 100f)
            );

            var scene = new Scene.Scene();
            tree.Paint(scene, 200f, 100f, 1f);
            Assert.True(tree.FindByTag("ghost") is not null, "initially mounted");

            // Hide triggers ExitStyle ghost retention: still painted, ignores clicks, not yet disposed.
            shown.Set(false);
            scene = new Scene.Scene();
            tree.Paint(scene, 200f, 100f, 1f); // starts exit transition
            tree.AdvanceTime(0.1);
            scene = new Scene.Scene();
            tree.Paint(scene, 200f, 100f, 1f);
            Assert.True(tree.FindByTag("ghost") is not null, "ghost retained mid-exit");
            Assert.True(!cleanedUp, "owner not disposed mid-exit");
            Assert.True(scene.Ops.Count == 1 && scene.Ops[0].Opacity > 0.25f && scene.Ops[0].Opacity < 0.75f, "ghost fading out");

            Click(tree, 50f, 20f);
            Assert.Equal(0, clicks, "exiting ghost ignores clicks ");

            // After full duration, exit finishes, ghost is removed and scope disposed.
            tree.AdvanceTime(0.15);
            scene = new Scene.Scene();
            tree.Paint(scene, 200f, 100f, 1f);
            Assert.True(tree.FindByTag("ghost") is null, "ghost removed after exit");
            Assert.True(cleanedUp, "owner cleaned up after exit");
        });

        Test.Run("Dialog mounts on OverlayRoot with BackdropBlur and closes on Escape", () =>
        {
            Signal<bool> open = Reactive.Reactive.NewSignal(false);
            using var tree = new UiTree(() =>
                Column(
                    Label("Main Content"),
                    Dialog(open, "确认操作", () => Label("确定要继续吗？"), backdropBlur: true)
                ).Size(500f, 400f)
            );

            var scene = new Scene.Scene();
            tree.Paint(scene, 500f, 400f, 1f);
            Assert.Equal(0, tree.OverlayRoot.Children.Count, "closed dialog has no overlay ");

            open.Set(true);
            scene = new Scene.Scene();
            tree.Paint(scene, 500f, 400f, 1f);
            tree.AdvanceTime(0.08); // fade-in above 0 opacity
            scene = new Scene.Scene();
            tree.Paint(scene, 500f, 400f, 1f);
            Assert.Equal(1, tree.OverlayRoot.Children.Count, "open dialog mounted on OverlayRoot ");
            bool hasBlur = false;
            foreach (Scene.Op op in scene.Ops)
            {
                if (op.Kind == Scene.OpKind.Effect && op.Start >= 0 && op.Start < scene.Effects.Count &&
                    scene.Effects[op.Start].Effect == Scene.Effect.BackdropBlur)
                    hasBlur = true;
            }
            Assert.True(hasBlur, "dialog emits BackdropBlur effect op");

            // Pressing Escape closes the dialog signal.
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Escape });
            Assert.True(!open.Get(), "Escape closed dialog");
            tree.Paint(scene, 500f, 400f, 1f); // start exit transition
            tree.AdvanceTime(0.35);
            tree.Paint(scene, 500f, 400f, 1f);
            Assert.Equal(0, tree.OverlayRoot.Children.Count, "overlay removed after exit ");
        });

        Test.Run("Select dropdown, ContextMenu, Tooltip, and Toast operate on OverlayRoot", () =>
        {
            Signal<int> selected = Reactive.Reactive.NewSignal(0);
            string menuPicked = "";
            using var tree = new UiTree(() =>
                Column(
                    Select(selected, ["默认蓝", "翡翠绿", "琥珀橙"]).Width(180f).WithTag("sel"),
                    Button("悬停提示", () => { }).WithTooltip("这是悬浮提示", delaySeconds: 0.2).WithTag("tipBtn")
                ).Padding(20f).Gap(12f)
            );
            tree.Layout(400f, 300f);

            // 1. Select dropdown
            Element sel = tree.FindByTag("sel")!;
            Click(tree, sel.LayoutRect.X + 40f, sel.LayoutRect.Y + 16f);
            tree.Layout(400f, 300f);
            Assert.True(tree.OverlayRoot.Children.Count >= 1, "select popup opened");
            // Click 2nd option inside dropdown menu (panel starts right below sel, padding 6, row ~32px -> 2nd row ~54px below)
            Click(tree, sel.LayoutRect.X + 40f, sel.LayoutRect.Y + sel.LayoutRect.H + 4f + 6f + 34f + 12f);
            Assert.Equal(1, selected.Get(), "select picked second option ");

            // 2. ContextMenu
            Overlays.ShowContextMenu(tree, 40f, 40f,
                new MenuItem("复制", () => menuPicked = "copy"),
                MenuItem.Separator,
                new MenuItem("删除", () => menuPicked = "delete"));
            tree.Layout(400f, 300f);
            Click(tree, 70f, 40f + 6f + 14f);
            Assert.Equal("copy", menuPicked, "context menu item invoked ");

            // 3. Tooltip on hover delay
            Element tipBtn = tree.FindByTag("tipBtn")!;
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = tipBtn.LayoutRect.X + 10f, Y = tipBtn.LayoutRect.Y + 10f });
            int beforeTip = tree.OverlayRoot.Children.Count;
            tree.AdvanceTime(0.25);
            Assert.Equal(beforeTip + 1, tree.OverlayRoot.Children.Count, "tooltip appeared after delay ");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = 390f, Y = 290f });
            Assert.Equal(beforeTip, tree.OverlayRoot.Children.Count, "tooltip hidden on pointer leave ");

            // 4. Toast auto-dismiss
            Overlays.ShowToast(tree, "已保存设置", ToastKind.Success, durationSeconds: 0.5);
            var scene = new Scene.Scene();
            tree.Paint(scene, 400f, 300f, 1f);
            Element toastStack = tree.OverlayRoot.Children[^1];
            Assert.Equal(1, toastStack.Children.Count, "toast mounted ");
            tree.AdvanceTime(0.55); // trigger exit
            tree.Paint(scene, 400f, 300f, 1f);
            tree.AdvanceTime(0.4); // finish exit animation
            tree.Paint(scene, 400f, 300f, 1f);
            Assert.Equal(0, toastStack.Children.Count, "toast auto-dismissed after exit ");
        });

        Test.Run("TextArea edits multiline text, handles Up/Down, IME, and clipboard", () =>
        {
            var clip = new MemoryClipboard();
            Signal<string> text = Reactive.Reactive.NewSignal("Alpha\nBeta");
            using var tree = new UiTree(() =>
                Column(
                    TextArea(text, "请输入多行文本...").Size(260f, 120f).WithTag("ta")
                ).Padding(10f),
                clipboard: clip
            );
            tree.Layout(320f, 180f);
            Element ta = tree.FindByTag("ta")!;
            Click(tree, ta.LayoutRect.X + 100f, ta.LayoutRect.Y + 40f);

            // Enter inserts newline, IME commits Chinese text
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Enter });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "中文第三行" });
            Assert.Equal("Alpha\nBeta\n中文第三行", text.Get(), "multiline Enter + CJK ");

            // Select all and copy the entire multiline text
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.A, Mods = shortcut });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.C, Mods = shortcut });
            Assert.Equal("Alpha\nBeta\n中文第三行", clip.ReadText(), "TextArea copy ");

            // Up arrow moves caret up a line without modifying text
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Right });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Up });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "!" });
            Assert.True(text.Get().Contains("Beta!"), $"Up arrow navigated to line 2: {text.Get()}");
        });

        Test.Run("SelectableText copies selected range and Image/Canvas emit custom ops", () =>
        {
            var clip = new MemoryClipboard();
            var bitmap = Scene.Scene.NewImageRGBA(4, 4, new byte[4 * 4 * 4]);
            bool canvasPainted = false;

            using var tree = new UiTree(() =>
                Column(
                    SelectableText("Selectable Luno Text").WithTag("st"),
                    Image(bitmap).Size(32f, 24f),
                    Canvas((scene, rect, scale) =>
                    {
                        canvasPainted = true;
                        scene.Ops.Add(new Scene.Op
                        {
                            Kind = Scene.OpKind.Fill,
                            Rect = new Rect(rect.X * scale, rect.Y * scale, rect.W * scale, rect.H * scale),
                            Color = new Color(10, 200, 120, 255),
                        });
                    }).Size(40f, 20f)
                ).Padding(10f).Gap(8f),
                clipboard: clip
            );

            var scene = new Scene.Scene();
            tree.Paint(scene, 300f, 200f, 1f);
            Assert.True(canvasPainted, "Canvas custom paint ran");
            bool hasImageOp = false;
            foreach (Scene.Op op in scene.Ops)
            {
                if (op.Kind == Scene.OpKind.Image && op.Image == bitmap)
                    hasImageOp = true;
            }
            Assert.True(hasImageOp, "Views.Image emitted OpKind.Image");

            Element st = tree.FindByTag("st")!;
            Click(tree, st.LayoutRect.X + 10f, st.LayoutRect.Y + 8f);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.A, Mods = shortcut });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.C, Mods = shortcut });
            Assert.Equal("Selectable Luno Text", clip.ReadText(), "SelectableText select all and copy ");
        });

        Test.Run("VirtualList mounts only visible rows out of 10,000 items and updates on scroll", () =>
        {
            var items = new int[10_000];
            for (int i = 0; i < items.Length; i++) items[i] = i;
            Signal<IReadOnlyList<int>> source = Reactive.Reactive.NewSignal<IReadOnlyList<int>>(items);

            int createdCount = 0;
            int disposedCount = 0;
            using var tree = new UiTree(() =>
                VirtualList(() => source.Get(), rowHeight: 32f, (item, idx) =>
                {
                    createdCount++;
                    Reactive.Reactive.OnCleanup(() => disposedCount++);
                    return Row(Label($"Row #{item}")).Height(32f).WithTag($"row-{idx}");
                }, overscan: 2).Size(300f, 160f).WithTag("vlist")
            );
            var scene = new Scene.Scene();
            tree.Paint(scene, 320f, 200f, 1f);
            tree.Paint(scene, 320f, 200f, 1f);

            // Viewport 160px / 32px = 5 visible rows + 2 overscan = ~7-12 rows mounted, NOT 10,000!
            Assert.True(createdCount >= 5 && createdCount <= 16, $"initial mounted rows expected 5..16, got {createdCount}");
            Assert.True(tree.FindByTag("row-0") is not null, "row 0 mounted");
            Assert.True(tree.FindByTag("row-500") is null, "row 500 not mounted");

            // Scroll down by 640px (20 rows)
            Element vlist = tree.FindByTag("vlist")!;
            tree.DispatchEvent(new SurfaceEvent
            {
                Kind = SurfaceEventKind.PointerMove,
                X = vlist.LayoutRect.X + 50f,
                Y = vlist.LayoutRect.Y + 50f,
            });
            tree.DispatchEvent(new SurfaceEvent
            {
                Kind = SurfaceEventKind.PointerScroll,
                X = vlist.LayoutRect.X + 50f,
                Y = vlist.LayoutRect.Y + 50f,
                DY = 640.0,
            });
            tree.Layout(320f, 200f);

            Assert.True(disposedCount > 0, "scrolled-out rows were disposed");
            Assert.True(tree.FindByTag("row-0") is null, "row 0 unmounted after scroll");
            Assert.True(tree.FindByTag("row-20") is not null, "row 20 mounted after scroll");
        });

        Test.Run("Scrollbar thumb drag and track click scroll both ScrollView and VirtualList", () =>
        {
            // 1. ScrollView scrollbar drag
            int itemClicked = -1;
            using (var tree = new UiTree(() =>
                ScrollView(
                    Enumerable.Range(0, 20)
                        .Select(i => Button($"Row {i}", () => itemClicked = i).Height(32f))
                        .ToArray()
                ).Size(240f, 160f).Gap(4f).WithTag("sv")))
            {
                tree.Layout(240f, 160f);
                Element sv = tree.FindByTag("sv")!;
                float sbX = sv.LayoutRect.X + sv.LayoutRect.W - 5f;
                // Press near top of scrollbar thumb and drag down to bottom
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = sbX, Y = sv.LayoutRect.Y + 12f, Button = 0 });
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = sbX, Y = sv.LayoutRect.Y + 145f });
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = sbX, Y = sv.LayoutRect.Y + 145f, Button = 0 });

                Assert.Greater(sv.ScrollY, 300f, "ScrollView scrolled via thumb drag ");
                Assert.Equal(-1, itemClicked, "dragging scrollbar must not click underlying button ");
            }

            // 2. VirtualList track click + drag (10,000 items!)
            var rows = Enumerable.Range(0, 10_000).ToArray();
            Signal<IReadOnlyList<int>> src = Reactive.Reactive.NewSignal<IReadOnlyList<int>>(rows);
            using (var tree = new UiTree(() =>
                VirtualList(() => src.Get(), rowHeight: 32f, (item, idx) =>
                    Row(Label($"Item {item}")).Height(32f).WithTag($"v-{idx}")
                ).Size(300f, 160f).WithTag("vl")))
            {
                tree.Paint(new Scene.Scene(), 300f, 160f, 1f);
                tree.Paint(new Scene.Scene(), 300f, 160f, 1f);
                Element vl = tree.FindByTag("vl")!;
                float sbX = vl.LayoutRect.X + vl.LayoutRect.W - 5f;
                // Click halfway down the scrollbar track -> jumps near item #5000!
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = sbX, Y = vl.LayoutRect.Y + 80f, Button = 0 });
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = sbX, Y = vl.LayoutRect.Y + 80f, Button = 0 });
                tree.Layout(300f, 160f);

                Assert.Greater(vl.ScrollY, 100_000f, "VirtualList jumped deep via track click ");
                Assert.True(tree.FindByTag("v-0") is null, "row 0 unmounted after scrollbar jump");
            }
        });

        Test.Run("UI intuition: modal Tab focus trap, zero Tab jitter, drag-off capture, Tooltip unmount cleanup, SelectableText auto-size", () =>
        {
            // 1. Modal Dialog traps Tab focus inside OverlayRoot (never escapes to background button)
            Signal<bool> open = Reactive.Reactive.NewSignal(true);
            using (var tree = new UiTree(() =>
                Column(
                    Button("Background", () => { }).WithTag("bg-btn"),
                    Dialog(open, "Modal", () => Button("Inside", () => { }).WithTag("in-btn"))
                ).Size(500f, 400f)))
            {
                tree.Layout(500f, 400f);
                Element bg = tree.FindByTag("bg-btn")!;
                for (int i = 0; i < 6; i++)
                {
                    tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Tab });
                    Assert.True(tree.Focused != bg, "Tab must stay trapped inside modal OverlayRoot");
                }
            }

            // 2. Tabs switching has zero horizontal layout jitter
            Signal<int> tab = Reactive.Reactive.NewSignal(0);
            using (var tree = new UiTree(() => Tabs(tab, "Alpha", "Beta", "Gamma").WithTag("tabs")))
            {
                tree.Layout(400f, 80f);
                Element tabs = tree.FindByTag("tabs")!;
                float betaX0 = tabs.Children[1].Children[1].LayoutRect.X;
                tab.Set(1);
                tree.Layout(400f, 80f);
                float betaX1 = tabs.Children[1].Children[1].LayoutRect.X;
                Assert.Near(betaX0, betaX1, 0.01f, "tab switch must not shift adjacent tabs ");
            }

            // 3. Dragging off a button never hovers sibling buttons or triggers click
            int b1Clicks = 0;
            using (var tree = new UiTree(() =>
                Row(
                    Button("One", () => b1Clicks++).WithTag("b1"),
                    Button("Two", () => { }).WithTag("b2")
                ).Gap(12f).Padding(10f)))
            {
                tree.Layout(300f, 80f);
                Element b1 = tree.FindByTag("b1")!;
                Element b2 = tree.FindByTag("b2")!;
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = b1.LayoutRect.X + 10f, Y = b1.LayoutRect.Y + 10f, Button = 0 });
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = b2.LayoutRect.X + 10f, Y = b2.LayoutRect.Y + 10f });
                Assert.True(!b2.IsHovered, "dragging b1 must not hover sibling b2");
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = b2.LayoutRect.X + 10f, Y = b2.LayoutRect.Y + 10f, Button = 0 });
                Assert.Equal(0, b1Clicks, "releasing off b1 must not fire click ");
            }

            // 4. Tooltip removes itself when host unmounts, and SelectableText auto-sizes
            Signal<bool> visible = Reactive.Reactive.NewSignal(true);
            using (var tree = new UiTree(() =>
                Column(
                    Show(() => visible.Get(), () => Button("HoverMe", () => { }).WithTooltip("Tip", delaySeconds: 0.1).WithTag("tip-host")),
                    SelectableText("Auto Sized Selectable").WithTag("auto-st")
                ).Padding(10f).Gap(8f)))
            {
                tree.Layout(300f, 120f);
                Element st = tree.FindByTag("auto-st")!;
                Assert.Greater(st.LayoutRect.W, 60f, "SelectableText auto-sized width ");

                Element host = tree.FindByTag("tip-host")!;
                tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = host.LayoutRect.X + 10f, Y = host.LayoutRect.Y + 10f });
                tree.AdvanceTime(0.15);
                Assert.Equal(1, tree.OverlayRoot.Children.Count, "tooltip mounted ");
                visible.Set(false);
                Assert.Equal(0, tree.OverlayRoot.Children.Count, "tooltip cleaned up when host unmounted ");
            }
        });

        Test.Run("Component base class, State/Computed shorthands, and semantic theme helpers react to theme switches", () =>
        {
            var view = new DemoCounterView();
            using var tree = new UiTree(() => view, initialTheme: Theme.Dark);
            tree.Layout(320f, 160f);

            Element muted = tree.FindByTag("demo-muted")!;
            Element accent = tree.FindByTag("demo-accent")!;
            Element surface = tree.FindByTag("demo-surface")!;
            Assert.Equal(Theme.Dark.TextMuted, muted.Style.TextColor, "initial dark muted color ");
            Assert.Equal(Theme.Dark.Accent, accent.Style.TextColor, "initial dark accent color ");
            Assert.Equal(Theme.Dark.Surface, surface.Style.Background, "initial dark surface bg ");
            Assert.Equal("Doubled: 4", accent.TextContent, "initial computed text ");

            view.Count.Set(5);
            Assert.Equal("Doubled: 10", accent.TextContent, "reactive computed update ");

            tree.Theme.Set(Theme.Light);
            Assert.Equal(Theme.Light.TextMuted, muted.Style.TextColor, "light muted color ");
            Assert.Equal(Theme.Light.Accent, accent.Style.TextColor, "light accent color ");
            Assert.Equal(Theme.Light.Surface, surface.Style.Background, "light surface bg ");
        });

        Test.Run("Vue-style Signal.Value, direct IReader bindings, and scoped Watch cleanup", () =>
        {
            var count = State(1);
            var greeting = Computed(() => $"Count={count.Value}");
            var showChild = State(true);
            var disabled = State(false);
            var watchLog = new List<(int Next, int Prev)>();
            var childWatchCalls = 0;

            using var tree = new UiTree(() =>
            {
                Watch(count, (next, prev) => watchLog.Add((next, prev)));
                return Column(
                    Label(greeting).WithTag("lbl-greeting"),
                    Label(count).WithTag("lbl-count"),
                    Badge(count, v => $"#{v}").WithTag("badge-count"),
                    Button("Act", () => { }).BindDisabled(disabled).WithTag("btn-act"),
                    Show(showChild, () =>
                    {
                        Watch(count, (_, _) => childWatchCalls++);
                        return Label("Child").WithTag("child-lbl");
                    })
                );
            });
            tree.Layout(320f, 160f);

            Assert.Equal("Count=1", tree.FindByTag("lbl-greeting")!.TextContent, "initial Memo direct Label ");
            Assert.Equal("1", tree.FindByTag("lbl-count")!.TextContent, "initial Signal<int> direct Label ");
            Assert.Equal(0, watchLog.Count, "non-immediate Watch skips initial ");
            Assert.True(tree.FindByTag("child-lbl") is not null, "Show(Signal<bool>) mounted ");

            count.Value++;
            Assert.Equal("Count=2", tree.FindByTag("lbl-greeting")!.TextContent, "updated Memo direct Label ");
            Assert.Equal("2", tree.FindByTag("lbl-count")!.TextContent, "updated Signal<int> direct Label ");
            Assert.Equal(1, watchLog.Count, "Watch fired once ");
            Assert.Equal((2, 1), watchLog[0], "Watch received (next, prev) ");
            Assert.Equal(1, childWatchCalls, "child Watch fired while mounted ");

            disabled.Value = true;
            Assert.True(tree.FindByTag("btn-act")!.IsDisabled, "BindDisabled(Signal<bool>) updated ");

            // Unmount child branch: child Watch must auto-dispose and stop firing.
            showChild.Value = false;
            Assert.True(tree.FindByTag("child-lbl") is null, "Show(Signal<bool>) unmounted ");
            count.Value = 10;
            Assert.Equal(2, watchLog.Count, "root Watch still active ");
            Assert.Equal((10, 2), watchLog[1], "root Watch received (10, 2) ");
            Assert.Equal(1, childWatchCalls, "unmounted child Watch was disposed cleanly ");
        });

        Test.Run("Color helpers, Match<T> switcher, nullable span children, and typography/layout shortcuts", () =>
        {
            Assert.Equal(new Color(0x40, 0x84, 0xFF, 255), Color.Hex(0x4084FF), "Color.Hex RGB ");
            Assert.Equal(new Color(0x40, 0x84, 0xFF, 0x80), Color.HexRgba(0x4084FF80), "Color.HexRgba ");
            Assert.Equal(new Color(0, 0, 0, 128), Color.Black.WithAlpha(0.5f), "Color.WithAlpha float ");

            var tab = State(0);
            var vol = State(50f);
            int disposedA = 0, disposedB = 0;

            using var tree = new UiTree(() => Column(
                Row(
                    Label("Title").Bold().WithTag("t-bold"),
                    null,
                    Label("Sub").SemiBold().NoShrink().WithTag("t-semi")
                ).WithTag("row-nulls"),
                ProgressBar(vol, max: 100, height: 8).WithTag("pb-max"),
                Match(tab, v => v switch
                {
                    0 => BuildTracked("page-a", () => disposedA++),
                    1 => BuildTracked("page-b", () => disposedB++),
                    _ => null,
                }).Grow().WithTag("matcher")
            ));
            tree.Layout(320f, 180f);

            Assert.Equal(2, tree.FindByTag("row-nulls")!.Children.Count, "null child safely skipped ");
            Assert.Equal(Luno.Text.FontWeight.Bold, tree.FindByTag("t-bold")!.Style.FontWeight, ".Bold() shortcut ");
            Assert.Equal(Luno.Text.FontWeight.SemiBold, tree.FindByTag("t-semi")!.Style.FontWeight, ".SemiBold() shortcut ");
            Assert.Equal(0f, tree.FindByTag("t-semi")!.Style.FlexShrink, ".NoShrink() shortcut ");
            Assert.Equal(1f, tree.FindByTag("matcher")!.Style.FlexGrow, ".Grow() shortcut ");
            Assert.True(tree.FindByTag("page-a") is not null, "Match initial branch 0 mounted ");

            tab.Value = 1;
            Assert.Equal(1, disposedA, "Match disposed branch 0 owner ");
            Assert.True(tree.FindByTag("page-a") is null, "branch 0 removed ");
            Assert.True(tree.FindByTag("page-b") is not null, "branch 1 mounted ");

            tab.Value = 99; // null branch
            Assert.Equal(1, disposedB, "Match disposed branch 1 owner ");
            Assert.True(tree.FindByTag("matcher")!.Style.Visible == false, "Match hides host when branch is null ");

            static Element BuildTracked(string tag, Action onDispose)
            {
                Reactive.Reactive.OnCleanup(onDispose);
                return Label(tag).WithTag(tag);
            }
        });

        Test.Run("ImageFit modes (Contain/Cover/Fill/None/ScaleDown), reactive Image, and placeholder swap", () =>
        {
            var box = new Rect(10, 20, 100, 100);
            // Wide 200x100 image inside 100x100 box
            (Rect dContain, Rect sContain) = ImageLoader.ComputeFitRects(box, 200, 100, ImageFit.Contain);
            Assert.Near(100f, dContain.W, 1e-2f, "Contain W ");
            Assert.Near(50f, dContain.H, 1e-2f, "Contain H ");
            Assert.Near(45f, dContain.Y, 1e-2f, "Contain centered Y ");
            Assert.Near(200f, sContain.W, 1e-2f, "Contain full src W ");

            (Rect dCover, Rect sCover) = ImageLoader.ComputeFitRects(box, 200, 100, ImageFit.Cover);
            Assert.Near(100f, dCover.W, 1e-2f, "Cover fills box W ");
            Assert.Near(100f, dCover.H, 1e-2f, "Cover fills box H ");
            Assert.Near(50f, sCover.X, 1e-2f, "Cover crops left 50px ");
            Assert.Near(100f, sCover.W, 1e-2f, "Cover src W=100 ");

            (Rect dScaleDown, _) = ImageLoader.ComputeFitRects(box, 40, 20, ImageFit.ScaleDown);
            Assert.Near(40f, dScaleDown.W, 1e-2f, "ScaleDown keeps small image natural W ");
            Assert.Near(20f, dScaleDown.H, 1e-2f, "ScaleDown keeps small image natural H ");

            // Reactive Image starts with placeholder, then swaps cleanly to rendered Image op with Cover crop.
            var imgSig = State<Scene.Image?>(null);
            using var tree = new UiTree(() =>
                Image(imgSig, ImageFit.Cover, placeholder: () => Label("Loading...").WithTag("img-ph"))
                    .Size(100, 100)
                    .Radius(12)
                    .WithTag("img-box"));
            var scene = new Scene.Scene();
            tree.Paint(scene, 120f, 120f, 1f);
            Assert.True(tree.FindByTag("img-ph") is not null, "placeholder mounted while image is null");
            Assert.True(!scene.Ops.Any(o => o.Kind == Scene.OpKind.Image), "no image op while null");

            imgSig.Value = ImageLoader.FromRgba(200, 100, new byte[200 * 100 * 4]);
            Assert.True(imgSig.Value.ID() != 0, "FromRgba assigns non-zero GPU texture ID");
            tree.Paint(scene, 120f, 120f, 1f);
            Assert.True(tree.FindByTag("img-ph") is null, "placeholder removed once image arrives");
            Scene.Op imgOp = scene.Ops.First(o => o.Kind == Scene.OpKind.Image);
            Assert.Near(50f, imgOp.Src.X, 1e-2f, "Cover Op.Src.X ");
            Assert.Near(100f, imgOp.Src.W, 1e-2f, "Cover Op.Src.W ");
        });

        Test.Run("LiveImage repaints in-place when version increments", () =>
        {
            Scene.Image live = ImageLoader.FromRgba(16, 16, new byte[16 * 16 * 4]);
            Signal<ulong> ver = State(live.Version());
            using var tree = new UiTree(() => LiveImage(live, ver).Size(64, 64));
            var scene = new Scene.Scene();
            tree.Paint(scene, 100f, 100f, 1f);
            Assert.True(!tree.NeedsFrame, "clean after initial paint");

            live.Changed();
            ver.Set(live.Version());
            Assert.True(tree.NeedsFrame, "in-place Changed() + version bump marks frame dirty");
        });

        Test.Run("NumberInput, Expander, MultiSelect, and DragDrop ghost preview", () =>
        {
            Signal<int> num = State(5);
            Signal<bool> expanded = State(false);
            Signal<System.Collections.Generic.IReadOnlyList<int>> multi = State<System.Collections.Generic.IReadOnlyList<int>>(new[] { 0 });
            bool dropped = false;
            bool dragOverSeen = false;

            using var tree = new UiTree(() =>
                Column(
                    NumberInput(num, min: 1, max: 10, step: 2).WithTag("num"),
                    Expander("Advanced", expanded, () => Label("Secret").WithTag("exp-body")).WithTag("exp"),
                    MultiSelect(multi, new[] { "A", "B", "C" }).WithTag("ms"),
                    Box().Size(80, 30)
                        .Draggable(() => new DragData(Value: "step1", Label: "Dragging Step 1"))
                        .WithTag("drag-src"),
                    Box().Size(80, 30)
                        .DropTarget(
                            _ => dropped = true,
                            accept: _ => DropOperation.Move,
                            dragOver: e => { if (e is not null) dragOverSeen = true; })
                        .WithTag("drag-dst")
                ).Padding(10f).Gap(8f));

            tree.Layout(400f, 400f);
            Assert.True(tree.FindByTag("exp-body") is null, "expander initially collapsed");
            expanded.Set(true);
            tree.Layout(400f, 400f);
            Assert.True(tree.FindByTag("exp-body") is not null, "expander mounts content when expanded");

            // Drag source to drop target: ghost mounts in OverlayRoot and doesn't block DropHit!
            Rect src = tree.FindByTag("drag-src")!.LayoutRect;
            Rect dst = tree.FindByTag("drag-dst")!.LayoutRect;
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = src.X + 10, Y = src.Y + 10, Button = 0 });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = dst.X + 10, Y = dst.Y + 10 });
            Assert.True(tree.DragDrop.Active, "drag active after move past threshold");
            Assert.Greater(tree.OverlayRoot.Children.Count, 0, "drag ghost mounted in OverlayRoot");
            Assert.True(dragOverSeen, "dragOver fired through PassThroughPointer ghost");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = dst.X + 10, Y = dst.Y + 10, Button = 0 });
            Assert.True(dropped, "drop delivered to target");
            Assert.Equal(0, tree.OverlayRoot.Children.Count, "drag ghost cleaned up on drop");
        });

        Test.Run("CurrentTheme inside BindStyle reacts to Light/Dark theme switch", () =>
        {
            using var tree = new UiTree(() =>
                Box()
                    .Size(100, 40)
                    .BindStyle(el => el.Background(CurrentTheme.CardBackground).Border(1f, CurrentTheme.Border))
                    .WithTag("themed-card"),
                initialTheme: Theme.Dark);

            Element card = tree.FindByTag("themed-card")!;
            Assert.Equal(Theme.Dark.CardBackground, card.Style.Background!.Value, "initially Dark CardBackground");

            tree.Theme.Set(Theme.Light);
            Assert.Equal(Theme.Light.CardBackground, card.Style.Background!.Value, "switches to Light CardBackground");
            Assert.Equal(Theme.Light.Border, card.Style.BorderColor!.Value, "switches to Light Border");
        });

        Test.Run("Auto-wrap is enabled by default in FlexGrow Row children and optional WordWrap(false) disables it", () =>
        {
            string longText = "这是一段很长的测试文字用于验证在有限宽度容器内部默认会自动换行而不会溢出覆盖右侧按钮区域";
            using var tree = new UiTree(() =>
                Column(
                    Row(
                        Column(Label(longText).WithTag("wrap-lbl")).FlexGrow(1f).WithTag("wrap-col"),
                        Box().Size(120, 28).FlexShrink(0f).WithTag("fixed-btn")
                    ).Gap(8f).WithTag("wrap-row"),
                    Label(longText).WordWrap(false).WithTag("nowrap-lbl")
                ).Width(300f));

            tree.Layout(300f, 300f);
            Element wrapLbl = tree.FindByTag("wrap-lbl")!;
            Element wrapRow = tree.FindByTag("wrap-row")!;
            Element noWrapLbl = tree.FindByTag("nowrap-lbl")!;

            Assert.True(wrapLbl.CachedTextLayout is not null && wrapLbl.CachedTextLayout.Lines.Length > 1,
                $"expected wrapped label to have >1 lines, got {wrapLbl.CachedTextLayout?.Lines.Length}");
            Assert.True(wrapLbl.LayoutRect.W <= 175f, $"wrapped label width fits remaining row width ({wrapLbl.LayoutRect.W})");
            Assert.True(wrapRow.LayoutRect.H >= wrapLbl.LayoutRect.H - 1f, "row height expands to accommodate wrapped lines");
            Assert.True(noWrapLbl.CachedTextLayout is not null && noWrapLbl.CachedTextLayout.Lines.Length == 1,
                "WordWrap(false) keeps single line");
        });

        Test.Run("Select truncates overflowing text with ellipsis and shows full text tooltip on hover", () =>
        {
            string fullOption = "[SilverPalaceClient-Win64-Shipping.exe] 白银之城咖啡工坊超长窗口标题 (2560x1440)";
            Signal<int> sel = State(0);
            using var tree = new UiTree(() =>
                Box(Select(sel, [fullOption, "短选项"]).Width(160f).WithTag("sel-ctrl")).Padding(10f));

            tree.Layout(400f, 200f);
            Element selectEl = tree.FindByTag("sel-ctrl")!;
            Element valueLabel = selectEl.Children[0];
            Assert.True(valueLabel.CachedTextLayout is { IsTruncated: true }, "long select text must be truncated with ellipsis");
            Assert.True(valueLabel.CachedTextLayout!.Lines.Length == 1, "truncated select text stays single line");

            // Hover over Select and advance clock past tooltip delay -> full text appears in OverlayRoot!
            Rect r = selectEl.LayoutRect;
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = r.X + 20f, Y = r.Y + 12f });
            tree.Clock.Advance(0.5);
            Assert.Greater(tree.OverlayRoot.Children.Count, 0, "hover tooltip mounted when text is truncated");
            Element tipLabel = tree.OverlayRoot.Children[0].Children[0];
            Assert.Equal(fullOption, tipLabel.TextContent, "tooltip displays full untruncated text ");

            // Switch to short option -> not truncated, no tooltip on re-hover
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = 1f, Y = 1f });
            sel.Set(1);
            tree.Layout(400f, 200f);
            Assert.True(valueLabel.CachedTextLayout is { IsTruncated: false }, "short option is not truncated");
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = r.X + 20f, Y = r.Y + 12f });
            tree.Clock.Advance(0.5);
            Assert.Equal(0, tree.OverlayRoot.Children.Count, "no tooltip shown when text fits without truncation");
        });

        Test.Run("ScrollView inside Match tab clamps viewport height, preserves header, and scrolls cleanly", () =>
        {
            Signal<int> tab = Reactive.Reactive.NewSignal(0);
            Signal<string> logs = Reactive.Reactive.NewSignal("line 1\nline 2");
            using var tree = new UiTree(() =>
                Column(
                    Box().Height(90f).FlexShrink(0f).WithTag("topbar"),
                    Match(tab, t => t == 0
                        ? Row(
                            Column(
                                Label("Inspector").FlexShrink(0f).WithTag("hdr"),
                                ScrollView(
                                    Column(Enumerable.Range(0, 30).Select(i => Box().Height(48f)).ToArray()).Gap(6f)
                                ).FlexGrow(1f).MinHeight(0f).WithTag("sv")
                            ).Width(320f).MinHeight(0f)
                        ).FlexGrow(1f).MinHeight(0f)
                        : Column(
                            TextArea(logs, readOnly: true).FlexGrow(1f).MinHeight(0f).WithTag("log-ta")
                        ).FlexGrow(1f).MinHeight(0f)
                    ).FlexGrow(1f).MinHeight(0f).Overflow(Overflow.Hidden)
                ).FlexGrow(1f).MinHeight(0f)
            );

            tree.Layout(1000f, 600f);
            Element topbar = tree.FindByTag("topbar")!;
            Element sv = tree.FindByTag("sv")!;
            Assert.Near(90f, topbar.LayoutRect.H, 0.5f, "topbar must keep full 90px height");
            Assert.True(sv.LayoutRect.Y + sv.LayoutRect.H <= 601f, $"ScrollView bottom ({sv.LayoutRect.Y + sv.LayoutRect.H}) fits in 600px viewport");
            Assert.Greater(sv.ScrollContentHeight, sv.LayoutRect.H + 500f, "ScrollView tracks full overflow content height");

            bool scrolled = tree.DispatchEvent(new SurfaceEvent
            {
                Kind = SurfaceEventKind.PointerScroll,
                X = sv.LayoutRect.X + 40f,
                Y = sv.LayoutRect.Y + 40f,
                DY = 120f,
            });
            Assert.True(scrolled && sv.ScrollY > 0f, $"ScrollView scrolls on wheel (ScrollY={sv.ScrollY})");

            // Switch to read-only log TextArea tab -> fills entire viewport and ignores typing
            tab.Set(1);
            tree.Layout(1000f, 600f);
            Element ta = tree.FindByTag("log-ta")!;
            Assert.Greater(ta.LayoutRect.H, 480f, $"read-only log TextArea auto-expands (H={ta.LayoutRect.H})");
            Click(tree, ta.LayoutRect.X + 20f, ta.LayoutRect.Y + 20f);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "SHOULD_NOT_INSERT" });
            Assert.Equal("line 1\nline 2", logs.Peek(), "read-only TextArea blocks text edits ");
        });

        Test.Run("Compact TextInput preserves full vertical text clip and ScrollView reserves scrollbar gutter", () =>
        {
            Signal<string> val = Reactive.Reactive.NewSignal("");
            using var tree = new UiTree(() =>
                Column(
                    ScrollView(
                        Column(
                            TextInput(val, placeholder: "音频自动格挡/闪避 (Shift / 右键)").Height(34f).WithTag("compact-input"),
                            Column(Enumerable.Range(0, 15).Select(_ => Box().Height(40f)).ToArray()).Gap(6f)
                        ).Gap(6f).WithTag("scroll-child")
                    ).Width(320f).Height(260f).WithTag("overflow-sv"),
                    ScrollView(
                        Box().Height(40f).WithTag("fit-child")
                    ).Width(320f).Height(120f).WithTag("fit-sv")
                ).Gap(10f)
            );

            tree.Layout(400f, 500f);
            Element overflowSv = tree.FindByTag("overflow-sv")!;
            Element scrollChild = tree.FindByTag("scroll-child")!;
            Element fitSv = tree.FindByTag("fit-sv")!;
            Element fitChild = tree.FindByTag("fit-child")!;
            Element input = tree.FindByTag("compact-input")!;

            Assert.True(overflowSv.TryGetVerticalScrollbar(out _, out Rect thumb, out _, out _, out _, out _), "overflowing ScrollView has scrollbar");
            Assert.True(scrollChild.LayoutRect.X + scrollChild.LayoutRect.W <= thumb.X,
                $"ScrollView content right ({scrollChild.LayoutRect.X + scrollChild.LayoutRect.W}) must clear scrollbar thumb ({thumb.X})");
            Assert.True(input.LayoutRect.X + input.LayoutRect.W <= thumb.X,
                $"TextInput right ({input.LayoutRect.X + input.LayoutRect.W}) must clear scrollbar thumb ({thumb.X})");
            Assert.Near(fitSv.LayoutRect.W, fitChild.LayoutRect.W, 0.5f, "non-overflowing ScrollView gives children full width");

            // Focus compact TextInput (border becomes 2f) and paint -> verify clip height >= 28f (not 14f)
            tree.Focus(input);
            var scene = new Luno.Scene.Scene();
            tree.Paint(scene, 400f, 500f, 1f);
            bool foundInputClip = false;
            foreach (Luno.Scene.Op op in scene.Ops)
            {
                if (op.Kind == Luno.Scene.OpKind.PushClip && MathF.Abs(op.Rect.Y - (input.LayoutRect.Y + 2f)) < 1.5f)
                {
                    Assert.Greater(op.Rect.H, 28f, $"compact focused TextInput vertical clip must not chop text (H={op.Rect.H})");
                    foundInputClip = true;
                }
            }
            Assert.True(foundInputClip, "TextInput PushClip op emitted");
        });

        Test.Run("UiPainter reuses clean subtrees via Scene.Kept + Differ.KeptMode and invalidates cleanly", () =>
        {
            Signal<int> counter = Reactive.Reactive.NewSignal(0);
            int canvasValue = 1;
            int canvasPaints = 0;

            Func<Element> buildTree = () => Column(
                Card(
                    Label("Static Panel A"),
                    Label("Static Sub-item 1"),
                    Label("Static Sub-item 2")
                ).Padding(10f).Gap(4f).WithTag("static-a"),
                Card(
                    Label(() => $"Count: {counter.Get()}").WithTag("dyn-label")
                ).Padding(10f).WithTag("dyn-card"),
                Card(
                    Label("Static Panel B"),
                    Button("Static Btn", () => { })
                ).Padding(10f).Gap(4f).WithTag("static-b"),
                Canvas((sc, rect, scale) =>
                {
                    canvasPaints++;
                    byte r = (byte)Math.Clamp(40 + canvasValue * 40, 0, 255);
                    sc.Ops.Add(new Luno.Scene.Op
                    {
                        Kind = Luno.Scene.OpKind.Fill,
                        Rect = new Rect(rect.X * scale, rect.Y * scale, rect.W * scale, rect.H * scale),
                        Color = new Color(r, 120, 200, 255),
                    });
                }).Height(24f).WithTag("volatile-canvas")
            ).Padding(12f).Gap(8f);

            using var tree = new UiTree(buildTree);
            var differ = new Luno.Scene.Differ();
            var sceneA = new Luno.Scene.Scene();
            var sceneB = new Luno.Scene.Scene();
            var raster = new RasterRenderer();
            var imgInc = new RasterImage(360, 320);

            // Frame 1: initial full paint
            tree.Paint(sceneA, 360f, 320f, 1f);
            Assert.True(sceneA.Frame != 0, "frame 1 assigns Scene.Frame");
            Assert.Equal(0UL, sceneA.KeptFrom, "frame 1 has no KeptFrom");
            int fullPainted = tree.Painter.PaintedElements;
            _ = differ.Diff(sceneA);
            differ.Remember(sceneA);
            raster.Render(imgInc, sceneA);

            // Frame 2: only counter changes -> static sibling cards must be reused via Scene.Kept & Differ.KeptMode!
            counter.Set(1);
            tree.Paint(sceneB, 360f, 320f, 1f);
            Assert.Equal(sceneA.Frame, sceneB.KeptFrom, "frame 2 references frame 1 via KeptFrom");
            Assert.Greater(tree.Painter.KeptSubtrees, 0, "static sibling subtrees must be kept");
            Assert.Greater(tree.Painter.KeptOps, 0, "static sibling ops must be copied");
            Assert.True(tree.Painter.PaintedElements < fullPainted, $"expected fewer painted elements ({tree.Painter.PaintedElements} < {fullPainted})");
            (var dmg2, bool ok2) = differ.Diff(sceneB);
            Assert.True(ok2, "Differ.Diff succeeds on Kept scene");
            Assert.True(differ.ByKept(), "Differ must run in KeptMode");
            Assert.Greater(dmg2.Count, 0, "changed counter label produces damage");
            differ.Remember(sceneB);
            raster.Render(imgInc, sceneB, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(dmg2));

            // Verify incremental Kept paint + partial raster matches a brand-new fresh UiTree byte-for-byte!
            using var freshTree = new UiTree(buildTree);
            var freshScene = new Luno.Scene.Scene();
            freshTree.Paint(freshScene, 360f, 320f, 1f);
            var imgFresh = new RasterImage(360, 320);
            raster.Render(imgFresh, freshScene);
            Assert.True(imgInc.Pixels.AsSpan().SequenceEqual(imgFresh.Pixels), "Kept incremental render matches fresh full render byte-for-byte");

            // Frame 3..5: multi-frame ping-pong (exercises KeepSame keptSpare reuse + volatile Canvas)
            int paintsBefore = canvasPaints;
            canvasValue = 3;
            tree.Paint(sceneA, 360f, 320f, 1f);
            Assert.Greater(canvasPaints, paintsBefore, "volatile Views.Canvas must still repaint even when not marked dirty");
            (var dmg3, bool ok3) = differ.Diff(sceneA);
            Assert.True(ok3 && differ.ByKept() && dmg3.Count > 0, "volatile Canvas change detected via KeptMode");
            differ.Remember(sceneA);

            // Frame 4: zero changes -> 0 damage rects in KeptMode!
            tree.Paint(sceneB, 360f, 320f, 1f);
            (var dmg4, bool ok4) = differ.Diff(sceneB);
            Assert.True(ok4 && differ.ByKept(), "idle frame runs in KeptMode");
            Assert.Equal(0, dmg4.Count, "idle frame has 0 damage rects");

            // Frame 5: theme switch invalidates Kept cache cleanly
            tree.Theme.Set(Theme.Light);
            tree.Paint(sceneA, 360f, 320f, 1f);
            Assert.Equal(0UL, sceneA.KeptFrom, "theme switch forces clean full paint without stale Kept");
            Assert.Equal(0, tree.Painter.KeptSubtrees, "no subtrees reused across theme switch");
        });

        Test.Run("Tabs switches to ellipsis left/right scroll on narrow width without overlapping siblings", () =>
        {
            Signal<int> active = Reactive.Reactive.NewSignal(0);
            using var tree = new UiTree(() =>
                Row(
                    Tabs(active, "任务清单 (IME)", "控件与桌面集成", "多行编辑与万行列表", "图形与弹簧动画", "桌面控件").WithTag("nav-tabs"),
                    Spacer(),
                    Label("右键弹出菜单").NoWrap().NoShrink().WithTag("nav-hint")
                ).Padding(12f).Gap(12f));

            Element tabs = tree.FindByTag("nav-tabs")!;
            Element hint = tree.FindByTag("nav-hint")!;
            Element leftCtrl = tabs.Children[0];
            Element viewport = tabs.Children[1];
            Element rightCtrl = tabs.Children[2];

            // Wide layout: all tabs fit -> overflow controls stay hidden
            tree.Layout(920f, 80f);
            Assert.False(leftCtrl.IsVisible, "wide tabs hides left scroll control");
            Assert.False(rightCtrl.IsVisible, "wide tabs hides right scroll control");
            Assert.True(tabs.LayoutRect.X + tabs.LayoutRect.W <= hint.LayoutRect.X + 0.5f, "wide tabs does not overlap sibling");

            // Narrow layout: Tabs shrinks cleanly without colliding with right sibling and activates ‹ … › controls immediately
            tree.Layout(420f, 80f);
            Assert.True(tabs.LayoutRect.X + tabs.LayoutRect.W <= hint.LayoutRect.X + 0.5f,
                $"narrow tabs right ({tabs.LayoutRect.X + tabs.LayoutRect.W}) must not overlap hint ({hint.LayoutRect.X})");
            Assert.True(leftCtrl.IsVisible && rightCtrl.IsVisible, "narrow tabs shows left/right scroll controls");
            Assert.Near(0f, viewport.ScrollX, 0.5f, "initial scrollX is 0");

            // Click right arrow button -> scrolls right
            Element rightArrow = rightCtrl.Children[1];
            Click(tree, rightArrow.LayoutRect.X + rightArrow.LayoutRect.W * 0.5f, rightArrow.LayoutRect.Y + rightArrow.LayoutRect.H * 0.5f);
            tree.Layout(420f, 80f);
            Assert.Greater(viewport.ScrollX, 20f, "clicking › scrolls tabs right");

            // Click left arrow button -> scrolls back to 0
            Element leftArrow = leftCtrl.Children[0];
            Click(tree, leftArrow.LayoutRect.X + leftArrow.LayoutRect.W * 0.5f, leftArrow.LayoutRect.Y + leftArrow.LayoutRect.H * 0.5f);
            tree.Layout(420f, 80f);
            Assert.Near(0f, viewport.ScrollX, 0.5f, "clicking ‹ scrolls tabs back to left edge");

            // Selecting last tab programmatically auto-scrolls it into view
            active.Set(4);
            tree.Layout(420f, 80f);
            Assert.Greater(viewport.ScrollX, 20f, "selecting offscreen last tab auto-scrolls it into view");
        });

        Test.Run("NoEllipsis forbids button/tab truncation and enforces window minimum size automatically", () =>
        {
            Signal<int> active = Reactive.Reactive.NewSignal(0);
            using var tree = new UiTree(() =>
                Column(
                    Row(
                        Label("Long Subtitle That Can Truncate").MaxLines(1).FlexShrink(1f).MinWidth(80f),
                        Spacer(),
                        Button("毛玻璃弹窗", () => { }).NoEllipsis().WithTag("btn-glass"),
                        Button("☀ 浅色", () => { }).NoEllipsis().WithTag("btn-theme")
                    ).Gap(10f),
                    Tabs(active, "Tab One", "Tab Two", "Tab Three", "Tab Four").NoEllipsis().WithTag("locked-tabs")
                ).Padding(20f).Gap(12f));

            // Even at a tight width, NoEllipsis buttons never get truncated to "毛..."
            tree.Layout(320f, 200f);
            Element btnGlass = tree.FindByTag("btn-glass")!;
            Element lockedTabs = tree.FindByTag("locked-tabs")!;
            Assert.Greater(btnGlass.LayoutRect.W, 60f, "NoEllipsis button keeps full intrinsic width");
            Assert.False(lockedTabs.Children[^1].IsVisible, "NoEllipsis Tabs does not enter overflow scroll mode");

            (float minW, float minH) = tree.ComputeMinContentSize(out bool hasNoEllipsis);
            Assert.True(hasNoEllipsis, "hasNoEllipsis detected");
            Assert.Greater(minW, lockedTabs.LayoutRect.W + 30f, $"ComputeMinContentSize ({minW}) covers locked Tabs + root padding");
            Assert.Greater(minH, 40f, "ComputeMinContentSize computes positive min height");

            // Verify UiWindowHost automatically pushes computed MinSize to IWindow
            var fakeWin = new MinSizeProbeWindow { MinSize = new DipSize(200, 150) };
            var host = new UiWindowHost(
                () => Column(
                    Row(
                        Button("毛玻璃弹窗", () => { }).NoEllipsis(),
                        Button("完整操作按钮不允许省略", () => { }).NoEllipsis()
                    ).Gap(10f)
                ).Padding(20f),
                _ => new RasterSurfaceRenderer(fakeWin.Surface!));
            host.Attach(fakeWin);
            Assert.Greater(fakeWin.MinSize.Width, 240.0, $"UiWindowHost enforced window MinSize.Width={fakeWin.MinSize.Width}");

            // Explicit AutoMinSize = false keeps user's base MinSize untouched
            var fakeWin2 = new MinSizeProbeWindow { MinSize = new DipSize(200, 150) };
            var host2 = new UiWindowHost(
                () => Column(Button("完整操作按钮不允许省略", () => { }).NoEllipsis()).Padding(20f),
                _ => new RasterSurfaceRenderer(fakeWin2.Surface!))
            { AutoMinSize = false };
            host2.Attach(fakeWin2);
            Assert.Near(200f, (float)fakeWin2.MinSize.Width, 0.5f, "AutoMinSize=false preserves explicit MinSize");
        });

        Test.Run("SplitView does not ratchet MinSize on widen and NoEllipsis unmount resets window MinSize", () =>
        {
            using var splitTree = new UiTree(() =>
                SplitView(
                    Box(Label("Left Pane").NoEllipsis()).Padding(8f),
                    Box(Label("Right Pane")).Padding(8f),
                    Direction.Row,
                    initialRatio: 0.5f,
                    minFirst: 100f,
                    minSecond: 100f).Grow());

            splitTree.Layout(400f, 300f);
            (float minW400, _) = splitTree.ComputeMinContentSize(out bool hasNoEllipsis1);
            Assert.True(hasNoEllipsis1, "SplitView child NoEllipsis detected");

            // Widen to 1400 DIPs (triggers SplitView Arranging -> paneA.Width(~700)):
            // ComputeMinContentSize must NOT ratchet up to ~700!
            splitTree.Layout(1400f, 700f);
            splitTree.Layout(1400f, 700f);
            (float minW1400, _) = splitTree.ComputeMinContentSize(out _);
            Assert.True(minW1400 < 300f, $"SplitView widened minW ({minW1400}) must not ratchet to dynamic pane width");
            Assert.Near(minW400, minW1400, 1f, "SplitView minW stays invariant across window widen");

            // Switching away from a NoEllipsis branch resets window MinSize back to base MinSize
            Signal<bool> showLocked = Reactive.Reactive.NewSignal(true);
            var fakeWin = new MinSizeProbeWindow { MinSize = new DipSize(200, 150) };
            var host = new UiWindowHost(
                () => Column(
                    Show(() => showLocked.Get(),
                        () => Button("非常长的禁止省略操作按钮标题测试", () => { }).NoEllipsis(),
                        () => Label("Normal"))
                ).Padding(20f),
                _ => new RasterSurfaceRenderer(fakeWin.Surface!));
            host.Attach(fakeWin);
            Assert.Greater(fakeWin.MinSize.Width, 240.0, $"locked branch expands MinSize ({fakeWin.MinSize.Width})");

            showLocked.Set(false);
            host.SurfaceEvent(new SurfaceEvent { Kind = SurfaceEventKind.Frame });
            Assert.Near(200f, (float)fakeWin.MinSize.Width, 0.5f, "unmounting NoEllipsis branch resets MinSize to base");
        });

        Test.Run("Iterative flex-shrink/grow redistribution and zero-width text clamp", () =>
        {
            using var tree = new UiTree(() =>
                Column(
                    Row(
                        Box().Width(200f).MinWidth(180f).FlexShrink(1f).Height(20f).WithTag("shrink-a"),
                        Box().Width(200f).MinWidth(0f).FlexShrink(1f).Height(20f).WithTag("shrink-b")
                    ).Width(300f),
                    Row(
                        Box().Width(50f).MaxWidth(100f).FlexGrow(1f).Height(20f).WithTag("grow-a"),
                        Box().Width(50f).FlexGrow(1f).Height(20f).WithTag("grow-b")
                    ).Width(300f),
                    Row(
                        Box().Width(200f).NoShrink().Height(20f),
                        Label("Should not explode to unbounded width").MaxLines(1).FlexShrink(1f).MinWidth(0f).WithTag("squeezed-text")
                    ).Width(200f)
                ));

            tree.Layout(400f, 200f);
            Element shrinkA = tree.FindByTag("shrink-a")!;
            Element shrinkB = tree.FindByTag("shrink-b")!;
            Assert.Near(180f, shrinkA.LayoutRect.W, 0.5f, "shrink-a clamped at MinWidth=180");
            Assert.Near(120f, shrinkB.LayoutRect.W, 0.5f, "shrink-b absorbs remaining deficit down to 120");

            Element growA = tree.FindByTag("grow-a")!;
            Element growB = tree.FindByTag("grow-b")!;
            Assert.Near(100f, growA.LayoutRect.W, 0.5f, "grow-a clamped at MaxWidth=100");
            Assert.Near(200f, growB.LayoutRect.W, 0.5f, "grow-b absorbs remaining free space up to 200");

            Element squeezed = tree.FindByTag("squeezed-text")!;
            Assert.Near(0f, squeezed.LayoutRect.W, 0.5f, "squeezed text allocated 0 width");
            Assert.True(squeezed.CachedMaxWidth >= 1f, $"squeezed text must stay bounded (CachedMaxWidth={squeezed.CachedMaxWidth}), not 0 (unbounded)");

            // NoEllipsis(false) cleanly restores previous shrink & ellipsis settings
            squeezed.NoEllipsis(true);
            Assert.True(squeezed.Style.NoEllipsis == true, "NoEllipsis(true) sets flag");
            squeezed.NoEllipsis(false);
            Assert.True(squeezed.Style.Ellipsis == true, "NoEllipsis(false) preserves prior Ellipsis style");
            Assert.True(squeezed.Style.FlexShrink == 1f, "NoEllipsis(false) preserves prior FlexShrink style");
        });

        Test.Run("NumberInput preserves TextInput editing and ShowToast does not block global Commands", () =>
        {
            Signal<int> num = Reactive.Reactive.NewSignal(42);
            int cmdRuns = 0;
            using var tree = new UiTree(() =>
                Column(
                    NumberInput(num, min: 0, max: 100).WithTag("num-box")
                ).Padding(12f));

            tree.Commands.Bind(new Shortcut(Key.S, Modifiers.Ctrl), new Command("save", () => cmdRuns++));
            tree.Layout(360f, 160f);

            // Find inner TextInput inside NumberInput
            Element numBox = tree.FindByTag("num-box")!;
            Element input = numBox.Children[1];
            tree.Focus(input);

            // Up arrow still steps value
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Up });
            Assert.Equal(43, num.Peek(), "NumberInput Up arrow increments value");

            // Backspace must still reach TextInputController (previously overwritten by NumberInput.OnKeyDown!)
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.End });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Backspace });
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Enter });
            Assert.Equal(4, num.Peek(), "NumberInput Backspace + Enter edits underlying TextInput");

            // Showing a Toast must NOT disable global Commands shortcuts, and must remove empty stack after exit
            Overlays.ShowToast(tree, "Saved!", ToastKind.Success, durationSeconds: 0.2);
            tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.S, Mods = Modifiers.Ctrl });
            Assert.Equal(1, cmdRuns, "global Command still executes while Toast is visible");

            var sc = new Luno.Scene.Scene();
            tree.AdvanceTime(0.3);
            tree.Paint(sc, 360f, 160f, 1f);
            tree.AdvanceTime(1.0);
            tree.Paint(sc, 360f, 160f, 1f);
            Assert.Equal(0, tree.OverlayRoot.Children.Count, "empty Toast stack removed from OverlayRoot after exit");
        });

        Test.Run("NoWrap single-line ellipsis truncates mid-word, SelectableText shrinks, and Pass 1 shares space fairly", () =>
        {
            using var tree = new UiTree(() =>
                Column(
                    Row(
                        Label("Save Changes").NoWrap().MaxLines(1).Width(75f).WithTag("nowrap-ell")
                    ),
                    Row(
                        Label("Alpha Long Label That Shrinks").WithTag("sib-a"),
                        Label("Bravo Long Label That Shrinks").WithTag("sib-b")
                    ).Width(200f),
                    Row(
                        SelectableText("Very long selectable paragraph that should not blow up AutoMinSize").WithTag("sel-long"),
                        Button("OK", () => { }).NoEllipsis()
                    ).Gap(8f)
                ).Padding(8f));

            tree.Layout(240f, 200f);

            // NoWrap + MaxLines(1) keeps characters from second word ("Save Cha…") instead of breaking at space ("Save …")
            Element nowrapEll = tree.FindByTag("nowrap-ell")!;
            Assert.True(nowrapEll.CachedTextLayout is { IsTruncated: true }, "NoWrap MaxLines(1) truncates");
            Assert.Greater(nowrapEll.CachedTextLayout!.Lines[0].End, 5, $"NoWrap ellipsis keeps chars past space (End={nowrapEll.CachedTextLayout.Lines[0].End})");

            // Pass 1 must not starve sib-b: both equal-length labels share 200px fairly (~100px each)
            Element sibA = tree.FindByTag("sib-a")!;
            Element sibB = tree.FindByTag("sib-b")!;
            Assert.Near(sibA.LayoutRect.W, sibB.LayoutRect.W, 2f, $"equal shrinkable siblings share space fairly ({sibA.LayoutRect.W} vs {sibB.LayoutRect.W})");

            // SelectableText (~550px unwrapped) must not inflate ComputeMinContentSize past the fixed 200px row + 16px padding
            (float minW, _) = tree.ComputeMinContentSize(out bool hasNoEllipsis);
            Assert.True(hasNoEllipsis, "sibling button NoEllipsis detected");
            Assert.True(minW < 250f, $"SelectableText must not blow up ComputeMinContentSize ({minW})");
        });

        Test.Run("UiPainter offsets CustomPaintHandler, flushes exiting ghosts on hidden parent, and ScrollView reserves wrapped gutter", () =>
        {
            Rect observedRect = default;
            int externalCounter = 0;
            int customPaints = 0;
            Signal<bool> parentVis = Reactive.Reactive.NewSignal(true);
            Element ghost = Label("Ghost").Exit(e => e.Opacity = 0f).Transition(AnimationSpec.Fast);
            Element hostBox = Box(ghost).BindStyle(el => el.Visible(parentVis.Get()));

            using var tree = new UiTree(() =>
                Column(
                    Box().Size(40f, 20f).Translate(15f, 25f).OnCustomPaint((sc, el, scale, op) =>
                    {
                        observedRect = el.LayoutRect;
                        customPaints++;
                        sc.Ops.Add(new Luno.Scene.Op
                        {
                            Kind = Luno.Scene.OpKind.Fill,
                            Rect = new Rect(el.LayoutRect.X * scale, el.LayoutRect.Y * scale, el.LayoutRect.W * scale, el.LayoutRect.H * scale),
                            Color = new Color((byte)(externalCounter * 40), 100, 200, 255),
                        });
                    }).WithTag("custom-shifted"),
                    hostBox,
                    ScrollView(
                        Label("Word1 Word2 Word3 Word4 Word5 Word6 Word7 Word8 Word9 Word10 Word11 Word12 Word13 Word14 Word15 Word16").WithTag("wrapped-in-scroll")
                    ).Width(140f).Height(60f).WithTag("wrap-scroll")
                ).Padding(0f));

            var s1 = new Luno.Scene.Scene();
            var s2 = new Luno.Scene.Scene();
            tree.Paint(s1, 300f, 300f, 1f);
            Element custom = tree.FindByTag("custom-shifted")!;
            Assert.Near(custom.LayoutRect.X + 15f, observedRect.X, 0.5f, "CustomPaintHandler receives translated X");
            Assert.Near(custom.LayoutRect.Y + 25f, observedRect.Y, 0.5f, "CustomPaintHandler receives translated Y");

            // Public OnCustomPaint defaults to volatile so external state changes repaint under Scene.Kept
            int paintsBefore = customPaints;
            externalCounter = 2;
            tree.Paint(s2, 300f, 300f, 1f);
            Assert.Greater(customPaints, paintsBefore, "public OnCustomPaint repaints as volatile under Scene.Kept");

            // Vertical ScrollView reserves scrollbar gutter even when wrapping is what pushes content past viewport height
            Element wrapScroll = tree.FindByTag("wrap-scroll")!;
            Element wrappedLabel = tree.FindByTag("wrapped-in-scroll")!;
            Assert.Greater(wrapScroll.ScrollContentHeight, wrapScroll.LayoutRect.H, "wrapped label overflows scroll viewport");
            Assert.True(wrappedLabel.LayoutRect.W <= wrapScroll.LayoutRect.W - LayoutEngine.VerticalScrollbarGutter + 1f,
                $"wrapped child ({wrappedLabel.LayoutRect.W}) leaves room for scrollbar gutter in {wrapScroll.LayoutRect.W}");

            // Exiting ghost inside a hidden parent is flushed rather than leaked forever
            ghost.BeginExit(() => hostBox.Remove(ghost));
            parentVis.Set(false);
            tree.Paint(s1, 300f, 300f, 1f);
            Assert.Equal(0, hostBox.Children.Count, "exiting ghost flushed when parent becomes invisible");
        });

        FluentTests.Run();
        PerfOptimizationTests.Run();
        return Test.Exit();
    }

    private sealed class DemoCounterView : Component
    {
        public Signal<int> Count { get; } = State(2);
        private readonly Memo<int> _doubled;

        public DemoCounterView() => _doubled = Computed(() => Count.Get() * 2);

        public override Element Build() => Column(
            Label("Subtitle").Muted().WithTag("demo-muted"),
            Label(() => $"Doubled: {_doubled.Get()}").Accent().WithTag("demo-accent")
        ).Padding(8f).Surface().WithTag("demo-surface");
    }

    private static void Click(UiTree tree, float x, float y)
    {
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = x, Y = y });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = x, Y = y, Button = 0 });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = x, Y = y, Button = 0 });
    }

    private sealed class MinSizeProbeSurface : ISurface
    {
        public SurfaceNative Native => default;
        public SurfaceSize Size() => new(300, 200, 1);
        public double RefreshRate() => 60;
        public void RequestFrame() { }
        public void PresentPixels(ReadOnlySpan<byte> bgra, int stride, int width, int height) { }
        public void MarkPresented() { }
        public void SetTextInput(in TextInputState state) { }
        public void SetCursor(Cursor cursor) { }
        public void Dispose() { }
    }

    private sealed class MinSizeProbeWindow : IWindow
    {
        public nint Handle => 0;
        public ISurface? Surface { get; } = new MinSizeProbeSurface();
        public string Title { get; set; } = "";
        public bool IsVisible => true;
        public void Show() { }
        public void ShowInactive() { }
        public void Hide() { }
        public void Close() { }
        public void Activate() { }
        public DipRect Bounds { get; set; }
        public DipSize ContentSize { get; set; } = new(300, 200);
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
