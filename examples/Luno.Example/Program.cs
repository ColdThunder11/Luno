// Luno.Example — comprehensive yet clean showcase of Luno's desktop UI stack:
//   - Fine-grained Luno.Reactive signals, memos, Show, and keyed ForEach
//   - Retained Luno.Ui layout (Flexbox + ScrollView), focus/Tab traversal, cursors
//   - Chinese IME + caret + selection + Win32 Clipboard in TextInput (and password field)
//   - Core controls: Button, PrimaryButton, Checkbox, Switch, Slider, ProgressBar, Tabs, Badge, Card
//   - Dark & Light theme switching + Oklab gradients, continuous corners, soft shadows
//   - Vulkan hardware renderer by default with CPU (Luno.Raster) fallback (--cpu), NativeAOT ready
//
// Usage:
//   Luno.Example [--cpu] [--demo <dir>] [--exit-after <ms>] [--log <path>]

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Luno.Core;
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
        Signal<string> rendererName = Reactive.Reactive.NewSignal(forceCpu ? "CPU (Luno.Raster)" : "Vulkan");

        // Tab 0: Todo list + Chinese IME TextInput
        int nextId = 4;
        Signal<List<TodoItem>> todos = Reactive.Reactive.NewSignal(new List<TodoItem>
        {
            new(1, "完成 M1–M3：Vulkan 渲染管线、CPU 逐像素对齐与 DirectWrite 中英文混排", Reactive.Reactive.NewSignal(true)),
            new(2, "完成 M4：保留式 Luno.Ui 元素树、Flex 布局与细粒度信号绑定", Reactive.Reactive.NewSignal(true)),
            new(3, "体验 M5：中文输入法（IMM32）、剪贴板、焦点导航与滚动列表", Reactive.Reactive.NewSignal(false)),
        });
        _todos = todos;
        Signal<string> draft = Reactive.Reactive.NewSignal("");
        Signal<int> filter = Reactive.Reactive.NewSignal(0); // 0=全部, 1=未完成, 2=已完成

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
            var next = cur.Where(t => t.Id != id).ToList();
            todos.Set(next);
        }

        // Tab 1: Controls & Settings
        Signal<bool> autoSave = Reactive.Reactive.NewSignal(true);
        Signal<bool> notifications = Reactive.Reactive.NewSignal(false);
        Signal<float> volume = Reactive.Reactive.NewSignal(68f);
        Signal<string> secret = Reactive.Reactive.NewSignal("luno-native-aot");
        Signal<string> clipStatus = Reactive.Reactive.NewSignal("点击按钮测试系统剪贴板（Unicode 中英文）");

        // Tab 2: Graphics, Spring Animation & Counter
        Signal<int> counter = Reactive.Reactive.NewSignal(3);
        Signal<bool> springRight = Reactive.Reactive.NewSignal(false);

        ITextEngine textEngine = OperatingSystem.IsWindows() ? new DirectWriteEngine() : new StubTextEngine();
        Func<ISurface, ISurfaceRenderer?>? gpuFactory = forceCpu ? null : TryCreateVulkanRenderer;

        var host = new UiWindowHost(
            buildView: () => BuildAppView(
                theme, activeTab, rendererName,
                todos, filteredTodos, doneCount, draft, filter, AddTodo, RemoveTodo,
                autoSave, notifications, volume, secret, clipStatus,
                counter, springRight),
            textEngine: textEngine,
            themeSignal: theme,
            clipboard: App.Clipboard,
            gpuRendererFactory: gpuFactory,
            postToMain: App.Post);
        _host = host;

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
            Title = "Luno Example · 纯 C# 桌面 UI 框架示例",
            Width = 780,
            Height = 580,
            Center = true,
            Surface = true,
        }, host);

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

                // 2. Switch to Controls & Settings tab + Light theme snapshot
                activeTab.Set(1);
                SaveSnapshot(host.Tree, window.Surface!, Path.Combine(demoDir, "example-tab1-controls.png"));

                // 3. Switch to Graphics tab + Light theme snapshot
                activeTab.Set(2);
                theme.Set(Theme.Light);
                SaveSnapshot(host.Tree, window.Surface!, Path.Combine(demoDir, "example-tab2-light.png"));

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
        Signal<string> secret,
        Signal<string> clipStatus,
        Signal<int> counter,
        Signal<bool> springRight)
    {
        return Column(
            // Top bar
            Row(
                // Brand badge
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
                    Label("纯 C# .NET 10 NativeAOT · DirectWrite · Vulkan / CPU")
                        .FontSize(12f)
                        .NoWrap()
                        .BindStyle(el => el.Color(theme.Get().TextMuted))
                ).Gap(1f),

                Spacer(),

                Badge(() => rendererName.Get()),

                Button(
                    () => theme.Get().IsDark ? "☀ 浅色" : "☾ 深色",
                    () => theme.Update(t => t.IsDark ? Theme.Light : Theme.Dark))
                    .WithTag("theme-toggle")
            ).Gap(12f).AlignItems(Align.Center),

            // Navigation tabs
            Row(
                Tabs(activeTab, "任务清单 (IME)", "控件与设置", "图形与排版").WithTag("main-tabs"),
                Spacer(),
                Label("Tab 切焦点 · Enter 提交 · Ctrl+C/V 剪贴板")
                    .FontSize(12f)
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
                    () => BuildControlsTab(theme, autoSave, notifications, volume, secret, clipStatus))
                    .FlexGrow(1f),
                Show(
                    () => activeTab.Get() == 2,
                    () => BuildGraphicsTab(theme, counter, springRight))
                    .FlexGrow(1f)
            ).FlexGrow(1f)
        ).Padding(22f).Gap(16f);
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
            // Input bar
            Row(
                TextInput(draft, placeholder: "输入新任务（支持中文输入法、选区、Ctrl+C/V、回车添加）...", onSubmit: s => addTodo(s))
                    .FlexGrow(1f)
                    .WithTag("todo-input"),
                PrimaryButton("+ 添加", () => addTodo(null))
                    .BindDisabled(() => string.IsNullOrWhiteSpace(draft.Get()))
                    .WithTag("todo-add")
            ).Gap(10f),

            // Filter + Progress bar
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

            // Scrollable keyed list via ScrollView + ForEach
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
        Signal<string> secret,
        Signal<string> clipStatus)
    {
        return Card(
            Label("交互控件与系统剪贴板")
                .FontSize(16f)
                .FontWeight(FontWeight.SemiBold)
                .BindStyle(el => el.Color(theme.Get().Text)),

            Row(
                Switch(autoSave, "自动保存工作区"),
                Switch(notifications, "桌面完成提示")
            ).Gap(20f),

            Divider(),

            Column(
                Row(
                    Label("渲染缩放 / 音量滑块（支持拖拽与 ← → 方向键）")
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
                Label("密码输入框（禁用输入法候选窗与复制剪切）")
                    .FontSize(13.5f)
                    .BindStyle(el => el.Color(theme.Get().Text)),
                TextInput(secret, placeholder: "输入密码...", isPassword: true)
            ).Gap(8f),

            Divider(),

            Column(
                Row(
                    Button("写入中文到剪贴板", () =>
                    {
                        const string sample = "来自 Luno.Example 的中文剪贴板内容 · 2026";
                        App.Clipboard.WriteText(sample);
                        clipStatus.Set("已写入剪贴板：" + sample);
                    }),
                    Button("读取系统剪贴板", () =>
                    {
                        string got = App.Clipboard.ReadText();
                        clipStatus.Set(string.IsNullOrEmpty(got) ? "剪贴板为空" : "剪贴板内容：" + got);
                    })
                ).Gap(10f),
                Label(() => clipStatus.Get())
                    .FontSize(12.5f)
                    .BindStyle(el => el.Color(theme.Get().TextMuted))
            ).Gap(8f)
        ).FlexGrow(1f);
    }

    private static Element BuildGraphicsTab(Signal<Theme> theme, Signal<int> counter, Signal<bool> springRight)
    {
        return Column(
            // Oklab gradient showcase banner with smooth enter fade+slide
            Column(
                Label("Oklab 感知均匀渐变 · 连续曲率圆角 · 物理弹簧动画")
                    .FontSize(18f)
                    .FontWeight(FontWeight.Bold)
                    .Color(new Color(255, 255, 255, 255)),
                Label("同一份 Scene 显示列表同时驱动 Vulkan GPU 与 CPU 软光栅，动画静止后自动回到 0 重绘。")
                    .FontSize(13.5f)
                    .Color(new Color(235, 242, 255, 235))
            )
            .Padding(22f)
            .Gap(8f)
            .Radius(18f)
            .Gradient(new Color(38, 86, 208, 255), new Color(156, 56, 152, 255), 130f)
            .Shadow(0f, 12f, 30f, new Color(0, 0, 0, 120))
            .Enter(e => { e.Opacity = 0f; e.TranslateY = 10f; })
            .Transition(AnimationSpec.Smooth),

            // Interactive Spring Physics demo + mini counter
            Card(
                Row(
                    Column(
                        Label("阻尼弹簧动画（Spring.Bouncy）")
                            .FontSize(15f)
                            .FontWeight(FontWeight.SemiBold)
                            .BindStyle(el => el.Color(theme.Get().Text)),
                        Label("支持中途打断并保留动量，点击切换目标位置")
                            .FontSize(12.5f)
                            .BindStyle(el => el.Color(theme.Get().TextMuted))
                    ).Gap(2f),
                    Spacer(),
                    PrimaryButton("切换弹簧位置", () => springRight.Update(v => !v)).WithTag("spring-btn")
                ).Gap(12f).AlignItems(Align.Center),

                Row(
                    Row(Label("Spring").FontSize(13f).FontWeight(FontWeight.Bold).Color(new Color(255, 255, 255, 255)).NoWrap())
                        .Size(92f, 34f)
                        .Radius(17f)
                        .Justify(Justify.Center)
                        .AlignItems(Align.Center)
                        .Transition(AnimationSpec.Bouncy)
                        .BindStyle(el =>
                        {
                            Theme t = theme.Get();
                            bool right = springRight.Get();
                            el.Background(right ? t.Success : t.Accent)
                              .Translate(right ? 260f : 0f, 0f);
                        })
                )
                .Padding(6f)
                .Radius(22f)
                .BindStyle(el =>
                {
                    Theme t = theme.Get();
                    el.Background(t.Surface)
                      .Border(1f, t.BorderSubtle);
                }),

                Divider(),

                Row(
                    Column(
                        Label("响应式微型计数器")
                            .FontSize(14.5f)
                            .FontWeight(FontWeight.SemiBold)
                            .BindStyle(el => el.Color(theme.Get().Text)),
                        Label("视图函数仅运行一次，点击仅重绘数字节点")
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

    private static void ClickElement(UiTree tree, Element el)
    {
        float x = el.LayoutRect.X + el.LayoutRect.W * 0.5f;
        float y = el.LayoutRect.Y + el.LayoutRect.H * 0.5f;
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = x, Y = y });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = x, Y = y, Button = 0 });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = x, Y = y, Button = 0 });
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

    private static ISurfaceRenderer? TryCreateVulkanRenderer(ISurface surface)
    {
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
