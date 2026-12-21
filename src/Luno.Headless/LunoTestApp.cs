// High-level, test-framework-agnostic headless E2E driver for Luno applications.
// Runs 100% offscreen on Windows, Linux (no X11/Xvfb), and macOS with deterministic
// input dispatch, clock stepping, layout auditing, and PNG visual snapshot comparison.

using System;
using System.Collections.Generic;
using System.IO;
using Luno.Core;
using Luno.Platform;
using Luno.Raster;
using Luno.Reactive;
using Luno.Text;
using Luno.Ui;

namespace Luno.Headless;

/// <summary>
/// Launches and drives a Luno UI view or complete <see cref="AppBuilder"/> application
/// completely offscreen for deterministic E2E testing.
/// </summary>
public sealed class LunoTestApp : IDisposable
{
    private readonly IDisposable _backendScope;
    private readonly RasterRenderer _snapshotRaster = new();
    private readonly Scene.Scene _snapshotScene = new();
    private bool _disposed;

    private LunoTestApp(HeadlessBackend backend, IDisposable backendScope, LunoWindow window, HeadlessWindow native)
    {
        Backend = backend;
        _backendScope = backendScope;
        LunoWindow = window;
        Window = native;
        Surface = native.HeadlessSurface ?? throw new InvalidOperationException("Headless window has no surface.");
        Host = window.Host;
        Tree = window.Tree;
    }

    public HeadlessBackend Backend { get; }
    public LunoWindow LunoWindow { get; }
    public HeadlessWindow Window { get; }
    public HeadlessSurface Surface { get; }
    public UiWindowHost Host { get; }
    public UiTree Tree { get; }

    public MemoryClipboard Clipboard => Backend.ClipboardController;
    public HeadlessFileDialogs FileDialogs => Backend.FileDialogsController;
    public HeadlessNotifications Notifications => Backend.NotificationsController;
    public int FramesDrawn => Host.FramesDrawn;
    public float ViewportWidth => Tree.ViewportWidth;
    public float ViewportHeight => Tree.ViewportHeight;
    public float Scale => (float)Surface.Size().Scale;

    /// <summary>Launches a standalone view factory offscreen with a full <see cref="UiWindowHost"/> and <see cref="HeadlessBackend"/>.</summary>
    public static LunoTestApp Launch(Func<Element> buildView, HeadlessOptions? options = null) =>
        Launch(_ => buildView(), options);

    /// <summary>Launches a window-aware view factory offscreen.</summary>
    public static LunoTestApp Launch(Func<LunoWindow, Element> buildView, HeadlessOptions? options = null)
    {
        options ??= new HeadlessOptions();
        return LaunchApp(app =>
        {
            if (options.InitialTheme is { } t) app.Theme(t);
            app.Window(options.Title, options.Width, options.Height, w =>
            {
                w.UseCpu(true);
                if (options.AutoMinSize is { } ams) w.AutoMinSize(ams);
                w.Content(buildView);
            });
        }, options);
    }

    /// <summary>
    /// Launches a full <see cref="AppBuilder"/> application (including <c>OnReady</c>, <c>Theme</c>,
    /// <c>ContextMenu</c>, <c>FilesDropped</c>, <c>Tray</c>, and <c>AutoMinSize</c>) completely offscreen.
    /// </summary>
    public static LunoTestApp LaunchApp(Action<AppBuilder> configure, HeadlessOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(configure);
        options ??= new HeadlessOptions();

        bool dark = options.InitialTheme?.IsDark ?? true;
        var backend = new HeadlessBackend(defaultScale: options.Scale, darkTheme: dark, nonBlockingRun: true);
        IDisposable scope = App.UseBackend(backend);
        Func<ITextEngine>? prevTextOverride = LunoApp.TextEngineFactoryOverride;
        try
        {
            if (options.TextMode == HeadlessTextMode.Deterministic)
            {
                LunoApp.TextEngineFactoryOverride = static () => new StubTextEngine();
            }

            var builder = new AppBuilder();
            configure(builder);

            App.Run(new HeadlessAppHandler(builder), builder.Options);
            backend.Pump();

            if (builder.CreatedWindows.Count == 0 || backend.Windows.Count == 0)
            {
                throw new InvalidOperationException("AppBuilder created no windows.");
            }

            LunoWindow win = builder.CreatedWindows[0];
            HeadlessWindow native = backend.Windows[0];
            var session = new LunoTestApp(backend, scope, win, native);
            session.Pump();
            return session;
        }
        catch
        {
            scope.Dispose();
            backend.Dispose();
            throw;
        }
        finally
        {
            LunoApp.TextEngineFactoryOverride = prevTextOverride;
        }
    }

    /// <summary>Launches a standalone <see cref="UiTree"/> directly with full control over <see cref="HeadlessTextMode"/> (Deterministic vs Native).</summary>
    public static LunoTestApp LaunchView(Func<Element> buildView, HeadlessOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(buildView);
        options ??= new HeadlessOptions();

        Theme theme = options.InitialTheme ?? Theme.Dark;
        var backend = new HeadlessBackend(defaultScale: options.Scale, darkTheme: theme.IsDark, nonBlockingRun: true);
        IDisposable scope = App.UseBackend(backend);
        try
        {
            ITextEngine textEngine = options.TextMode == HeadlessTextMode.Native
                ? LunoApp.CreateDefaultTextEngine()
                : new StubTextEngine();

            Signal<Theme> themeSig = Reactive.Reactive.NewSignal(theme);
            var lunoWin = new LunoWindow(themeSig);
            var host = new UiWindowHost(
                () => Views.Provide(lunoWin, buildView),
                s => RasterSurfaceRenderer.Create(s),
                textEngine: textEngine,
                initialTheme: theme,
                themeSignal: themeSig,
                clipboard: backend.Clipboard,
                postToMain: backend.Post);
            if (options.AutoMinSize is { } ams) host.AutoMinSize = ams;

            var winOpts = new WindowOptions
            {
                Title = options.Title,
                Width = options.Width,
                Height = options.Height,
                Surface = true,
            };
            var native = (HeadlessWindow)backend.NewWindow(winOpts, host);
            lunoWin.Bind(host, native);
            host.Attach(native);

            var session = new LunoTestApp(backend, scope, lunoWin, native);
            session.Pump();
            return session;
        }
        catch
        {
            scope.Dispose();
            backend.Dispose();
            throw;
        }
    }

    // ---- Deterministic pumping & environment control ----

    /// <summary>Drains all posted main-thread actions and renders all pending frames.</summary>
    public LunoTestApp Pump(int maxPasses = 24)
    {
        Backend.Pump(maxPasses);
        return this;
    }

    /// <summary>Deterministically advances the UI animation/timer clock by <paramref name="seconds"/> and pumps frames.</summary>
    public LunoTestApp AdvanceTime(double seconds, int steps = 1)
    {
        int n = Math.Max(1, steps);
        double dt = seconds / n;
        for (int i = 0; i < n; i++)
        {
            Tree.AdvanceTime(dt);
            Surface.RequestFrame();
            Backend.Pump();
        }
        return this;
    }

    /// <summary>Resizes the headless window (and optionally DPI scale) and pumps layout/paint frames.</summary>
    public LunoTestApp Resize(int widthDip, int heightDip, float? scale = null)
    {
        Window.ResizeTo(widthDip, heightDip, scale);
        Backend.Pump();
        return this;
    }

    /// <summary>Switches the active UI theme and pumps.</summary>
    public LunoTestApp SetTheme(Theme theme)
    {
        LunoWindow.Theme.Set(theme);
        Backend.Pump();
        return this;
    }

    /// <summary>Switches the simulated OS dark/light theme and pumps.</summary>
    public LunoTestApp SetSystemTheme(bool isDark)
    {
        Backend.SetSystemTheme(isDark);
        return this;
    }

    // ---- Element queries ----

    public Element? Find(string tag) => Tree.FindByTag(tag);

    public Element Require(string tag) =>
        Find(tag) ?? throw new HeadlessAssertionException($"Element with tag '{tag}' was not found.");

    public Element? FindByText(string text, bool exact = false)
    {
        Element? found = FindByTextRecursive(Tree.OverlayRoot, text, exact);
        return found ?? FindByTextRecursive(Tree.Root, text, exact);
    }

    public List<Element> FindAll(Func<Element, bool> predicate)
    {
        var list = new List<Element>();
        CollectRecursive(Tree.Root, predicate, list);
        CollectRecursive(Tree.OverlayRoot, predicate, list);
        return list;
    }

    // ---- Realistic input simulation ----

    public LunoTestApp Click(string tag, int clicks = 1) => Click(Require(tag), clicks);

    public LunoTestApp Click(Element target, int clicks = 1)
    {
        Rect r = target.LayoutRect;
        return ClickAt(r.X + r.W * 0.5f, r.Y + r.H * 0.5f, button: 0, clicks: clicks);
    }

    public LunoTestApp ClickText(string text, bool exact = false)
    {
        Element el = FindByText(text, exact)
            ?? throw new HeadlessAssertionException($"No visible element containing text '{text}' was found.");
        return Click(el);
    }

    public LunoTestApp RightClick(string tag)
    {
        Rect r = Require(tag).LayoutRect;
        return ClickAt(r.X + r.W * 0.5f, r.Y + r.H * 0.5f, button: 1, clicks: 1);
    }

    public LunoTestApp ClickAt(float xDip, float yDip, int button = 0, int clicks = 1)
    {
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = xDip, Y = yDip });
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerDown, X = xDip, Y = yDip, Button = button, Clicks = clicks });
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerUp, X = xDip, Y = yDip, Button = button, Clicks = clicks });
        Backend.Pump();
        return this;
    }

    public LunoTestApp Hover(string tag)
    {
        Rect r = Require(tag).LayoutRect;
        return HoverAt(r.X + r.W * 0.5f, r.Y + r.H * 0.5f);
    }

    public LunoTestApp HoverAt(float xDip, float yDip)
    {
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = xDip, Y = yDip });
        Backend.Pump();
        return this;
    }

    public LunoTestApp Focus(string tag) => Focus(Require(tag));

    public LunoTestApp Focus(Element target)
    {
        Tree.Focus(target);
        Backend.Pump();
        return this;
    }

    public LunoTestApp TypeText(string text)
    {
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = text });
        Backend.Pump();
        return this;
    }

    /// <summary>Simulates a full CJK IME composition sequence (preedit -> commit -> clear preedit).</summary>
    public LunoTestApp ComposeIme(string preedit, string committed)
    {
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = preedit, Caret = preedit.Length });
        Backend.Pump();
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextInput, Text = committed });
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.TextComposition, Text = string.Empty, Caret = 0 });
        Backend.Pump();
        return this;
    }

    public LunoTestApp PressKey(Key key, Modifiers mods = Modifiers.None)
    {
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyPressed, Key = key, Mods = mods });
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.KeyReleased, Key = key, Mods = mods });
        Backend.Pump();
        return this;
    }

    public LunoTestApp Scroll(string tag, float deltaY, float deltaX = 0f)
    {
        Rect r = Require(tag).LayoutRect;
        return ScrollAt(r.X + r.W * 0.5f, r.Y + r.H * 0.5f, deltaY, deltaX);
    }

    public LunoTestApp ScrollAt(float xDip, float yDip, float deltaY, float deltaX = 0f)
    {
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerMove, X = xDip, Y = yDip });
        Surface.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.PointerScroll, X = xDip, Y = yDip, DX = deltaX, DY = deltaY });
        Backend.Pump();
        return this;
    }

    public LunoTestApp DropFiles(string[] paths, float xDip = 0f, float yDip = 0f)
    {
        Window.DropFiles(paths, xDip, yDip);
        Backend.Pump();
        return this;
    }

    // ---- Assertions & layout audit ----

    public LunoTestApp AssertVisible(string tag)
    {
        Element el = Require(tag);
        if (!el.IsVisible || el.LayoutRect.W <= 0f || el.LayoutRect.H <= 0f)
            throw new HeadlessAssertionException($"Expected element '{tag}' to be visible with positive size, got visible={el.IsVisible}, rect={el.LayoutRect}.");
        return this;
    }

    public LunoTestApp AssertHidden(string tag)
    {
        Element? el = Find(tag);
        if (el is not null && el.IsVisible && el.LayoutRect.W > 0f && el.LayoutRect.H > 0f)
            throw new HeadlessAssertionException($"Expected element '{tag}' to be hidden or absent, but it is visible at {el.LayoutRect}.");
        return this;
    }

    public LunoTestApp AssertText(string tag, string expected)
    {
        Element el = Require(tag);
        string actual = CollectText(el);
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
            throw new HeadlessAssertionException($"Element '{tag}' text mismatch: expected '{expected}', got '{actual}'.");
        return this;
    }

    public LunoTestApp AssertContainsText(string expectedSubstring)
    {
        if (FindByText(expectedSubstring, exact: false) is null)
            throw new HeadlessAssertionException($"Expected UI tree to contain text '{expectedSubstring}', but none matched.");
        return this;
    }

    public LayoutAuditReport AuditLayout(LayoutAuditOptions? options = null)
    {
        Backend.Pump();
        return LayoutAuditor.Audit(Tree, Scale, options);
    }

    public LunoTestApp AssertNoLayoutIssues(LayoutAuditOptions? options = null, string? failureScreenshotPath = null)
    {
        LayoutAuditReport report = AuditLayout(options);
        if (!report.IsClean)
        {
            if (!string.IsNullOrEmpty(failureScreenshotPath))
            {
                SaveScreenshot(failureScreenshotPath, annotateIssues: true, auditOptions: options);
            }
            throw new HeadlessAssertionException(report.ToSummary());
        }
        return this;
    }

    /// <summary>
    /// Sweeps the UI across multiple viewport sizes, verifying zero layout issues at every breakpoint,
    /// and restores the original viewport size afterwards.
    /// </summary>
    public LunoTestApp AssertLayoutCleanAcross(
        ReadOnlySpan<DipSize> viewports,
        LayoutAuditOptions? options = null,
        string? failureArtifactDir = null)
    {
        DipSize origSize = Window.ContentSize;
        float origScale = Scale;
        try
        {
            for (int i = 0; i < viewports.Length; i++)
            {
                int w = Math.Max(1, (int)Math.Round(viewports[i].Width));
                int h = Math.Max(1, (int)Math.Round(viewports[i].Height));
                Resize(w, h);
                LayoutAuditReport report = AuditLayout(options);
                if (!report.IsClean)
                {
                    if (!string.IsNullOrEmpty(failureArtifactDir))
                    {
                        Directory.CreateDirectory(failureArtifactDir);
                        SaveScreenshot(Path.Combine(failureArtifactDir, $"layout-fail-{w}x{h}.png"), annotateIssues: true, auditOptions: options);
                    }
                    throw new HeadlessAssertionException($"Layout sweep failed at {w}x{h}:\n{report.ToSummary()}");
                }
            }
        }
        finally
        {
            Resize((int)Math.Round(origSize.Width), (int)Math.Round(origSize.Height), origScale);
        }
        return this;
    }

    // ---- Offscreen rendering, PNG capture & visual snapshot comparison ----

    /// <summary>Captures the current frame as straight RGBA8888 pixels (optionally drawing bounding boxes around layout issues).</summary>
    public (int Width, int Height, byte[] StraightRgba) CaptureRgba(bool annotateIssues = false, LayoutAuditOptions? auditOptions = null)
    {
        Backend.Pump();
        SurfaceSize sz = Surface.Size();
        float scale = sz.Scale > 0 ? (float)sz.Scale : 1f;
        int wPx = Math.Max(1, (int)Math.Round(sz.Width * scale));
        int hPx = Math.Max(1, (int)Math.Round(sz.Height * scale));

        byte[] rgba;
        if (Surface.LastPixelWidth == wPx && Surface.LastPixelHeight == hPx && Surface.LastBgraPixels.Length >= Surface.LastPixelStride * hPx)
        {
            rgba = PngCodec.PremulBgraToStraightRgba(Surface.LastBgraPixels, Surface.LastPixelStride, wPx, hPx);
        }
        else
        {
            Tree.Paint(_snapshotScene, (float)sz.Width, (float)sz.Height, scale);
            var img = new RasterImage(wPx, hPx);
            _snapshotRaster.Render(img, _snapshotScene);
            rgba = img.ToStraightRgba();
        }

        if (annotateIssues)
        {
            LayoutAuditReport report = LayoutAuditor.Audit(Tree, scale, auditOptions);
            if (!report.IsClean)
            {
                PngCodec.AnnotateLayoutIssues(rgba, wPx, hPx, scale, report.Issues);
            }
        }

        return (wPx, hPx, rgba);
    }

    /// <summary>Captures the current offscreen frame as PNG bytes.</summary>
    public byte[] CapturePng(bool annotateIssues = false, LayoutAuditOptions? auditOptions = null)
    {
        (int w, int h, byte[] rgba) = CaptureRgba(annotateIssues, auditOptions);
        return PngCodec.EncodeStraightRgba(rgba, w, h);
    }

    /// <summary>Saves the current offscreen frame as a PNG file on disk.</summary>
    public LunoTestApp SaveScreenshot(string path, bool annotateIssues = false, LayoutAuditOptions? auditOptions = null)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, CapturePng(annotateIssues, auditOptions));
        return this;
    }

    /// <summary>Compares the current offscreen frame against a golden PNG file on disk.</summary>
    public SnapshotDiffResult CompareSnapshot(
        string goldenPngPath,
        int maxChannelDiff = 2,
        double maxDiffRatio = 0.005,
        bool updateGoldenIfMissing = false)
    {
        (int w, int h, byte[] actual) = CaptureRgba(annotateIssues: false);
        if (!File.Exists(goldenPngPath))
        {
            if (updateGoldenIfMissing)
            {
                string? dir = Path.GetDirectoryName(goldenPngPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(goldenPngPath, PngCodec.EncodeStraightRgba(actual, w, h));
                return new SnapshotDiffResult(true, w, h, 0, 0, 0.0, null, $"Created golden snapshot: {goldenPngPath}");
            }
            return new SnapshotDiffResult(false, w, h, 255, w * h, 1.0, null, $"Golden snapshot not found: {goldenPngPath}");
        }

        (int ew, int eh, byte[] expected) = PngCodec.DecodeStraightRgba(File.ReadAllBytes(goldenPngPath));
        return PngCodec.CompareRgba(actual, w, h, expected, ew, eh, maxChannelDiff, maxDiffRatio);
    }

    /// <summary>Asserts that the current offscreen frame matches <paramref name="goldenPngPath"/> within tolerance, saving diff artifacts on failure.</summary>
    public LunoTestApp AssertSnapshot(
        string goldenPngPath,
        int maxChannelDiff = 2,
        double maxDiffRatio = 0.005,
        bool updateGoldenIfMissing = false)
    {
        SnapshotDiffResult res = CompareSnapshot(goldenPngPath, maxChannelDiff, maxDiffRatio, updateGoldenIfMissing);
        if (!res.Passed)
        {
            if (res.DiffStraightRgba is not null)
            {
                string diffPath = Path.ChangeExtension(goldenPngPath, ".diff.png");
                File.WriteAllBytes(diffPath, PngCodec.EncodeStraightRgba(res.DiffStraightRgba, res.Width, res.Height));
            }
            throw new HeadlessAssertionException(res.Summary);
        }
        return this;
    }

    private static Element? FindByTextRecursive(Element el, string text, bool exact)
    {
        if (!el.IsVisible || el.IsExiting) return null;
        if (el.Kind == ElementKind.Text && !string.IsNullOrEmpty(el.TextContent))
        {
            bool match = exact
                ? string.Equals(el.TextContent, text, StringComparison.Ordinal)
                : el.TextContent.Contains(text, StringComparison.Ordinal);
            if (match) return el;
        }
        for (int i = 0; i < el.Children.Count; i++)
        {
            Element? hit = FindByTextRecursive(el.Children[i], text, exact);
            if (hit is not null) return hit;
        }
        return null;
    }

    private static void CollectRecursive(Element el, Func<Element, bool> predicate, List<Element> results)
    {
        if (predicate(el)) results.Add(el);
        for (int i = 0; i < el.Children.Count; i++)
        {
            CollectRecursive(el.Children[i], predicate, results);
        }
    }

    private static string CollectText(Element el)
    {
        if (el.Kind == ElementKind.Text) return el.TextContent;
        if (el.Children.Count == 0) return string.Empty;
        if (el.Children.Count == 1 && el.Children[0].Kind == ElementKind.Text) return el.Children[0].TextContent;
        var sb = new System.Text.StringBuilder();
        CollectTextRecursive(el, sb);
        return sb.ToString();
    }

    private static void CollectTextRecursive(Element el, System.Text.StringBuilder sb)
    {
        if (!el.IsVisible || el.IsExiting) return;
        if (el.Kind == ElementKind.Text) sb.Append(el.TextContent);
        for (int i = 0; i < el.Children.Count; i++) CollectTextRecursive(el.Children[i], sb);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Window.Dispose();
        Backend.Dispose();
        _backendScope.Dispose();
    }

    private sealed class HeadlessAppHandler(AppBuilder builder) : AppHandler
    {
        public override void Ready() => builder.Start();
        public override void ThemeChanged() => builder.HandleSystemThemeChanged(App.Theme.IsDark);
    }
}
