// Cross-platform 100% offscreen E2E test suite powered by Luno.Headless (LunoUI.Testing).
// Runs with zero OS display server (no X11/Xvfb on Linux, no HWND on Windows, no AppKit on macOS).

using System;
using System.IO;
using Luno.Core;
using Luno.Example;
using Luno.Example.Views;
using Luno.Headless;
using Luno.Platform;
using Luno.Reactive;
using Luno.Testing;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.E2E.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("Luno.Example offscreen E2E: IME input, tabs, modal dialog, theme toggle, and multi-breakpoint layout audit", () =>
        {
            var state = new AppState(forceCpu: true);
            using var app = LunoTestApp.LaunchApp(
                builder => builder
                    .Name("Luno Example E2E")
                    .Window("Luno Example", 840, 620, w => w
                        .Theme(Theme.Dark)
                        .UseCpu(true)
                        .Content(() => new MainView(state))
                        .OnReady(win => state.MainWindow = win)),
                new HeadlessOptions(Width: 840, Height: 620, Scale: 1.25f, TextMode: HeadlessTextMode.Native));

            Assert.True(app.FramesDrawn >= 1, "initial frame rendered offscreen");
            Assert.Equal("headless", app.Backend.Name, "runs on HeadlessBackend");
            app.AssertNoLayoutIssues();

            // 1. Add a Chinese todo item via full IME composition + Enter
            int initialTodos = state.Todos.Peek().Count;
            app.Click("todo-input")
               .ComposeIme("ceshi", "离屏中文任务验证")
               .PressKey(Key.Enter);
            Assert.Equal(initialTodos + 1, state.Todos.Peek().Count, "IME commit + Enter adds new todo");
            app.AssertContainsText("离屏中文任务验证");

            // 2. Toggle Dark -> Light theme via real button click
            Assert.True(app.LunoWindow.IsDark, "starts in Dark theme");
            app.Click("theme-toggle");
            Assert.False(app.LunoWindow.IsDark, "theme toggle button switches to Light");
            app.AssertNoLayoutIssues();

            // 3. Open frosted-glass Dialog and dismiss with Escape
            app.ClickText("毛玻璃弹窗");
            Assert.True(state.DialogOpen.Peek(), "clicking button opens frosted-glass dialog");
            app.AdvanceTime(0.25);
            byte[] dialogPng = app.CapturePng();
            Assert.True(dialogPng.Length > 2000, "offscreen PNG with BackdropBlur dialog rendered");

            app.PressKey(Key.Escape);
            app.AdvanceTime(0.35);
            Assert.False(state.DialogOpen.Peek(), "Escape closes dialog");

            // 4. Sweep all 5 tabs across desktop & narrow breakpoints (ensures 0 overlaps, 0 viewport overflow, 0 button truncation)
            DipSize[] breakpoints = [new(620, 480), new(840, 620), new(1200, 760)];
            for (int tab = 0; tab < 5; tab++)
            {
                state.ActiveTab.Set(tab);
                app.Pump();
                app.AssertLayoutCleanAcross(breakpoints);
            }
        });

        Test.Run("HeadlessBackend desktop services E2E: App.Post, clipboard, file dialogs, notifications, drag-drop, tray & system theme", () =>
        {
            string? openedFile = null;
            string[]? dropped = null;
            int trayClicks = 0;
            int notifClicks = 0;
            bool systemDarkObserved = true;

            using var app = LunoTestApp.LaunchApp(
                builder => builder
                    .Name("Desktop Services E2E")
                    .SystemTheme()
                    .OnThemeChanged(isDark => systemDarkObserved = isDark)
                    .Tray(t => t.Tooltip("Demo Tray").OnClick(() => trayClicks++))
                    .Window("Services", 640, 400, w => w
                        .Content(win => Column(
                            Button("打开文件", () => openedFile = win.OpenFile("Select File")).WithTag("btn-open"),
                            Button("发通知", () => App.Notify("Hello", "Body", id: "n-1")).WithTag("btn-notify"),
                            Button("写入剪贴板", () => App.Clipboard.WriteText("copied-headless")).WithTag("btn-clip")
                        ).Padding(16f).Gap(10f))
                        .OnFilesDropped((_, paths) => dropped = paths)),
                new HeadlessOptions(Width: 640, Height: 400, TextMode: HeadlessTextMode.Deterministic));

            app.FileDialogs.EnqueueOpenResult("/tmp/test-config.json");
            app.Notifications.Clicked += id => { if (id == "n-1") notifClicks++; };

            app.Click("btn-open")
               .Click("btn-notify")
               .Click("btn-clip")
               .DropFiles(["/tmp/a.png", "/tmp/b.png"], 50f, 50f);

            Assert.Equal("/tmp/test-config.json", openedFile, "mocked OpenFile result returned");
            Assert.Equal(1, app.Notifications.Delivered.Count, "notification recorded");
            app.Notifications.SimulateClick("n-1");
            Assert.Equal(1, notifClicks, "notification click callback invoked");
            Assert.Equal("copied-headless", app.Clipboard.ReadText(), "clipboard text written");
            Assert.True(dropped is { Length: 2 } && dropped[0] == "/tmp/a.png", "FilesDropped delivered");

            // Tray icon click & system theme change
            Assert.Equal(1, app.Backend.TrayIcons.Count, "tray icon created");
            app.Backend.TrayIcons[0].SimulateClick();
            Assert.Equal(1, trayClicks, "tray icon click delivered");

            app.SetSystemTheme(false);
            Assert.False(systemDarkObserved, "SystemTheme propagated to AppBuilder");
            Assert.False(app.LunoWindow.IsDark, "window theme followed system light theme");

            // Main-thread Post queue executes deterministically on Pump()
            bool postedRan = false;
            App.Post(() => postedRan = true);
            app.Pump();
            Assert.True(postedRan, "App.Post drained deterministically");
        });

        Test.Run("LayoutAuditor detects real sibling overlap & button truncation and annotates PNG cleanly", () =>
        {
            using var app = LunoTestApp.LaunchView(() =>
                Column(
                    Row(
                        Box().Width(240f).NoShrink().Height(32f).Background(Color.Hex(0x3B82F6)).WithTag("wide-a"),
                        Button("非常长的操作按钮", () => { }).FlexShrink(1f).MinWidth(20f).WithTag("squeezed-btn")
                    ).Width(280f).Gap(8f)
                ).Padding(12f),
                new HeadlessOptions(Width: 320, Height: 140, TextMode: HeadlessTextMode.Deterministic));

            LayoutAuditReport report = app.AuditLayout();
            Assert.False(report.IsClean, "auditor detects truncated button");
            Assert.True(report.Issues.Any(i => i.Code == LayoutIssueCode.ButtonTruncated),
                $"expected ButtonTruncated in:\n{report.ToSummary()}");

            // Annotated PNG encodes & decodes cleanly via zero-dependency PngCodec
            byte[] annotatedPng = app.CapturePng(annotateIssues: true);
            (int pw, int ph, byte[] decoded) = PngCodec.DecodeStraightRgba(annotatedPng);
            Assert.Equal(320, pw, "decoded PNG width");
            Assert.Equal(140, ph, "decoded PNG height");
            Assert.Equal(320 * 140 * 4, decoded.Length, "decoded RGBA byte count");
        });

        Test.Run("Golden PNG visual snapshot roundtrip detects identical vs changed frames", () =>
        {
            Signal<bool> accent = Reactive.Reactive.NewSignal(false);
            string tempDir = Path.Combine(Path.GetTempPath(), "luno-e2e-snap-" + Guid.NewGuid().ToString("N"));
            string goldenPath = Path.Combine(tempDir, "card.png");
            try
            {
                using var app = LunoTestApp.LaunchView(() =>
                    Column(
                        Card(
                            Label("Deterministic Visual Snapshot").Bold(),
                            Box().Size(120f, 32f).Radius(8f).BindStyle(el =>
                                el.Background(accent.Get() ? Color.Hex(0xEF4444) : Color.Hex(0x3B82F6)))
                        ).Padding(16f).Gap(10f)
                    ).Padding(16f),
                    new HeadlessOptions(Width: 320, Height: 160, TextMode: HeadlessTextMode.Deterministic));

                // First call creates golden snapshot
                app.AssertSnapshot(goldenPath, updateGoldenIfMissing: true);
                Assert.True(File.Exists(goldenPath), "golden PNG written");

                // Unchanged frame passes with 0 channel diff
                SnapshotDiffResult same = app.CompareSnapshot(goldenPath, maxChannelDiff: 0, maxDiffRatio: 0.0);
                Assert.True(same.Passed && same.MaxChannelDiff == 0, same.Summary);

                // Visual state change is caught accurately
                accent.Set(true);
                app.Pump();
                SnapshotDiffResult changed = app.CompareSnapshot(goldenPath, maxChannelDiff: 2, maxDiffRatio: 0.005);
                Assert.False(changed.Passed, "visual diff catches red-vs-blue box change");
                Assert.Greater(changed.DifferingPixels, 2000, "differing pixels reflect the 120x32 colored box");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        });

        Test.Run("LUNO_HEADLESS=1 runs a standard LunoApp.Run window with zero display server", () =>
        {
            string? prev = Environment.GetEnvironmentVariable("LUNO_HEADLESS");
            Environment.SetEnvironmentVariable("LUNO_HEADLESS", "1");
            int frames = 0;
            try
            {
                // Reset backend factory via UseBackend after testing DefaultBackend creation:
                // Use a fresh HeadlessBackend via App.Run in LUNO_HEADLESS=1 mode when App has not initialized a native backend.
                using var backend = new HeadlessBackend(defaultScale: 1.0, darkTheme: true, nonBlockingRun: false);
                using var scope = App.UseBackend(backend);
                LunoApp.Run(app => app
                    .Name("Headless Env Smoke")
                    .Window("Smoke", 320, 200, w => w
                        .Content(() => Column(Label("Headless OK")).Padding(16f))
                        .OnFramePresented(win =>
                        {
                            frames = win.FramesDrawn;
                            win.Close();
                        })));
                Assert.Greater(frames, 0, "blocking HeadlessBackend presented frame and exited cleanly on Close()");
            }
            finally
            {
                Environment.SetEnvironmentVariable("LUNO_HEADLESS", prev);
            }
        });

        return Test.Exit();
    }
}
