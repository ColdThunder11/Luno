// M2 verification spike: builds a single unified Scene (continuous rounded cards,
// Oklab linear & multi-stop radial gradients, crisp borders, soft shadows, and an
// embedded procedural bitmap) and renders it via Vulkan swapchain OR CPU RasterRenderer
// (--cpu), optionally saving the CPU frame to PNG (--save-png <path>).
//
//   Luno.Spike [--exit-after <ms>] [--log <path>] [--cpu] [--resize-test] [--save-png <path>]

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Luno.Core;
using Luno.Platform;
using Luno.Raster;
using Luno.Scene;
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
        string? savePng = null;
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
            else if (args[i] == "--save-png" && i + 1 < args.Length)
            {
                savePng = args[++i];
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
            var app = new SpikeApp(report, exitAfter, forceCpu, resizeTest, savePng);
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

internal sealed class SpikeApp(StringBuilder report, int exitAfter, bool forceCpu, bool resizeTest, string? savePng) : AppHandler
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

        var window = new SpikeWindow(report, this, forceCpu, savePng);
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

internal sealed class SpikeWindow(StringBuilder report, SpikeApp app, bool forceCpu, string? savePng) : WindowHandler
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Scene.Scene _scene = new();
    private readonly RasterRenderer _raster = new();
    private readonly Image _badgeImage = MakeBadgeImage();

    private IWindow? _window;
    private VulkanSurfaceRenderer? _vulkan;
    private RasterImage? _cpuImage;
    private bool _vulkanInitTried;
    private bool _reported;
    private bool _savedPng;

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
        BuildScene(width, height, (float)_clock.Elapsed.TotalSeconds);

        if (_vulkan is not null)
        {
            if (_vulkan.Render(_scene))
            {
                surface.MarkPresented();
                app.FrameDrawn();
            }
        }
        else
        {
            _cpuImage ??= new RasterImage(width, height);
            _raster.Render(_cpuImage, _scene);
            surface.PresentPixels(_cpuImage.Pixels, _cpuImage.Stride, _cpuImage.Width, _cpuImage.Height);
            app.FrameDrawn();
        }

        if (savePng is not null && !_savedPng)
        {
            _savedPng = true;
            RasterImage snap = _cpuImage ?? new RasterImage(width, height);
            if (_cpuImage is null)
            {
                _raster.Render(snap, _scene);
            }
            snap.SavePng(savePng);
            report.AppendLine($"saved cpu png: {savePng}");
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
            app.RendererMode = "cpu (Luno.Raster)";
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

    private void BuildScene(int width, int height, float t)
    {
        _scene.Reset(width, height, new Color(18, 22, 32, 255));

        float margin = MathF.Min(width, height) * 0.08f;
        var card = new Rect(margin, margin, width - 2 * margin, height - 2 * margin);
        var cardRadii = new Vector4(28f);

        // Soft drop shadow under main card.
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Shadow,
            Rect = new Rect(card.X, card.Y + 12f, card.W, card.H),
            Radii = cardRadii,
            Blur = 36f,
            Color = new Color(0, 0, 0, 140),
            Cast = card,
            CastRadii = cardRadii,
            Continuous = true,
        });

        // Oklab linear gradient rounded card.
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = card,
            Radii = cardRadii,
            Continuous = true,
            Paint = Paint.Oklab,
            Color = new Color(38, 66, 138, 255),
            Color2 = new Color(142, 54, 128, 255),
            Gradient = new Vector4(card.X, card.Y, card.X + card.W, card.Y + card.H),
        });

        // Inner panel with crisp antialiased border.
        float panelW = card.W * 0.82f;
        float panelH = card.H * 0.56f;
        var panel = new Rect(card.X + (card.W - panelW) * 0.5f, card.Y + (card.H - panelH) * 0.5f, panelW, panelH);
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = panel,
            Radii = new Vector4(18f),
            Continuous = true,
            Color = new Color(20, 26, 40, 165),
            Border = new Vector4(2f),
            BorderColor = new Color(255, 255, 255, 70),
        });

        // Embedded procedural bitmap clipped to a circle on the top-right of the card.
        float badgeSize = MathF.Min(44f, card.H * 0.14f);
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Image,
            Rect = new Rect(card.X + card.W - badgeSize - 18f, card.Y + 18f, badgeSize, badgeSize),
            Radii = new Vector4(badgeSize * 0.5f),
            Image = _badgeImage,
            Src = new Rect(0, 0, _badgeImage.W, _badgeImage.H),
        });

        // Gliding golden pill with soft glow shadow.
        float pillW = MathF.Min(120f, panel.W * 0.35f);
        float pillH = MathF.Min(54f, panel.H * 0.45f);
        float travel = MathF.Max(panel.W - pillW - 32f, 0f);
        float phase = 0.5f - 0.5f * MathF.Cos(t * 2.4f);
        var pill = new Rect(panel.X + 16f + phase * travel, panel.Y + (panel.H - pillH) * 0.5f, pillW, pillH);
        var pillRadii = new Vector4(pillH * 0.5f);

        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Shadow,
            Rect = new Rect(pill.X, pill.Y + 6f, pill.W, pill.H),
            Radii = pillRadii,
            Blur = 20f,
            Color = new Color(255, 180, 64, 120),
            Cast = pill,
            CastRadii = pillRadii,
        });
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = pill,
            Radii = pillRadii,
            Color = new Color(255, 196, 72, 255),
            Border = new Vector4(2f),
            BorderColor = new Color(255, 240, 190, 220),
        });
    }

    private static Image MakeBadgeImage()
    {
        const int sz = 32;
        byte[] pix = new byte[sz * sz * 4];
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                int i = (y * sz + x) * 4;
                pix[i] = (byte)(60 + x * 6);
                pix[i + 1] = (byte)(210 - y * 4);
                pix[i + 2] = (byte)(180 + (x + y) % 60);
                pix[i + 3] = 255;
            }
        }
        return Scene.Scene.NewImageRGBA(sz, sz, pix);
    }
}
