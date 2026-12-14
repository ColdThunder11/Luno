// Luno.Example — showcase of Luno's declarative desktop UI stack (M1–M8).
//
// Usage:
//   Luno.Example [--cpu] [--demo <dir>] [--exit-after <ms>] [--log <path>]

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Luno.Example.Views;
using Luno.Platform;
using Luno.Raster;
using Luno.Ui;

namespace Luno.Example;

internal static class Program
{
    private static int Main(string[] args)
    {
        bool forceCpu = false;
        string? demoDir = null;
        string? logPath = null;
        int exitAfter = -1;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--cpu") forceCpu = true;
            else if (args[i] == "--demo" && i + 1 < args.Length) demoDir = args[++i];
            else if (args[i] == "--log" && i + 1 < args.Length) logPath = args[++i];
            else if (args[i] == "--exit-after" && i + 1 < args.Length) exitAfter = int.Parse(args[++i]);
        }

        var report = new StringBuilder();
        var state = new AppState(forceCpu);
        LunoWindow? mainWin = null;
        bool rendererSynced = false;
        int exitCode = 0;

        try
        {
            LunoApp.Run(app => app
                .Name("Luno Example")
                .OnReady(() =>
                {
                    report.AppendLine($"backend: {App.Backend.Name}");
                    if (logPath is not null) report.AppendLine($"capabilities: {App.Capabilities}");
                    report.AppendLine($"runtime: {RuntimeInformation.FrameworkDescription}, {(RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT")}");
                })
                .Tray(t => t
                    .Tooltip("Luno Example · 后台托盘/状态栏图标")
                    .Icon(state.BadgeImage)
                    .OnClick(() =>
                    {
                        mainWin?.Native.Show();
                        mainWin?.Toast("已通过托盘/状态栏图标唤起主窗口", ToastKind.Info);
                    })
                    .Menu(
                        new TrayMenuItem("显示主窗口", () => mainWin?.Native.Show()),
                        new TrayMenuItem("切换深色 / 浅色主题", () => mainWin?.ToggleTheme()),
                        new TrayMenuItem("发送原生系统通知", () => App.Notify("Luno 托盘通知", "来自 Windows 托盘 / macOS 顶部状态栏菜单！")),
                        TrayMenuItem.Separator,
                        new TrayMenuItem("退出 Luno Example", App.Quit)))
                .Window("Luno Example · 纯 C# 桌面 UI 框架完整示例", 840, 620, w => w
                    .Center()
                    .Theme(Theme.Dark)
                    .UseCpu(forceCpu)
                    .Icon(state.BadgeImage)
                    .Content(() => new MainView(state))
                    .OnContextMenu(win => state.DialogOpen.Peek() ? null :
                    [
                        new MenuItem("切换深色 / 浅色主题", win.ToggleTheme),
                        new MenuItem("打开毛玻璃弹窗 (Dialog)", () => state.DialogOpen.Value = true),
                        MenuItem.Separator,
                        new MenuItem("弹出成功 Toast 通知", () => win.Toast("已触发右键菜单通知", ToastKind.Success)),
                    ])
                    .OnFilesDropped((win, paths) => state.HandleDroppedFiles(win, paths))
                    .OnFramePresented(win =>
                    {
                        if (!rendererSynced)
                        {
                            rendererSynced = true;
                            state.RendererName.Value = win.RendererName;
                        }
                    })
                    .OnReady(win =>
                    {
                        mainWin = win;
                        App.Notifications.Clicked += id =>
                        {
                            string msg = $"已响应系统通知点击 (id={id})";
                            state.ClipStatus.Value = msg;
                            win.Toast(msg, ToastKind.Success);
                        };
                        if (demoDir is not null) ScheduleDemoCapture(win, state, demoDir, report);
                        if (exitAfter >= 0) ScheduleAutoExit(win, exitAfter);
                    })));

            report.AppendLine($"closed cleanly: {mainWin?.FramesDrawn ?? 0} frames, renderer={mainWin?.RendererName ?? "none"}, todos={state.Todos.Peek().Count}");
            if ((mainWin?.FramesDrawn ?? 0) <= 0) exitCode = 1;
        }
        catch (Exception ex)
        {
            report.AppendLine("failed: " + ex);
            exitCode = 1;
        }

        if (logPath is not null) File.WriteAllText(logPath, report.ToString());
        return exitCode;
    }

    private static void ScheduleDemoCapture(LunoWindow win, AppState state, string demoDir, StringBuilder report)
    {
        Directory.CreateDirectory(demoDir);
        _ = Task.Delay(250).ContinueWith(_ => win.Post(() =>
        {
            DipSize size = win.Native.ContentSize;
            report.AppendLine($"window: visible={win.Native.IsVisible}, content={size.Width}x{size.Height}");
            Element? input = win.Tree.FindByTag("todo-input");
            if (input is not null)
            {
                ClickElement(win.Tree, input);
                win.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = "shurufa", Caret = 7 });
                win.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "测试中文输入法与剪贴板提交" });
                win.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = "", Caret = 0 });
                win.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Enter });
            }
            SaveSnapshot(win.Tree, win.Native.Surface!, Path.Combine(demoDir, "example-tab0-todo.png"));

            state.ActiveTab.Set(1);
            state.DialogOpen.Set(true);
            SettleAndSnapshot(win.Tree, win.Native.Surface!, Path.Combine(demoDir, "example-tab1-dialog.png"));
            state.DialogOpen.Set(false);
            Settle(win.Tree, win.Native.Surface!);

            state.ActiveTab.Set(2);
            SettleAndSnapshot(win.Tree, win.Native.Surface!, Path.Combine(demoDir, "example-tab2-vlist.png"));

            state.ActiveTab.Set(3);
            win.Theme.Set(Theme.Light);
            SettleAndSnapshot(win.Tree, win.Native.Surface!, Path.Combine(demoDir, "example-tab3-light.png"));

            state.ActiveTab.Set(4);
            SettleAndSnapshot(win.Tree, win.Native.Surface!, Path.Combine(demoDir, "example-tab4-table.png"));
            if (win.Tree.FindByTag("desktop-modes") is { } modes)
                ClickElement(win.Tree, modes.Children[1]);
            SettleAndSnapshot(win.Tree, win.Native.Surface!, Path.Combine(demoDir, "example-tab4-grid.png"));
            win.Theme.Set(Theme.Dark);
            state.ActiveTab.Set(0);
            report.AppendLine($"demo completed: todos={state.Todos.Peek().Count}, done={state.DoneCount.Peek()}");
        }), TaskScheduler.Default);
    }

    private static void ScheduleAutoExit(LunoWindow win, int delayMs)
    {
        _ = Task.Delay(delayMs).ContinueWith(_ => win.Post(() =>
        {
            win.Close();
            App.Quit();
        }), TaskScheduler.Default);
    }

    private static void ClickElement(UiTree tree, Element el)
    {
        float x = el.LayoutRect.X + el.LayoutRect.W * 0.5f;
        float y = el.LayoutRect.Y + el.LayoutRect.H * 0.5f;
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = x, Y = y });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = x, Y = y, Button = 0 });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = x, Y = y, Button = 0 });
    }

    private static void Settle(UiTree tree, ISurface surface)
    {
        SurfaceSize sz = surface.Size();
        float scale = sz.Scale > 0 ? (float)sz.Scale : 1f;
        var scene = new Scene.Scene();
        tree.Paint(scene, (float)sz.Width, (float)sz.Height, scale);
        for (int i = 0; i < 6; i++)
        {
            tree.AdvanceTime(0.15);
            scene = new Scene.Scene();
            tree.Paint(scene, (float)sz.Width, (float)sz.Height, scale);
        }
    }

    private static void SettleAndSnapshot(UiTree tree, ISurface surface, string path)
    {
        Settle(tree, surface);
        SaveSnapshot(tree, surface, path);
    }

    private static void SaveSnapshot(UiTree tree, ISurface surface, string path)
    {
        SurfaceSize sz = surface.Size();
        float scale = sz.Scale > 0 ? (float)sz.Scale : 1f;
        var scene = new Scene.Scene();
        tree.Paint(scene, (float)sz.Width, (float)sz.Height, scale);
        var img = new RasterImage(scene.Width, scene.Height);
        new RasterRenderer().Render(img, scene);
        DemoPng.Save(path, img);
    }
}
