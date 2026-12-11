// M4 interactive Counter example built on Luno.Ui + Luno.Reactive + Luno.Text + Vulkan/CPU.
// Demonstrates:
//   - View function runs once; signals drive fine-grained layout & paint updates.
//   - Flex layout, Card, Buttons (primary/secondary/disabled), Checkbox, Badge, Ui.Show.
//   - Dark / Light theme switching at runtime.
//   - Pluggable Vulkan renderer (default) with CPU fallback (--cpu), NativeAOT compatible.
//
// Usage:
//   Luno.Counter [--cpu] [--demo-clicks] [--save-png <path>] [--exit-after <ms>] [--log <path>]

using System;
using System.IO;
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

namespace Luno.Counter;

internal static class Program
{
    private static int Main(string[] args)
    {
        bool forceCpu = false;
        bool demoClicks = false;
        int exitAfter = -1;
        string? savePng = null;
        string? logPath = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--cpu") forceCpu = true;
            else if (args[i] == "--demo-clicks") demoClicks = true;
            else if (args[i] == "--exit-after" && i + 1 < args.Length) exitAfter = int.Parse(args[++i]);
            else if (args[i] == "--save-png" && i + 1 < args.Length) savePng = args[++i];
            else if (args[i] == "--log" && i + 1 < args.Length) logPath = args[++i];
        }

        var report = new StringBuilder();
        int exitCode = 0;
        try
        {
            var app = new CounterApp(report, forceCpu, demoClicks, savePng, exitAfter);
            App.Run(app, new AppOptions { Name = "Luno Counter" });
            report.AppendLine($"closed cleanly: {app.FramesDrawn} frames, final count={app.FinalCount}, clicks={app.TotalClicks}, renderer={app.RendererName}");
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

internal sealed class CounterApp(StringBuilder report, bool forceCpu, bool demoClicks, string? savePng, int exitAfter) : AppHandler
{
    private UiWindowHost? _host;
    private Signal<int>? _count;
    private Signal<int>? _clicks;

    public int FramesDrawn => _host?.FramesDrawn ?? 0;
    public int FinalCount => _count?.Peek() ?? 0;
    public int TotalClicks => _clicks?.Peek() ?? 0;
    public string RendererName => _host?.RendererName ?? "none";

    public override void Ready()
    {
        report.AppendLine($"backend: {App.Backend.Name}");
        report.AppendLine($"runtime: {RuntimeInformation.FrameworkDescription}, {(RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT")}");

        Signal<Theme> theme = Reactive.Reactive.NewSignal(Theme.Dark);
        Signal<int> count = Reactive.Reactive.NewSignal(0);
        Signal<int> clicks = Reactive.Reactive.NewSignal(0);
        Signal<bool> doubleStep = Reactive.Reactive.NewSignal(false);
        Signal<string> rendererLabel = Reactive.Reactive.NewSignal(forceCpu ? "CPU (Luno.Raster)" : "Vulkan");
        Memo<int> step = Reactive.Reactive.NewMemo(() => doubleStep.Get() ? 2 : 1);
        _count = count;
        _clicks = clicks;

        ITextEngine textEngine = OperatingSystem.IsWindows() ? new DirectWriteEngine() : new StubTextEngine();
        Func<ISurface, ISurfaceRenderer?>? gpuFactory = forceCpu ? null : TryCreateVulkanRenderer;

        var host = new UiWindowHost(
            buildView: () => BuildCounterView(theme, count, clicks, doubleStep, step, rendererLabel),
            textEngine: textEngine,
            themeSignal: theme,
            clipboard: App.Clipboard,
            gpuRendererFactory: gpuFactory,
            postToMain: App.Post,
            savePngPath: demoClicks ? null : savePng);
        _host = host;

        bool updatedRendererLabel = false;
        host.FramePresented += () =>
        {
            if (!updatedRendererLabel)
            {
                updatedRendererLabel = true;
                string name = host.RendererName;
                if (rendererLabel.Peek() != name)
                {
                    rendererLabel.Set(name);
                }
            }
        };

        IWindow window = App.NewWindow(new WindowOptions
        {
            Title = "Luno Counter · 响应式计数器",
            Width = 540,
            Height = 460,
            Center = true,
            Surface = true,
        }, host);

        host.Attach(window);

        if (demoClicks)
        {
            _ = Task.Delay(250).ContinueWith(_ => App.Post(() =>
            {
                SimulateClick(host.Tree, "inc");
                SimulateClick(host.Tree, "inc");
                SimulateClick(host.Tree, "inc");
                SimulateClick(host.Tree, "double-step");
                SimulateClick(host.Tree, "inc");
                SimulateClick(host.Tree, "inc");
                // count should now be 1+1+1+2+2 = 7, milestone banner visible!
                report.AppendLine($"demo-clicks applied: count={count.Peek()}, clicks={clicks.Peek()}, milestoneMounted={host.Tree.FindByTag("milestone") is not null}");
                if (savePng is not null)
                {
                    SurfaceSize sz = window.Surface!.Size();
                    float sc = sz.Scale > 0 ? (float)sz.Scale : 1f;
                    var scene = new Scene.Scene();
                    host.Tree.Paint(scene, (float)sz.Width, (float)sz.Height, sc);
                    var img = new RasterImage(scene.Width, scene.Height);
                    new RasterRenderer().Render(img, scene);
                    img.SavePng(savePng);
                    report.AppendLine($"saved demo png: {savePng}");
                }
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

    private static Element BuildCounterView(
        Signal<Theme> theme,
        Signal<int> count,
        Signal<int> clicks,
        Signal<bool> doubleStep,
        Memo<int> step,
        Signal<string> rendererLabel)
    {
        return Column(
            Card(
                // Header row
                Row(
                    Column(
                        Label("Luno 计数器")
                            .FontSize(22f)
                            .FontWeight(FontWeight.Bold)
                            .BindStyle(el => el.Color(theme.Get().Text)),
                        Label("Luno.Ui · 细粒度信号驱动，视图只构建一次")
                            .FontSize(12.5f)
                            .BindStyle(el => el.Color(theme.Get().TextMuted))
                    ).Gap(2f),
                    Spacer(),
                    Button(
                        () => theme.Get().IsDark ? "浅色主题" : "深色主题",
                        () => theme.Update(t => t.IsDark ? Theme.Light : Theme.Dark))
                        .WithTag("theme-btn")
                ).Gap(12f),

                Divider(),

                // Big reactive counter display
                Column(
                    Row(
                        Label(() => count.Get().ToString())
                            .FontSize(56f)
                            .FontWeight(FontWeight.Bold)
                            .NoWrap()
                            .WithTag("count-text")
                            .BindStyle(el =>
                            {
                                Theme t = theme.Get();
                                el.Color(count.Get() >= 5 ? t.Success : t.Text);
                            }),
                        Badge(() => count.Get() % 2 == 0 ? "偶数" : "奇数")
                    ).Gap(14f).Justify(Justify.Center).AlignItems(Align.Center),

                    Label(() => $"当前步长 +{step.Get()}  ·  累计操作 {clicks.Get()} 次")
                        .FontSize(13.5f)
                        .TextAlign(TextAlign.Center)
                        .BindStyle(el => el.Color(theme.Get().TextMuted))
                ).AlignItems(Align.Center).Padding(12f, 0f).Gap(6f),

                // Primary interactive controls
                Row(
                    Button("− 减少", () =>
                    {
                        count.Update(c => Math.Max(0, c - step.Peek()));
                        clicks.Update(n => n + 1);
                    }).MinWidth(96f).BindDisabled(() => count.Get() <= 0).WithTag("dec"),

                    PrimaryButton("+ 增加", () =>
                    {
                        count.Update(c => c + step.Peek());
                        clicks.Update(n => n + 1);
                    }).MinWidth(116f).WithTag("inc"),

                    Button("重置", () =>
                    {
                        count.Set(0);
                        clicks.Update(n => n + 1);
                    }).MinWidth(80f).BindDisabled(() => count.Get() == 0).WithTag("reset")
                ).Gap(12f).Justify(Justify.Center),

                // Checkbox + renderer badge
                Row(
                    Checkbox(doubleStep, "步长 ×2").WithTag("double-step"),
                    Spacer(),
                    Badge(() => rendererLabel.Get())
                ).Gap(10f).AlignItems(Align.Center),

                // Dynamic reactive branch via Views.Show
                Show(
                    () => count.Get() >= 5,
                    () => Row(
                        Label(() => $"已达到里程碑：计数 {count.Get()} ≥ 5（Views.Show 动态挂载）")
                            .FontSize(13f)
                            .FontWeight(FontWeight.Medium)
                    )
                    .Padding(10f, 14f)
                    .Radius(10f)
                    .WithTag("milestone")
                    .BindStyle(el =>
                    {
                        Theme t = theme.Get();
                        el.Background(new Color(t.Success.R, t.Success.G, t.Success.B, 34))
                          .Border(1f, new Color(t.Success.R, t.Success.G, t.Success.B, 110))
                          .Color(t.Success);
                    }))
            ).Width(472f)
        )
        .Padding(24f)
        .Justify(Justify.Center)
        .AlignItems(Align.Center);
    }

    private static void SimulateClick(UiTree tree, string tag)
    {
        Element? el = tree.FindByTag(tag);
        if (el is null) return;
        float x = el.LayoutRect.X + el.LayoutRect.W * 0.5f;
        float y = el.LayoutRect.Y + el.LayoutRect.H * 0.5f;
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = x, Y = y });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = x, Y = y, Button = 0 });
        tree.DispatchEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = x, Y = y, Button = 0 });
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

/// <summary>Thin adapter bridging <see cref="VulkanSurfaceRenderer"/> to <see cref="ISurfaceRenderer"/>.</summary>
internal sealed class VulkanUiRenderer(VulkanSurfaceRenderer inner) : ISurfaceRenderer
{
    public string Name => $"Vulkan ({inner.DeviceName})";
    public void InvalidateSize() => inner.InvalidateSize();
    public bool Render(Scene.Scene scene) => inner.Render(scene);
    public void Dispose() => inner.Dispose();
}
