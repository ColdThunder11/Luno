// Luno.Example — comprehensive showcase of Luno's desktop UI stack (M1–M8):
//   - Fine-grained Luno.Reactive signals, memos, Show (with ExitStyle), and keyed ForEach
//   - Retained Luno.Ui Flexbox (Wrap, Absolute, ZIndex), ScrollView, VirtualList (10,000 items)
//   - Chinese IME + caret + selection + Win32 Clipboard in TextInput & multiline TextArea
//   - Overlays: frosted-glass BackdropBlur Dialog, Select dropdown, ContextMenu, Tooltip, Toast
//   - Rich visuals: Oklab gradients, Spring physics, PngDecoder Image, custom Canvas
//   - Windows desktop integration: Native OpenFile dialog (comdlg32), File Drop (WM_DROPFILES)
//   - Vulkan 1.3 hardware renderer with dirty-rect partial repaint & ClearType + CPU fallback (--cpu)
//
// Usage:
//   Luno.Example [--cpu] [--demo <dir>] [--exit-after <ms>] [--log <path>]

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Luno.Core;
using Luno.MacOS.Text;
using Luno.Metal;
using Luno.Platform;
using Luno.Raster;
using Luno.Reactive;
using Luno.Text;
using Luno.Ui;
using Luno.Vulkan;
using Luno.Vulkan.Interop;
using Luno.Windows.Text;
using static Luno.Ui.Views;

namespace Luno.Example;

internal sealed record TodoItem(int Id, string Title, Signal<bool> Done);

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
        int exitCode = 0;
        try
        {
            var app = new ExampleApp(report, forceCpu, demoDir, exitAfter);
            App.Run(app, new AppOptions { Name = "Luno Example" });
            report.AppendLine($"closed cleanly: {app.FramesDrawn} frames, renderer={app.RendererName}, todos={app.TodoCount}");
            if (app.FramesDrawn <= 0) exitCode = 1;
        }
        catch (Exception ex)
        {
            report.AppendLine("failed: " + ex);
            exitCode = 1;
        }

        if (logPath is not null)
        {
            File.WriteAllText(logPath, report.ToString());
        }
        return exitCode;
    }
}

internal sealed class ExampleApp(StringBuilder report, bool forceCpu, string? demoDir, int exitAfter) : AppHandler
{
    private UiWindowHost? _host;
    private Signal<List<TodoItem>>? _todos;

    public int FramesDrawn => _host?.FramesDrawn ?? 0;
    public string RendererName => _host?.RendererName ?? "none";
    public int TodoCount => _todos?.Peek().Count ?? 0;

    public override void Ready()
    {
        report.AppendLine($"backend: {App.Backend.Name}");
        report.AppendLine($"runtime: {RuntimeInformation.FrameworkDescription}, {(RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT")}");

        // Reactive application state
        Signal<Theme> theme = Reactive.Reactive.NewSignal(Theme.Dark);
        Signal<int> activeTab = Reactive.Reactive.NewSignal(0);
        Signal<string> rendererName = Reactive.Reactive.NewSignal(
            forceCpu ? "CPU (Luno.Raster)" : OperatingSystem.IsMacOS() ? "Metal" : "Vulkan");
        Signal<bool> dialogOpen = Reactive.Reactive.NewSignal(false);
        Signal<int> renderPreset = Reactive.Reactive.NewSignal(0);
        Signal<string> fileStatus = Reactive.Reactive.NewSignal("可将文件拖拽到窗口，或点击“打开文件...”测试原生对话框");

        // Tab 0: Todo list + Chinese IME TextInput
        int nextId = 4;
        Signal<List<TodoItem>> todos = Reactive.Reactive.NewSignal(new List<TodoItem>
        {
            new(1, "M1–M5：Vulkan 渲染管线、DirectWrite 中英文混排、保留式 UI 与中文 IME", Reactive.Reactive.NewSignal(true)),
            new(2, "M6–M7：毛玻璃弹窗、万行虚拟列表、增量脏矩形重绘与 ClearType 双源混合", Reactive.Reactive.NewSignal(true)),
            new(3, "M8：原生文件对话框、文件拖拽、无边框标题栏与系统托盘图标", Reactive.Reactive.NewSignal(false)),
        });
        _todos = todos;
        Signal<string> draft = Reactive.Reactive.NewSignal("");
        Signal<int> filter = Reactive.Reactive.NewSignal(0);

        Memo<int> doneCount = Reactive.Reactive.NewMemo(() =>
        {
            int n = 0;
            foreach (TodoItem item in todos.Get())
            {
                if (item.Done.Get()) n++;
            }
            return n;
        });

        Memo<IReadOnlyList<TodoItem>> filteredTodos = Reactive.Reactive.NewMemo<IReadOnlyList<TodoItem>>(() =>
        {
            int f = filter.Get();
            List<TodoItem> all = todos.Get();
            if (f == 0) return all;
            var res = new List<TodoItem>(all.Count);
            foreach (TodoItem item in all)
            {
                bool d = item.Done.Get();
                if ((f == 1 && !d) || (f == 2 && d)) res.Add(item);
            }
            return res;
        });

        void AddTodo(string? raw = null)
        {
            string text = (raw ?? draft.Peek()).Trim();
            if (text.Length == 0) return;
            var next = new List<TodoItem>(todos.Peek()) { new(nextId++, text, Reactive.Reactive.NewSignal(false)) };
            todos.Set(next);
            draft.Set(string.Empty);
        }

        void RemoveTodo(int id)
        {
            List<TodoItem> cur = todos.Peek();
            todos.Set(cur.Where(t => t.Id != id).ToList());
        }

        // Tab 1: Controls, Overlays & Desktop Integration
        Signal<bool> autoSave = Reactive.Reactive.NewSignal(true);
        Signal<bool> notifications = Reactive.Reactive.NewSignal(true);
        Signal<float> volume = Reactive.Reactive.NewSignal(72f);
        Signal<string> clipStatus = Reactive.Reactive.NewSignal("右键窗口任意处可弹出 ContextMenu，悬停按钮查看 Tooltip");

        // Tab 2: Multiline TextArea + SelectableText + 10,000-row VirtualList
        Signal<string> notes = Reactive.Reactive.NewSignal(
            "欢迎体验 Luno TextArea 多行编辑器！\n支持中文输入法（IMM32）、自动换行、方向键上下跨行保持列位置、滚轮滚动与 Ctrl+C/V 剪贴板。");
        var virtualRows = new string[10_000];
        for (int i = 0; i < virtualRows.Length; i++)
        {
            virtualRows[i] = $"虚拟列表条目 #{i + 1:D5} · O(可见行数) 恒定节点挂载，10,000 行丝滑滚动";
        }
        Signal<IReadOnlyList<string>> vlistSource = Reactive.Reactive.NewSignal<IReadOnlyList<string>>(virtualRows);

        // Tab 3: Graphics, PngDecoder Image, Canvas, Spring Animation & Counter
        Signal<int> counter = Reactive.Reactive.NewSignal(3);
        Signal<bool> springRight = Reactive.Reactive.NewSignal(false);
        Scene.Image badgeImage = BuildProceduralPngImage();
        int badgeNum = 0;
        bool taskbarProgressOn = false;

        // Apply custom RGBA icon to Windows Taskbar / macOS Dock immediately!
        if (badgeImage.Pix is { } iconPix)
        {
            App.Icon.SetIcon(iconPix, badgeImage.W, badgeImage.H);
        }

        ITextEngine textEngine = OperatingSystem.IsWindows()
            ? new DirectWriteEngine()
            : OperatingSystem.IsMacOS()
                ? new CoreTextEngine()
                : new StubTextEngine();
        Func<ISurface, ISurfaceRenderer?>? gpuFactory = forceCpu ? null : TryCreateGpuRenderer;

        IWindow? mainWindow = null;
        UiWindowHost? hostRef = null;

        void ShowNotice(string msg, ToastKind kind = ToastKind.Info)
        {
            if (hostRef is not null)
            {
                Overlays.ShowToast(hostRef.Tree, msg, kind);
            }
        }

        var host = new UiWindowHost(
            buildView: () => BuildAppView(
                theme, activeTab, rendererName, dialogOpen, renderPreset, fileStatus,
                todos, filteredTodos, doneCount, draft, filter, AddTodo, RemoveTodo,
                autoSave, notifications, volume, clipStatus,
                notes, vlistSource,
                counter, springRight, badgeImage,
                () => mainWindow,
                ShowNotice,
                onCycleBadge: () =>
                {
                    badgeNum = (badgeNum + 1) % 5;
                    string label = badgeNum == 0 ? string.Empty : badgeNum == 4 ? "99+" : badgeNum.ToString();
                    App.Icon.SetBadge(label);
                    clipStatus.Set(label.Length == 0 ? "已清除任务栏/Dock 角标" : $"已设置任务栏/Dock 角标：{label}");
                },
                onToggleTaskbarProgress: () =>
                {
                    taskbarProgressOn = !taskbarProgressOn;
                    if (taskbarProgressOn)
                    {
                        double frac = volume.Peek() / 100.0;
                        App.Icon.SetProgress(AppIconProgressState.Normal, frac);
                        clipStatus.Set($"任务栏/Dock 进度条已开启：{Math.Round(frac * 100)}%");
                    }
                    else
                    {
                        App.Icon.SetProgress(AppIconProgressState.None);
                        clipStatus.Set("已清除任务栏/Dock 进度条");
                    }
                }),
            textEngine: textEngine,
            themeSignal: theme,
            clipboard: App.Clipboard,
            gpuRendererFactory: gpuFactory,
            postToMain: App.Post);
        hostRef = host;
        _host = host;

        // Right-click ContextMenu anywhere on the surface (suppressed while modal Dialog is open).
        host.Tree.SecondaryClick += (_, x, y) =>
        {
            if (dialogOpen.Peek()) return;
            Overlays.ShowContextMenu(host.Tree, x, y,
                new MenuItem("切换深色 / 浅色主题", () => theme.Update(t => t.IsDark ? Theme.Light : Theme.Dark)),
                new MenuItem("打开毛玻璃弹窗 (Dialog)", () => dialogOpen.Set(true)),
                MenuItem.Separator,
                new MenuItem("弹出成功 Toast 通知", () => ShowNotice("已触发右键菜单通知", ToastKind.Success)));
        };

        // File drag-and-drop (M8 WM_DROPFILES)
        host.FilesReceived += paths =>
        {
            string summary = paths.Length == 1
                ? $"已拖入文件：{Path.GetFileName(paths[0])}"
                : $"已拖入 {paths.Length} 个文件：{Path.GetFileName(paths[0])} 等";
            fileStatus.Set(summary);
            ShowNotice(summary, ToastKind.Success);
        };

        // Native OS notification click callback
        App.Notifications.Clicked += id =>
        {
            string msg = $"已响应系统通知点击 (id={id})";
            clipStatus.Set(msg);
            ShowNotice(msg, ToastKind.Success);
        };

        bool labelSynced = false;
        host.FramePresented += () =>
        {
            if (!labelSynced)
            {
                labelSynced = true;
                rendererName.Set(host.RendererName);
            }
        };

        IWindow window = App.NewWindow(new WindowOptions
        {
            Title = "Luno Example · 纯 C# 桌面 UI 框架完整示例",
            Width = 840,
            Height = 620,
            Center = true,
            Surface = true,
        }, host);
        mainWindow = window;

        host.Attach(window);

        if (demoDir is not null)
        {
            Directory.CreateDirectory(demoDir);
            _ = Task.Delay(250).ContinueWith(_ => App.Post(() =>
            {
                // 1. Focus TextInput, simulate Chinese IME preedit + commit + Enter submit!
                Element? input = host.Tree.FindByTag("todo-input");
                if (input is not null)
                {
                    ClickElement(host.Tree, input);
                    host.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = "shurufa", Caret = 7 });
                    host.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = "测试中文输入法与剪贴板提交" });
                    host.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = "", Caret = 0 });
                    host.Tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = Key.Enter });
                }
                SaveSnapshot(host.Tree, window.Surface!, Path.Combine(demoDir, "example-tab0-todo.png"));

                // 2. Switch to Tab 1 + open frosted-glass BackdropBlur Dialog!
                activeTab.Set(1);
                dialogOpen.Set(true);
                SettleAndSnapshot(host.Tree, window.Surface!, Path.Combine(demoDir, "example-tab1-dialog.png"));
                dialogOpen.Set(false);
                Settle(host.Tree, window.Surface!);

                // 3. Tab 2: Multiline TextArea + 10,000-row VirtualList
                activeTab.Set(2);
                SettleAndSnapshot(host.Tree, window.Surface!, Path.Combine(demoDir, "example-tab2-vlist.png"));

                // 4. Tab 3: Graphics, PngDecoder Image, Canvas, Spring + Light theme
                activeTab.Set(3);
                theme.Set(Theme.Light);
                SettleAndSnapshot(host.Tree, window.Surface!, Path.Combine(demoDir, "example-tab3-light.png"));

                // Return to Dark Tab 0 for any live Vulkan window capture
                theme.Set(Theme.Dark);
                activeTab.Set(0);
                report.AppendLine($"demo completed: todos={todos.Peek().Count}, done={doneCount.Peek()}");
            }), TaskScheduler.Default);
        }

        if (exitAfter >= 0)
        {
            _ = Task.Delay(exitAfter).ContinueWith(_ => App.Post(() =>
            {
                window.Close();
                App.Quit();
            }), TaskScheduler.Default);
        }
    }

    private static Element BuildAppView(
        Signal<Theme> theme,
        Signal<int> activeTab,
        Signal<string> rendererName,
        Signal<bool> dialogOpen,
        Signal<int> renderPreset,
        Signal<string> fileStatus,
        Signal<List<TodoItem>> todos,
        Memo<IReadOnlyList<TodoItem>> filteredTodos,
        Memo<int> doneCount,
        Signal<string> draft,
        Signal<int> filter,
        Action<string?> addTodo,
        Action<int> removeTodo,
        Signal<bool> autoSave,
        Signal<bool> notifications,
        Signal<float> volume,
        Signal<string> clipStatus,
        Signal<string> notes,
        Signal<IReadOnlyList<string>> vlistSource,
        Signal<int> counter,
        Signal<bool> springRight,
        Scene.Image badgeImage,
        Func<IWindow?> getWindow,
        Action<string, ToastKind> showNotice,
        Action onCycleBadge,
        Action onToggleTaskbarProgress)
    {
        return Column(
            // Top bar
            Row(
                Row(Label("L").FontSize(18f).FontWeight(FontWeight.Bold).Color(new Color(255, 255, 255, 255)).NoWrap())
                    .Size(36f, 36f)
                    .Radius(10f)
                    .Justify(Justify.Center)
                    .AlignItems(Align.Center)
                    .FlexShrink(0f)
                    .Gradient(new Color(64, 132, 255, 255), new Color(168, 76, 224, 255), 135f),

                Column(
                    Label("Luno Example")
                        .FontSize(18f)
                        .FontWeight(FontWeight.Bold)
                        .BindStyle(el => el.Color(theme.Get().Text)),
                    Label("纯 C# .NET 10 NativeAOT · DirectWrite · Vulkan 1.3 / CPU")
                        .FontSize(12f)
                        .NoWrap()
                        .BindStyle(el => el.Color(theme.Get().TextMuted))
                ).Gap(1f),

                Spacer(),

                Badge(() => rendererName.Get()),

                Button("毛玻璃弹窗", () => dialogOpen.Set(true))
                    .WithTooltip("打开带有实时 BackdropBlur 的模态弹窗"),

                Button(
                    () => theme.Get().IsDark ? "☀ 浅色" : "☾ 深色",
                    () => theme.Update(t => t.IsDark ? Theme.Light : Theme.Dark))
                    .WithTooltip("一键切换深色 / 浅色主题")
                    .WithTag("theme-toggle")
            ).Gap(10f).AlignItems(Align.Center),

            // Navigation tabs
            Row(
                Tabs(activeTab, "任务清单 (IME)", "控件与桌面集成", "多行编辑与万行列表", "图形与弹簧动画").WithTag("main-tabs"),
                Spacer(),
                Label("右键弹出菜单")
                    .FontSize(12f)
                    .NoWrap()
                    .BindStyle(el => el.Color(theme.Get().TextMuted))
            ).Gap(12f).AlignItems(Align.Center),

            // Active page container
            Box(
                Show(
                    () => activeTab.Get() == 0,
                    () => BuildTodoTab(theme, todos, filteredTodos, doneCount, draft, filter, addTodo, removeTodo))
                    .FlexGrow(1f),
                Show(
                    () => activeTab.Get() == 1,
                    () => BuildControlsTab(theme, autoSave, notifications, volume, renderPreset, clipStatus, fileStatus, dialogOpen, getWindow, showNotice, onCycleBadge, onToggleTaskbarProgress))
                    .FlexGrow(1f),
                Show(
                    () => activeTab.Get() == 2,
                    () => BuildRichTab(theme, notes, vlistSource))
                    .FlexGrow(1f),
                Show(
                    () => activeTab.Get() == 3,
                    () => BuildGraphicsTab(theme, counter, springRight, badgeImage))
                    .FlexGrow(1f)
            ).FlexGrow(1f),

            // Modal Dialog mounted on OverlayRoot with frosted-glass BackdropBlur!
            Dialog(
                dialogOpen,
                "毛玻璃模态弹窗 (BackdropBlur)",
                body: () => Column(
                    Label("此弹窗渲染在独立的 OverlayRoot 图层，背景实时执行 3-pass 高斯模糊（Vulkan GPU 与 CPU 软光栅逐像素一致）。")
                        .FontSize(14f)
                        .BindStyle(el => el.Color(theme.Get().Text)),
                    Label("支持点击遮罩或按 Esc 键关闭，并伴随进/离场动画。")
                        .FontSize(13f)
                        .BindStyle(el => el.Color(theme.Get().TextMuted))
                ).Gap(8f),
                footer: () => Row(
                    Spacer(),
                    Button("关闭", () => dialogOpen.Set(false)),
                    PrimaryButton("确认并提示", () =>
                    {
                        dialogOpen.Set(false);
                        showNotice("弹窗操作已确认！", ToastKind.Success);
                    })
                ).Gap(10f))
        ).Padding(22f).Gap(14f);
    }

    private static Element BuildTodoTab(
        Signal<Theme> theme,
        Signal<List<TodoItem>> todos,
        Memo<IReadOnlyList<TodoItem>> filteredTodos,
        Memo<int> doneCount,
        Signal<string> draft,
        Signal<int> filter,
        Action<string?> addTodo,
        Action<int> removeTodo)
    {
        return Card(
            Row(
                TextInput(draft, placeholder: "输入新任务（支持中文输入法、选区、Ctrl+C/V、回车添加）...", onSubmit: s => addTodo(s))
                    .FlexGrow(1f)
                    .WithTag("todo-input"),
                PrimaryButton("+ 添加", () => addTodo(null))
                    .BindDisabled(() => string.IsNullOrWhiteSpace(draft.Get()))
                    .WithTag("todo-add")
            ).Gap(10f),

            Row(
                Tabs(filter, "全部", "未完成", "已完成"),
                Spacer(),
                Label(() => $"已完成 {doneCount.Get()} / {todos.Get().Count}")
                    .FontSize(13f)
                    .FontWeight(FontWeight.Medium)
                    .BindStyle(el => el.Color(theme.Get().TextMuted))
            ).Gap(12f),

            ProgressBar(() =>
            {
                int total = todos.Get().Count;
                return total == 0 ? 0f : (float)doneCount.Get() / total;
            }, height: 7f),

            ScrollView(
                ForEach(
                    () => filteredTodos.Get(),
                    item => item.Id,
                    item => Row(
                        Checkbox(item.Done, string.Empty),
                        Label(item.Title)
                            .FontSize(14f)
                            .FlexGrow(1f)
                            .BindStyle(el =>
                            {
                                Theme t = theme.Get();
                                el.Color(item.Done.Get() ? t.TextMuted : t.Text);
                            }),
                        Button("删除", () => removeTodo(item.Id))
                            .Padding(5f, 10f)
                    )
                    .Gap(8f)
                    .Padding(8f, 12f)
                    .Radius(10f)
                    .BindStyle(el =>
                    {
                        Theme t = theme.Get();
                        el.Background(t.Surface)
                          .Border(1f, t.BorderSubtle);
                    }),
                    gap: 8f)
            ).FlexGrow(1f).MinHeight(180f)
        ).FlexGrow(1f);
    }

    private static Element BuildControlsTab(
        Signal<Theme> theme,
        Signal<bool> autoSave,
        Signal<bool> notifications,
        Signal<float> volume,
        Signal<int> renderPreset,
        Signal<string> clipStatus,
        Signal<string> fileStatus,
        Signal<bool> dialogOpen,
        Func<IWindow?> getWindow,
        Action<string, ToastKind> showNotice,
        Action onCycleBadge,
        Action onToggleTaskbarProgress)
    {
        return Card(
            Label("交互控件、浮层与 Windows 桌面集成")
                .FontSize(16f)
                .FontWeight(FontWeight.SemiBold)
                .BindStyle(el => el.Color(theme.Get().Text)),

            Row(
                Switch(autoSave, "自动保存工作区"),
                Switch(notifications, "Toast 通知提示"),
                Spacer(),
                Label("预设：").FontSize(13f).NoWrap().BindStyle(el => el.Color(theme.Get().TextMuted)),
                Select(renderPreset, ["高性能 Vulkan", "省电局部重绘", "纯 CPU 软光栅"]).Width(175f)
            ).Gap(14f).AlignItems(Align.Center),

            Divider(),

            Column(
                Row(
                    Label("滑块与进度条（支持鼠标拖拽与 ← → 方向键）")
                        .FontSize(13.5f)
                        .BindStyle(el => el.Color(theme.Get().Text)),
                    Spacer(),
                    Badge(() => $"{MathF.Round(volume.Get()):0}%")
                ),
                Slider(volume, 0f, 100f),
                ProgressBar(() => volume.Get() / 100f, height: 8f)
            ).Gap(8f),

            Divider(),

            Column(
                Row(
                    PrimaryButton("打开毛玻璃弹窗", () => dialogOpen.Set(true)),
                    Button("应用内 Toast", () => showNotice("这是一条应用内自动消失的 Toast 通知", ToastKind.Info)),
                    Button("系统原生通知", () =>
                    {
                        bool ok = App.Notify(
                            "Luno 原生系统通知",
                            "来自 Windows / macOS 操作系统的原生通知横幅，点击可回调应用！",
                            NotificationIcon.Info,
                            id: "luno-demo-notify");
                        clipStatus.Set(ok ? "已发送原生系统通知（请查看屏幕右下角/通知中心）" : "当前环境未接受系统通知");
                    }).WithTooltip("发送 Windows Action Center / macOS 通知中心原生横幅"),
                    Button("任务栏/Dock 角标", onCycleBadge)
                        .WithTooltip("循环设置 Windows 任务栏叠加角标 / macOS Dock 角标"),
                    Button("任务栏/Dock 进度", onToggleTaskbarProgress)
                        .WithTooltip("按当前滑块百分比切换 Windows 任务栏 / macOS Dock 进度条"),
                    Button("打开文件...", () =>
                    {
                        string? picked = App.FileDialogs.OpenFile(getWindow(), "选择文件", "所有文件 (*.*)|*.*|PNG 图片 (*.png)|*.png");
                        if (picked is not null)
                        {
                            fileStatus.Set("已选择文件：" + picked);
                            showNotice("已选择：" + Path.GetFileName(picked), ToastKind.Success);
                        }
                    }).WithTooltip("调用原生 Win32 comdlg32.dll 文件对话框"),
                    Button("复制剪贴板", () =>
                    {
                        const string sample = "来自 Luno.Example 的中文剪贴板内容 · 2026";
                        App.Clipboard.WriteText(sample);
                        clipStatus.Set("已写入剪贴板：" + sample);
                        showNotice("已写入系统剪贴板", ToastKind.Success);
                    })
                ).Wrap().Gap(10f),
                Label(() => fileStatus.Get())
                    .FontSize(12.5f)
                    .BindStyle(el => el.Color(theme.Get().Accent)),
                Label(() => clipStatus.Get())
                    .FontSize(12.5f)
                    .BindStyle(el => el.Color(theme.Get().TextMuted))
            ).Gap(8f)
        ).FlexGrow(1f);
    }

    private static Element BuildRichTab(
        Signal<Theme> theme,
        Signal<string> notes,
        Signal<IReadOnlyList<string>> vlistSource)
    {
        return Column(
            Card(
                Row(
                    Label("多行编辑器 (TextArea · 支持中文 IME 与滚动)")
                        .FontSize(14.5f)
                        .FontWeight(FontWeight.SemiBold)
                        .BindStyle(el => el.Color(theme.Get().Text)),
                    Spacer(),
                    SelectableText("可拖拽选区并 Ctrl+C 复制的只读文本")
                        .FontSize(12.5f)
                        .BindStyle(el => el.Color(theme.Get().Accent))
                ).Gap(10f),
                TextArea(notes, placeholder: "输入多行笔记...").Height(104f)
            ).Padding(16f).Gap(10f),

            Card(
                Row(
                    Label("10,000 行虚拟列表 (VirtualList)")
                        .FontSize(14.5f)
                        .FontWeight(FontWeight.SemiBold)
                        .BindStyle(el => el.Color(theme.Get().Text)),
                    Spacer(),
                    Badge("仅挂载可见窗口 +2 行")
                ).Gap(10f),
                VirtualList(
                    () => vlistSource.Get(),
                    rowHeight: 34f,
                    (text, idx) => Row(
                        Badge($"#{idx + 1}"),
                        Label(text)
                            .FontSize(13f)
                            .NoWrap()
                            .BindStyle(el => el.Color(theme.Get().Text))
                    )
                    .Gap(10f)
                    .Padding(4f, 10f)
                    .Radius(8f)
                    .AlignItems(Align.Center)
                    .BindStyle(el =>
                    {
                        Theme t = theme.Get();
                        el.Background(idx % 2 == 0 ? t.Surface : t.CardBackground);
                    }))
                    .FlexGrow(1f)
                    .MinHeight(180f)
            ).Padding(16f).Gap(10f).FlexGrow(1f)
        ).Gap(12f).FlexGrow(1f);
    }

    private static Element BuildGraphicsTab(
        Signal<Theme> theme,
        Signal<int> counter,
        Signal<bool> springRight,
        Scene.Image badgeImage)
    {
        return Column(
            Row(
                Column(
                    Label("Oklab 感知均匀渐变 · 连续曲率圆角 · 零依赖 PNG 解码")
                        .FontSize(17f)
                        .FontWeight(FontWeight.Bold)
                        .Color(new Color(255, 255, 255, 255)),
                    Label("Vulkan 1.3 GPU 与 CPU 软光栅逐像素一致，支持脏矩形增量重绘与 ClearType 双源混合。")
                        .FontSize(13f)
                        .Color(new Color(235, 242, 255, 235))
                ).Gap(6f).FlexGrow(1f),

                // Procedural PNG encoded with PngEncoder & decoded with PngDecoder!
                Image(badgeImage).Size(64f, 64f).Radius(14f).FlexShrink(0f)
            )
            .Padding(20f)
            .Gap(16f)
            .Radius(18f)
            .AlignItems(Align.Center)
            .Gradient(new Color(38, 86, 208, 255), new Color(156, 56, 152, 255), 130f)
            .Shadow(0f, 12f, 30f, new Color(0, 0, 0, 120))
            .Enter(e => { e.Opacity = 0f; e.TranslateY = 10f; })
            .Transition(AnimationSpec.Smooth),

            Card(
                Row(
                    Column(
                        Label("阻尼弹簧动画（Spring.Bouncy）与自定义 Canvas")
                            .FontSize(15f)
                            .FontWeight(FontWeight.SemiBold)
                            .BindStyle(el => el.Color(theme.Get().Text)),
                        Label("支持中途打断并保留动量；右侧为 Views.Canvas 直接绘制的场景条形图")
                            .FontSize(12.5f)
                            .BindStyle(el => el.Color(theme.Get().TextMuted))
                    ).Gap(2f).FlexGrow(1f),
                    PrimaryButton("切换弹簧位置", () => springRight.Update(v => !v)).WithTag("spring-btn")
                ).Gap(12f).AlignItems(Align.Center),

                Row(
                    Row(
                        Row(Label("Spring").FontSize(13f).FontWeight(FontWeight.Bold).Color(new Color(255, 255, 255, 255)).NoWrap())
                            .Size(88f, 34f)
                            .Radius(17f)
                            .Justify(Justify.Center)
                            .AlignItems(Align.Center)
                            .Transition(AnimationSpec.Bouncy)
                            .BindStyle(el =>
                            {
                                Theme t = theme.Get();
                                bool right = springRight.Get();
                                el.Background(right ? t.Success : t.Accent)
                                  .Translate(right ? 210f : 0f, 0f);
                            })
                    )
                    .FlexGrow(1f)
                    .Padding(6f)
                    .Radius(22f)
                    .BindStyle(el =>
                    {
                        Theme t = theme.Get();
                        el.Background(t.Surface).Border(1f, t.BorderSubtle);
                    }),

                    // Custom Canvas bar chart
                    Canvas((scene, rect, scale) =>
                    {
                        float[] bars = [0.45f, 0.82f, 0.60f, 0.95f, 0.72f];
                        float bw = (rect.W - 24f) / bars.Length;
                        for (int i = 0; i < bars.Length; i++)
                        {
                            float h = (rect.H - 12f) * bars[i];
                            scene.Ops.Add(new Scene.Op
                            {
                                Kind = Scene.OpKind.Fill,
                                Rect = new Rect((rect.X + 4f + i * (bw + 4f)) * scale, (rect.Y + rect.H - 6f - h) * scale, bw * scale, h * scale),
                                Radii = new Vector4(4f * scale),
                                Color = new Color((byte)(64 + i * 24), (byte)(145 + i * 16), 250, 230),
                            });
                        }
                    }).Size(180f, 48f).Radius(10f).BindStyle(el => el.Background(theme.Get().Surface))
                ).Gap(14f).AlignItems(Align.Center),

                Divider(),

                Row(
                    Column(
                        Label("响应式微型计数器")
                            .FontSize(14.5f)
                            .FontWeight(FontWeight.SemiBold)
                            .BindStyle(el => el.Color(theme.Get().Text)),
                        Label("视图函数仅运行一次，点击仅通过脏矩形重绘数字区域")
                            .FontSize(12f)
                            .BindStyle(el => el.Color(theme.Get().TextMuted))
                    ).Gap(2f),
                    Spacer(),
                    Label(() => counter.Get().ToString())
                        .FontSize(32f)
                        .FontWeight(FontWeight.Bold)
                        .NoWrap()
                        .BindStyle(el => el.Color(theme.Get().Accent)),
                    Button("−", () => counter.Update(c => c - 1)).MinWidth(44f),
                    PrimaryButton("+", () => counter.Update(c => c + 1)).MinWidth(44f)
                ).Gap(12f).AlignItems(Align.Center)
            )
        ).Gap(14f).FlexGrow(1f);
    }

    private static Scene.Image BuildProceduralPngImage()
    {
        const int w = 64, h = 64;
        byte[] rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float nx = (x - 31.5f) / 28f;
                float ny = (y - 31.5f) / 28f;
                float d = MathF.Sqrt(nx * nx + ny * ny);
                int off = (y * w + x) * 4;
                rgba[off] = (byte)Math.Clamp((int)(70 + x * 2.5f), 0, 255);
                rgba[off + 1] = (byte)Math.Clamp((int)(120 + (64 - y) * 1.8f), 0, 255);
                rgba[off + 2] = 250;
                rgba[off + 3] = 255;
                if (d < 0.72f && d > 0.44f)
                {
                    rgba[off] = 255;
                    rgba[off + 1] = 255;
                    rgba[off + 2] = 255;
                }
            }
        }
        byte[] png = PngEncoder.EncodeRgba(w, h, rgba);
        return PngDecoder.Decode(png);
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
        img.SavePng(path);
    }

    private static ISurfaceRenderer? TryCreateGpuRenderer(ISurface surface)
    {
        if (OperatingSystem.IsMacOS())
        {
            try
            {
                return new MetalUiRenderer(MetalSurfaceRenderer.Create(surface));
            }
            catch (Exception ex) when (ex is MetalException or PlatformNotSupportedException)
            {
                return null;
            }
        }
        try
        {
            return new VulkanUiRenderer(VulkanSurfaceRenderer.Create(surface));
        }
        catch (Exception ex) when (ex is NoGpuException or VkException)
        {
            return null;
        }
    }
}

internal sealed class VulkanUiRenderer(VulkanSurfaceRenderer inner) : ISurfaceRenderer
{
    public string Name => $"Vulkan ({inner.DeviceName})";
    public void InvalidateSize() => inner.InvalidateSize();
    public bool Render(Scene.Scene scene) => inner.Render(scene);
    public void Dispose() => inner.Dispose();
}

internal sealed class MetalUiRenderer(MetalSurfaceRenderer inner) : ISurfaceRenderer
{
    public string Name => $"Metal ({inner.DeviceName})";
    public void InvalidateSize() => inner.InvalidateSize();
    public bool Render(Scene.Scene scene) => inner.Render(scene);
    public void Dispose() => inner.Dispose();
}
