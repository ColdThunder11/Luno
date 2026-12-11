// M1 verification spike: renders animated rounded rectangles, Oklab gradients,
// borders, and soft drop shadows via the Vulkan swapchain + single persistent
// backing image (or falls back to CPU GDI with --cpu / when no GPU exists).
//
//   Luno.Spike [--exit-after <ms>] [--log <path>] [--cpu] [--resize-test]

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Luno.Core;
using Luno.Platform;
using Luno.Vulkan;
using Luno.Vulkan.Interop;

namespace Luno.Spike;

internal static class Program
{
    private static int Main(string[] args)
    {
        int exitAfter = -1;
        bool forceCpu = false;
        bool resizeTest = false;
        string log = Path.Combine(AppContext.BaseDirectory, "spike.log");
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--exit-after" && i + 1 < args.Length)
            {
                exitAfter = int.Parse(args[++i]);
            }
            else if (args[i] == "--log" && i + 1 < args.Length)
            {
                log = args[++i];
            }
            else if (args[i] == "--cpu")
            {
                forceCpu = true;
            }
            else if (args[i] == "--resize-test")
            {
                resizeTest = true;
            }
        }
        var report = new StringBuilder();
        int code;
        try
        {
            var app = new SpikeApp(report, exitAfter, forceCpu, resizeTest);
            App.Run(app, new AppOptions { Name = "Luno Spike" });
            report.AppendLine().AppendLine($"closed cleanly: {app.Frames} frames drawn ({app.RendererMode}), {app.Resizes} resizes");
            code = app.Frames > 0 ? 0 : 1;
        }
        catch (Exception e)
        {
            report.AppendLine().AppendLine("failed: " + e);
            code = 1;
        }
        File.WriteAllText(log, report.ToString());
        return code;
    }
}

internal sealed class SpikeApp(StringBuilder report, int exitAfter, bool forceCpu, bool resizeTest) : AppHandler
{
    internal int Frames { get; private set; }
    internal int Resizes { get; private set; }
    internal string RendererMode { get; set; } = "unknown";

    internal void FrameDrawn() => Frames++;
    internal void Resized() => Resizes++;

    public override void Ready()
    {
        report.Append("backend ").AppendLine(App.Backend.Name);
        report.Append("theme: ").AppendLine(App.Theme.IsDark ? "dark" : "light");
        report.Append("main thread: ").AppendLine(App.IsMainThread.ToString());
        report.AppendLine("Vulkan:").AppendLine(Indent(VulkanStatus.Describe()));
        report.AppendLine($"runtime: {RuntimeInformation.FrameworkDescription}, "
            + (RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT"));

        var window = new SpikeWindow(report, this, forceCpu);
        IWindow created = App.NewWindow(new WindowOptions
        {
            Title = "Luno spike",
            Width = 720,
            Height = 460,
            Center = true,
            Surface = true,
        }, window);
        window.Show(created);

        if (resizeTest)
        {
            _ = Task.Delay(180).ContinueWith(_ => App.Post(() =>
            {
                created.ContentSize = new DipSize(860, 520);
            }), TaskScheduler.Default);
            _ = Task.Delay(360).ContinueWith(_ => App.Post(() =>
            {
                created.ContentSize = new DipSize(640, 420);
            }), TaskScheduler.Default);
        }

        if (exitAfter >= 0)
        {
            _ = Task.Delay(exitAfter).ContinueWith(_ => App.Post(() =>
            {
                created.Close();
                App.Quit();
            }), TaskScheduler.Default);
        }
    }

    private static string Indent(string text) => "  " + text.Replace("\n", "\n  ", StringComparison.Ordinal).TrimEnd();
}

internal sealed class SpikeWindow(StringBuilder report, SpikeApp app, bool forceCpu) : WindowHandler
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly GpuInstance[] _instances = new GpuInstance[6];
    private IWindow? _window;
    private VulkanSurfaceRenderer? _vulkan;
    private bool _vulkanInitTried;
    private byte[]? _pixels;
    private bool _reported;

    internal void Show(IWindow window)
    {
        _window = window;
        DipSize size = window.ContentSize;
        report.AppendLine($"window content {size.Width}x{size.Height} DIP, resizable {window.IsResizable}");
        window.Show();
    }

    public override void Resized()
    {
        app.Resized();
        _vulkan?.InvalidateSize();
        report.AppendLine("resized");
    }

    public override void Focused() => report.AppendLine("focused");
    public override void Blurred() => report.AppendLine("blurred");

    public override void Closed()
    {
        _vulkan?.Dispose();
        _vulkan = null;
        report.AppendLine("window closed");
    }

    public override bool SurfaceEvent(SurfaceEvent e)
    {
        if (e.Kind == SurfaceEventKind.Resize)
        {
            _vulkan?.InvalidateSize();
            return false;
        }
        if (e.Kind != SurfaceEventKind.Frame)
        {
            return false;
        }
        if (_window?.Surface is not { } surface)
        {
            return false;
        }

        SurfaceSize size = surface.Size();
        int width = (int)Math.Round(size.Width * size.Scale);
        int height = (int)Math.Round(size.Height * size.Scale);
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        EnsureRenderer(surface);

        if (_vulkan is not null)
        {
            int count = BuildScene(width, height, (float)_clock.Elapsed.TotalSeconds);
            if (_vulkan.Render(width, height, new Color(18, 22, 32, 255), _instances.AsSpan(0, count)))
            {
                surface.MarkPresented();
                app.FrameDrawn();
            }
        }
        else
        {
            DrawCpuFallback(width, height);
            surface.PresentPixels(_pixels!, width * 4, width, height);
            app.FrameDrawn();
        }

        surface.RequestFrame();
        if (!_reported)
        {
            _reported = true;
            report.AppendLine($"renderer: {app.RendererMode}");
            report.AppendLine($"first frame: {width}x{height} pixels for {size.Width:0.##}x{size.Height:0.##} DIP, scale {size.Scale:0.##}; refresh rate {surface.RefreshRate()} Hz");
        }
        return false;
    }

    private void EnsureRenderer(ISurface surface)
    {
        if (_vulkanInitTried)
        {
            return;
        }
        _vulkanInitTried = true;
        if (forceCpu)
        {
            app.RendererMode = "cpu (forced)";
            return;
        }
        try
        {
            _vulkan = VulkanSurfaceRenderer.Create(surface);
            app.RendererMode = $"vulkan ({_vulkan.DeviceName})";
        }
        catch (Exception ex) when (ex is NoGpuException or VkException)
        {
            report.AppendLine("vulkan fallback to cpu: " + ex.Message);
            app.RendererMode = "cpu (fallback)";
        }
    }

    private int BuildScene(int width, int height, float t)
    {
        float margin = MathF.Min(width, height) * 0.08f;
        var card = new Rect(margin, margin, width - 2 * margin, height - 2 * margin);
        var cardRadii = new Vector4(28f);

        // 0: Soft shadow under main card.
        var cardShadow = new Rect(card.X, card.Y + 12f, card.W, card.H);
        _instances[0] = GpuInstance.DropShadow(cardShadow, cardRadii, 18f, new Color(0, 0, 0, 140), card, cardRadii, continuousCorners: true);

        // 1: Oklab gradient rounded card with continuous corners.
        _instances[1] = GpuInstance.LinearGradient(
            card,
            cardRadii,
            new Color(38, 66, 138, 255),
            new Color(142, 54, 128, 255),
            new Vector2(card.X, card.Y),
            new Vector2(card.X + card.W, card.Y + card.H),
            oklab: true,
            continuousCorners: true);

        // 2: Subtle glass-like inner panel with crisp border.
        float panelW = card.W * 0.82f;
        float panelH = card.H * 0.56f;
        var panel = new Rect(card.X + (card.W - panelW) * 0.5f, card.Y + (card.H - panelH) * 0.5f, panelW, panelH);
        _instances[2] = GpuInstance.Fill(
            panel,
            new Vector4(18f),
            new Color(20, 26, 40, 165),
            borderWidth: 2f,
            borderColor: new Color(255, 255, 255, 70),
            continuousCorners: true);

        // 3 & 4: Animated glowing pill gliding horizontally inside the panel.
        float pillW = MathF.Min(120f, panel.W * 0.35f);
        float pillH = MathF.Min(54f, panel.H * 0.45f);
        float travel = MathF.Max(panel.W - pillW - 32f, 0f);
        float phase = 0.5f - 0.5f * MathF.Cos(t * 2.4f);
        var pill = new Rect(panel.X + 16f + phase * travel, panel.Y + (panel.H - pillH) * 0.5f, pillW, pillH);
        var pillRadii = new Vector4(pillH * 0.5f);

        _instances[3] = GpuInstance.DropShadow(
            new Rect(pill.X, pill.Y + 6f, pill.W, pill.H),
            pillRadii,
            10f,
            new Color(255, 180, 64, 120),
            pill,
            pillRadii);

        _instances[4] = GpuInstance.Fill(
            pill,
            pillRadii,
            new Color(255, 196, 72, 255),
            borderWidth: 2f,
            borderColor: new Color(255, 240, 190, 220));

        return 5;
    }

    private void DrawCpuFallback(int width, int height)
    {
        if (_pixels is null || _pixels.Length < width * height * 4)
        {
            _pixels = new byte[width * height * 4];
        }
        for (int y = 0; y < height; y++)
        {
            int row = y * width * 4;
            byte green = (byte)(y * 255 / height);
            for (int x = 0; x < width; x++)
            {
                int i = row + x * 4;
                _pixels[i] = (byte)(x * 255 / width);
                _pixels[i + 1] = green;
                _pixels[i + 2] = 160;
                _pixels[i + 3] = 255;
            }
        }
    }
}
