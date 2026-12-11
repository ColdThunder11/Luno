// M3 verification spike: builds a single unified Scene (continuous rounded cards,
// Oklab linear gradients, crisp borders, soft shadows, an embedded procedural bitmap,
// and mixed Chinese + English DirectWrite typography) and renders it via Vulkan
// swapchain OR CPU RasterRenderer (--cpu), optionally saving the CPU frame to PNG.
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
using Luno.Text;
using Luno.Vulkan;
using Luno.Vulkan.Interop;
using Luno.Windows.Text;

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
    private readonly TextSystem _text = new(OperatingSystem.IsWindows() ? new DirectWriteEngine() : new StubTextEngine());

    private IWindow? _window;
    private VulkanSurfaceRenderer? _vulkan;
    private RasterImage? _cpuImage;
    private bool _vulkanInitTried;
    private bool _reported;
    private bool _savedPng;

    private float _cachedLayoutWidth;
    private TextLayout? _titleLayout;
    private TextLayout? _subtitleLayout;
    private TextLayout? _bodyLayout;
    private TextLayout? _pillLayout;
    private string _cachedStatusText = string.Empty;
    private TextLayout? _statusLayout;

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
        _text.Dispose();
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
        float scale = size.Scale > 0 ? (float)size.Scale : 1f;
        BuildScene(width, height, scale, (float)_clock.Elapsed.TotalSeconds);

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
            DemoPng.Save(savePng, snap);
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

    private void BuildScene(int width, int height, float scale, float t)
    {
        _scene.Reset(width, height, new Color(18, 22, 32, 255));
        _scene.Scale = scale;

        float margin = MathF.Min(width, height) * 0.07f;
        var card = new Rect(margin, margin, width - 2 * margin, height - 2 * margin);
        var cardRadii = new Vector4(28f * scale);

        // Soft drop shadow under main card.
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Shadow,
            Rect = new Rect(card.X, card.Y + 10f * scale, card.W, card.H),
            Radii = cardRadii,
            Blur = 32f * scale,
            Color = new Color(0, 0, 0, 145),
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
            Color = new Color(36, 62, 134, 255),
            Color2 = new Color(138, 52, 126, 255),
            Gradient = new Vector4(card.X, card.Y, card.X + card.W, card.Y + card.H),
        });

        // Embedded procedural bitmap clipped to a circle on the top-right of the card.
        float badgeSize = MathF.Min(42f * scale, card.H * 0.14f);
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Image,
            Rect = new Rect(card.X + card.W - badgeSize - 22f * scale, card.Y + 20f * scale, badgeSize, badgeSize),
            Radii = new Vector4(badgeSize * 0.5f),
            Image = _badgeImage,
            Src = new Rect(0, 0, _badgeImage.W, _badgeImage.H),
        });

        // Card header text (mixed Chinese + English).
        float padDip = 26f;
        float cardXDip = card.X / scale;
        float cardYDip = card.Y / scale;
        float cardWDip = card.W / scale;
        float headerMaxW = MathF.Max(120f, cardWDip - padDip * 2f - badgeSize / scale - 16f);

        // Inner panel positioned below header.
        float panelPadX = 24f * scale;
        float panelTop = card.Y + 86f * scale;
        float panelH = MathF.Max(120f * scale, card.Y + card.H - panelTop - 24f * scale);
        var panel = new Rect(card.X + panelPadX, panelTop, card.W - panelPadX * 2f, panelH);
        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = panel,
            Radii = new Vector4(18f * scale),
            Continuous = true,
            Color = new Color(18, 24, 38, 185),
            Border = new Vector4(MathF.Max(1f, 1.5f * scale)),
            BorderColor = new Color(255, 255, 255, 64),
        });

        float panelInnerWDip = MathF.Max(100f, panel.W / scale - 40f);
        EnsureTextLayouts(headerMaxW, panelInnerWDip);

        _text.Paint(_scene, _titleLayout!, cardXDip + padDip, cardYDip + 18f, scale, new Color(250, 252, 255, 255));
        _text.Paint(_scene, _subtitleLayout!, cardXDip + padDip, cardYDip + 52f, scale, new Color(215, 226, 248, 235));

        float panelXDip = panel.X / scale;
        float panelYDip = panel.Y / scale;
        _text.Paint(_scene, _bodyLayout!, panelXDip + 20f, panelYDip + 18f, scale, new Color(214, 224, 240, 255));

        string status = $"{app.RendererMode}  |  {width}x{height}px ({scale:0.##}x)  |  glyphs {_scene.Glyphs.Count}";
        if (status != _cachedStatusText)
        {
            _cachedStatusText = status;
            var mono = new TextStyle("monospace", 12.5f, FontWeight.Regular);
            _statusLayout = _text.Layout(status, in mono, maxWidth: panelInnerWDip, maxLines: 1, ellipsis: true);
        }
        _text.Paint(_scene, _statusLayout!, panelXDip + 20f, panelYDip + 78f, scale, new Color(132, 230, 184, 255));

        // Gliding golden pill with centered label near the bottom of the inner panel.
        float pillW = MathF.Min(132f * scale, panel.W * 0.36f);
        float pillH = MathF.Min(42f * scale, panel.H * 0.30f);
        float travel = MathF.Max(panel.W - pillW - 40f * scale, 0f);
        float phase = 0.5f - 0.5f * MathF.Cos(t * 2.4f);
        var pill = new Rect(panel.X + 20f * scale + phase * travel, panel.Y + panel.H - pillH - 18f * scale, pillW, pillH);
        var pillRadii = new Vector4(pillH * 0.5f);

        _scene.Ops.Add(new Op
        {
            Kind = OpKind.Shadow,
            Rect = new Rect(pill.X, pill.Y + 5f * scale, pill.W, pill.H),
            Radii = pillRadii,
            Blur = 18f * scale,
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
            Border = new Vector4(MathF.Max(1f, 1.5f * scale)),
            BorderColor = new Color(255, 242, 196, 230),
        });

        float pillLabelX = (pill.X + (pill.W - _pillLayout!.Width * scale) * 0.5f) / scale;
        float pillLabelY = (pill.Y + (pill.H - _pillLayout.Height * scale) * 0.5f) / scale;
        _text.Paint(_scene, _pillLayout, pillLabelX, pillLabelY, scale, new Color(28, 22, 14, 255));
    }

    private void EnsureTextLayouts(float headerMaxW, float panelInnerWDip)
    {
        if (_titleLayout is not null && MathF.Abs(_cachedLayoutWidth - panelInnerWDip) < 1f)
        {
            return;
        }
        _cachedLayoutWidth = panelInnerWDip;

        var titleStyle = new TextStyle("system-ui", 24f, FontWeight.SemiBold);
        _titleLayout = _text.Layout("Luno 桌面 UI 框架", in titleStyle, maxWidth: headerMaxW, maxLines: 1, ellipsis: true);

        string subtitle = "DirectWrite 中英文混排 · Vulkan & CPU 逐像素一致";
        var subStyle = new TextStyle("system-ui", 13.5f, FontWeight.Regular);
        var subSpans = new[]
        {
            new TextSpan(End: 11, Weight: FontWeight.SemiBold, Color: new Color(255, 220, 128, 255)),
            new TextSpan(End: subtitle.Length, Color: new Color(224, 234, 252, 240)),
        };
        _subtitleLayout = _text.Layout(subtitle, in subStyle, maxWidth: headerMaxW, maxLines: 1, ellipsis: true, spans: subSpans);

        const string bodyLead = "纯 C# .NET 10 NativeAOT";
        string body = bodyLead + " 零第三方绑定库：手写 Win32 / Vulkan / DirectWrite COM 引擎，支持字体回退、自动换行与光标命中测试。";
        var bodyStyle = new TextStyle("system-ui", 14f, FontWeight.Regular, LineHeight: 22f);
        var bodySpans = new[]
        {
            new TextSpan(End: bodyLead.Length, Weight: FontWeight.SemiBold, Color: new Color(138, 200, 255, 255)),
            new TextSpan(End: body.Length, Color: new Color(214, 224, 240, 255)),
        };
        _bodyLayout = _text.Layout(body, in bodyStyle, maxWidth: panelInnerWDip, spans: bodySpans);

        var pillStyle = new TextStyle("system-ui", 14f, FontWeight.Bold);
        _pillLayout = _text.Layout("Luno M3", in pillStyle);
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
