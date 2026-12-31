// High-level declarative application and window builder for Luno.
// Automatically selects the native platform text engine (DirectWrite / CoreText / FreeType)
// and GPU renderer (Direct3D 11 -> Vulkan on Windows, Metal on macOS, Vulkan on Linux) with transparent CPU fallback.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Luno.Platform;
using Luno.Raster;
using Luno.Reactive;
using Luno.Scene;
using Luno.Text;
using Luno.Ui;

namespace Luno;

/// <summary>Selects the rendering backend used by a <see cref="LunoWindow"/>.</summary>
public enum RenderBackend : byte
{
    /// <summary>Automatically selects Direct3D 11 / Vulkan (Windows), Vulkan (Linux), or Metal (macOS), falling back to CPU (<see cref="RasterSurfaceRenderer"/>).</summary>
    Auto = 0,
    /// <summary>Forces the Vulkan 1.3 GPU backend.</summary>
    Vulkan = 1,
    /// <summary>Forces the macOS Metal GPU backend.</summary>
    Metal = 2,
    /// <summary>Forces the standalone CPU software rendering backend (<see cref="RasterSurfaceRenderer"/>).</summary>
    Cpu = 3,
    /// <summary>Forces the Windows Direct3D 11 GPU backend.</summary>
    D3D11 = 4,
}

/// <summary>High-level handle to a running Luno UI window with convenience helpers for themes, overlays, and dialogs.</summary>
public sealed class LunoWindow
{
    private UiWindowHost? _host;
    private IWindow? _native;

    internal LunoWindow(Signal<Theme> theme)
    {
        Theme = theme;
    }

    internal void Bind(UiWindowHost host, IWindow native)
    {
        _host = host;
        _native = native;
    }

    /// <summary>Reactive theme signal bound to this window's UI tree.</summary>
    public Signal<Theme> Theme { get; }

    /// <summary>Underlying platform window handle.</summary>
    public IWindow Native => _native ?? throw new InvalidOperationException("Window has not been attached yet.");

    /// <summary>Underlying <see cref="UiWindowHost"/> driving layout, events, and rendering.</summary>
    public UiWindowHost Host => _host ?? throw new InvalidOperationException("Window host has not been initialized yet.");

    /// <summary>Retained UI tree hosted by this window.</summary>
    public UiTree Tree => Host.Tree;

    /// <summary>Name of the active renderer (e.g. Vulkan, Metal, or CPU).</summary>
    public string RendererName => _host?.RendererName ?? "uninitialized";

    /// <summary>Number of frames presented since creation.</summary>
    public int FramesDrawn => _host?.FramesDrawn ?? 0;

    /// <summary>Whether the current theme is dark.</summary>
    public bool IsDark => Theme.Peek().IsDark;

    /// <summary>Toggles between <see cref="Ui.Theme.Dark"/> and <see cref="Ui.Theme.Light"/>.</summary>
    public void ToggleTheme() => Theme.Update(t => t.IsDark ? Ui.Theme.Light : Ui.Theme.Dark);

    /// <summary>Displays a transient in-app Toast notification on this window's overlay layer.</summary>
    public void Toast(string message, ToastKind kind = ToastKind.Info, double durationSeconds = 3.2)
    {
        if (_host is { } h)
        {
            Overlays.ShowToast(h.Tree, message, kind, durationSeconds);
        }
    }

    /// <summary>Displays a floating context menu at (<paramref name="x"/>, <paramref name="y"/>) DIPs.</summary>
    public void ShowContextMenu(float x, float y, params MenuItem[] items)
    {
        if (_host is { } h && items.Length > 0)
        {
            Overlays.ShowContextMenu(h.Tree, x, y, items);
        }
    }

    /// <summary>Opens a native OS file picker modal to this window.</summary>
    public string? OpenFile(string title = "Open File", string filter = "All Files (*.*)|*.*") =>
        App.FileDialogs.OpenFile(_native, title, filter);

    /// <summary>Opens a native OS save-file dialog modal to this window.</summary>
    public string? SaveFile(string title = "Save File", string defaultName = "", string filter = "All Files (*.*)|*.*") =>
        App.FileDialogs.SaveFile(_native, title, defaultName, filter);

    /// <summary>Applies an RGBA image to the application taskbar / Dock icon.</summary>
    public void SetIcon(Scene.Image image)
    {
        if (image.Pix is { Length: > 0 } pix)
        {
            App.Icon.SetIcon(pix, image.W, image.H);
        }
    }

    /// <summary>Reactive signal tracking whether this window is maximized.</summary>
    public IReader<bool> Maximized => Host.MaximizedState;

    /// <summary>Reactive signal tracking whether this window is active/focused.</summary>
    public IReader<bool> Active => Host.ActiveState;

    /// <summary>Posts an action onto the main UI thread.</summary>
    public void Post(Action action) => App.Post(action);

    /// <summary>Starts a native OS window drag-move from the current pointer position (for custom title bars).</summary>
    public void BeginDragMove() => _native?.BeginDragMove();

    /// <summary>Minimizes this window.</summary>
    public void Minimize() => _native?.Minimize();

    /// <summary>Toggles between maximized and restored states.</summary>
    public void ToggleMaximize() => _native?.ToggleMaximize();

    /// <summary>Closes this window.</summary>
    public void Close() => _native?.Close();
}

/// <summary>Fluent builder configuring a <see cref="LunoWindow"/>.</summary>
public sealed class WindowBuilder
{
    private readonly WindowOptions _options = new() { Surface = true, Center = true };
    private Signal<Theme>? _themeSignal;
    private Theme? _initialTheme;
    private bool? _followSystemTheme;
    private Func<ISurface, ISurfaceRenderer>? _rendererFactory;
    private Scene.Image? _icon;
    private Func<LunoWindow, Element>? _content;
    private Func<LunoWindow, MenuItem[]?>? _contextMenu;
    private Action<LunoWindow, string[]>? _filesDropped;
    private Action<LunoWindow>? _onReady;
    private Action<LunoWindow>? _onFramePresented;
    private Func<LunoWindow, bool>? _onClosing;
    private bool _hideOnClose;
    private bool _explicitRenderer;
    private bool? _autoMinSize;
    private bool _customTitleBar;
    private float _titleBarHeight = 40f;
    private bool _titleBarShowTitle = true;
    private bool _titleBarBorder = true;
    private Func<LunoWindow, Element?>? _titleBarLeading;
    private Func<LunoWindow, Element?>? _titleBarCenter;
    private Func<LunoWindow, Element?>? _titleBarTrailing;

    public WindowBuilder Title(string title) { _options.Title = title; return this; }
    public WindowBuilder Size(int width, int height) { _options.Width = width; _options.Height = height; return this; }
    public WindowBuilder MinSize(int width, int height) { _options.MinSize = new DipSize(width, height); return this; }
    /// <summary>Automatically enforces the native window minimum size from layout content (default: active whenever any control uses <see cref="Element.NoEllipsis"/>).</summary>
    public WindowBuilder AutoMinSize(bool enabled = true) { _autoMinSize = enabled; return this; }
    public WindowBuilder Center(bool center = true) { _options.Center = center; return this; }
    public WindowBuilder Resizable(bool resizable = true) { _options.Resizable = resizable; return this; }
    public WindowBuilder Frameless(bool frameless = true) { _options.Frameless = frameless; return this; }

    /// <summary>
    /// Enables Luno's theme-unified custom window title bar (automatically switches the window to <see cref="Frameless"/>
    /// with native rounded corners/shadow on Windows 11, drag-to-move, double-click maximize, and crisp caption buttons).
    /// </summary>
    public WindowBuilder CustomTitleBar(bool enabled = true)
    {
        _customTitleBar = enabled;
        if (enabled) _options.Frameless = true;
        return this;
    }

    /// <summary>
    /// Enables Luno's theme-unified custom window title bar with optional leading, center (e.g. search bar),
    /// and trailing content slots.
    /// </summary>
    public WindowBuilder CustomTitleBar(
        Func<LunoWindow, Element?>? leading = null,
        Func<LunoWindow, Element?>? center = null,
        Func<LunoWindow, Element?>? trailing = null,
        float height = 40f,
        bool showTitle = true,
        bool border = true)
    {
        _customTitleBar = true;
        _options.Frameless = true;
        _titleBarLeading = leading;
        _titleBarCenter = center;
        _titleBarTrailing = trailing;
        _titleBarHeight = height;
        _titleBarShowTitle = showTitle;
        _titleBarBorder = border;
        return this;
    }
    public WindowBuilder AlwaysOnTop(bool topMost = true) { _options.AlwaysOnTop = topMost; return this; }
    public WindowBuilder Maximized(bool maximized = true) { _options.Maximized = maximized; return this; }
    public WindowBuilder Options(Action<WindowOptions> configure) { configure(_options); return this; }
    public WindowBuilder Theme(Theme theme) { _initialTheme = theme; _followSystemTheme = false; return this; }
    public WindowBuilder Theme(Signal<Theme> themeSignal) { _themeSignal = themeSignal; _followSystemTheme = false; return this; }
    /// <summary>Follow the operating system's light/dark appearance dynamically for this window.</summary>
    public WindowBuilder SystemTheme() { _initialTheme = null; _followSystemTheme = true; return this; }
    public WindowBuilder Renderer(RenderBackend backend) { _rendererFactory = surface => LunoApp.CreateRenderer(surface, backend); _explicitRenderer = backend != RenderBackend.Auto; return this; }
    public WindowBuilder Renderer(Func<ISurface, ISurfaceRenderer> factory) { _rendererFactory = factory; _explicitRenderer = true; return this; }
    public WindowBuilder UseAuto() { _rendererFactory = LunoApp.CreateAutoRenderer; _explicitRenderer = false; return this; }
    public WindowBuilder UseGpu() { _rendererFactory = LunoApp.CreateGpuRenderer; _explicitRenderer = true; return this; }
    public WindowBuilder UseVulkan() { _rendererFactory = LunoApp.CreateVulkanRenderer; _explicitRenderer = true; return this; }
    public WindowBuilder UseD3D11() { _rendererFactory = LunoApp.CreateD3D11Renderer; _explicitRenderer = true; return this; }
    public WindowBuilder UseMetal() { _rendererFactory = LunoApp.CreateMetalRenderer; _explicitRenderer = true; return this; }
    public WindowBuilder UseCpu(bool cpu = true) { _rendererFactory = cpu ? LunoApp.CreateCpuRenderer : LunoApp.CreateAutoRenderer; _explicitRenderer = cpu; return this; }
    /// <summary>Hides the window instead of closing it when the user clicks the close button (ideal for tray-resident apps).</summary>
    public WindowBuilder HideOnClose(bool hide = true) { _hideOnClose = hide; return this; }
    /// <summary>Intercepts user close attempts; return <see langword="false"/> to keep the window open.</summary>
    public WindowBuilder OnClosing(Func<LunoWindow, bool> handler) { _onClosing = handler; return this; }
    public WindowBuilder Icon(Scene.Image image) { _icon = image; return this; }

    public WindowBuilder Content(Func<LunoWindow, Element> build) { _content = build; return this; }
    public WindowBuilder Content(Func<Element> build) { _content = _ => build(); return this; }
    public WindowBuilder Content(Func<LunoWindow, Component> build) { _content = w => build(w).Build(); return this; }
    public WindowBuilder Content(Func<Component> build) { _content = _ => build().Build(); return this; }

    public WindowBuilder OnContextMenu(Func<LunoWindow, MenuItem[]?> itemsProvider)
    {
        _contextMenu = itemsProvider;
        return this;
    }

    public WindowBuilder OnFilesDropped(Action<string[]> handler)
    {
        _filesDropped = (_, paths) => handler(paths);
        return this;
    }

    public WindowBuilder OnFilesDropped(Action<LunoWindow, string[]> handler)
    {
        _filesDropped = handler;
        return this;
    }

    public WindowBuilder OnReady(Action<LunoWindow> handler)
    {
        _onReady += handler;
        return this;
    }

    public WindowBuilder OnFramePresented(Action<LunoWindow> handler)
    {
        _onFramePresented += handler;
        return this;
    }

    internal LunoWindow CreateAndShow(
        Theme defaultTheme,
        bool defaultFollowSystem = false,
        List<Signal<Theme>>? systemThemeSignals = null,
        Action? onWindowClosed = null)
    {
        bool followSystem = _followSystemTheme ?? (_themeSignal is null && _initialTheme is null && defaultFollowSystem);
        Signal<Theme> theme = _themeSignal ?? Reactive.Reactive.NewSignal(_initialTheme ?? defaultTheme);
        if (followSystem && systemThemeSignals is not null)
        {
            systemThemeSignals.Add(theme);
        }
        var win = new LunoWindow(theme);

        if (_icon is { } img)
        {
            win.SetIcon(img);
        }

        Func<LunoWindow, Element> content = _content ?? (_ => Views.Box());
        ITextEngine textEngine = LunoApp.CreateDefaultTextEngine();
        Func<ISurface, ISurfaceRenderer> rendererFactory = _rendererFactory ?? LunoApp.CreateAutoRenderer;
        Func<ISurface, ISurfaceRenderer>? fallbackFactory = !_explicitRenderer && LunoApp.EnableCpuFallback
            ? LunoApp.CreateCpuRenderer
            : null;

        Signal<bool> maximizedState = Views.State(_options.Maximized);
        Signal<bool> activeState = Views.State(true);

        var host = new UiWindowHost(
            buildView: () => Views.Provide(win, () =>
            {
                Element body = content(win);
                if (!_customTitleBar) return body;

                Element bar = Views.TitleBar(
                    title: _titleBarShowTitle ? _options.Title : null,
                    leading: _titleBarLeading?.Invoke(win),
                    center: _titleBarCenter?.Invoke(win),
                    trailing: _titleBarTrailing?.Invoke(win),
                    onDragMove: _options.Movable ? win.BeginDragMove : null,
                    onMinimize: _options.Minimizable ? win.Minimize : null,
                    onToggleMaximize: _options.Maximizable && _options.Resizable ? win.ToggleMaximize : null,
                    onClose: _options.Closable ? win.Close : null,
                    isMaximized: maximizedState,
                    isActive: activeState,
                    showMinimize: _options.Minimizable,
                    showMaximize: _options.Maximizable && _options.Resizable,
                    showClose: _options.Closable,
                    height: _titleBarHeight,
                    border: _titleBarBorder);

                return Views.Column(bar, body.Grow().MinHeight(0f))
                    .Grow()
                    .MinHeight(0f)
                    .ThemeStyle((el, t) =>
                    {
                        bool max = maximizedState.Get();
                        el.Border(max ? 0f : 1f, t.Border);
                    });
            }),
            rendererFactory: rendererFactory,
            textEngine: textEngine,
            themeSignal: theme,
            clipboard: App.Clipboard,
            postToMain: App.Post,
            fallbackRendererFactory: fallbackFactory,
            maximizedState: maximizedState,
            activeState: activeState)
        {
            AutoMinSize = _autoMinSize,
        };

        if (_hideOnClose || _onClosing is not null)
        {
            host.ShouldCloseHandler = () =>
            {
                if (_onClosing is { } check && !check(win)) return false;
                if (_hideOnClose)
                {
                    win.Native.Hide();
                    return false;
                }
                return true;
            };
        }

        if (_contextMenu is { } menuProvider)
        {
            host.Tree.SecondaryClick += (_, x, y) =>
            {
                MenuItem[]? items = menuProvider(win);
                if (items is { Length: > 0 })
                {
                    Overlays.ShowContextMenu(host.Tree, x, y, items);
                }
            };
        }

        if (_filesDropped is { } dropHandler)
        {
            host.FilesReceived += paths => dropHandler(win, paths);
        }

        if (_onFramePresented is { } frameHandler)
        {
            host.FramePresented += () => frameHandler(win);
        }

        host.ClosedEvent += () =>
        {
            if (followSystem && systemThemeSignals is not null)
            {
                systemThemeSignals.Remove(theme);
            }
            onWindowClosed?.Invoke();
        };

        IWindow native = App.NewWindow(_options, host);
        win.Bind(host, native);
        host.Attach(native);
        _onReady?.Invoke(win);
        return win;
    }
}

/// <summary>Fluent builder configuring a background-resident tray icon (Windows system tray / macOS top menu bar).</summary>
public sealed class TrayBuilder
{
    private string _tooltip = string.Empty;
    private string _title = string.Empty;
    private string? _badge;
    private Scene.Image? _icon;
    private bool _templateOnMacOS;
    private Action? _onClick;
    private Action? _onRightClick;
    private TrayMenuItem[] _menu = [];
    private Action<ITrayIcon>? _onCreated;

    public TrayBuilder Tooltip(string tooltip) { _tooltip = tooltip; return this; }
    public TrayBuilder Title(string title) { _title = title; return this; }
    public TrayBuilder Badge(string? label) { _badge = label; return this; }
    public TrayBuilder Icon(Scene.Image image, bool templateOnMacOS = false) { _icon = image; _templateOnMacOS = templateOnMacOS; return this; }
    public TrayBuilder OnClick(Action handler) { _onClick += handler; return this; }
    public TrayBuilder OnRightClick(Action handler) { _onRightClick += handler; return this; }
    public TrayBuilder Menu(params TrayMenuItem[] items) { _menu = items; return this; }
    public TrayBuilder OnCreated(Action<ITrayIcon> handler) { _onCreated += handler; return this; }

    internal ITrayIcon Create()
    {
        ITrayIcon tray = App.CreateTrayIcon(_tooltip, _onClick, _onRightClick);
        if (!string.IsNullOrEmpty(_title)) tray.Title = _title;
        if (_icon is { Pix: { Length: > 0 } pix } img)
        {
            tray.SetIcon(pix, img.W, img.H, _templateOnMacOS);
        }
        if (!string.IsNullOrEmpty(_badge)) tray.SetBadge(_badge);
        if (_menu.Length > 0) tray.SetMenu(_menu);
        _onCreated?.Invoke(tray);
        return tray;
    }
}

/// <summary>Fluent builder configuring a Luno desktop application.</summary>
public sealed class AppBuilder
{
    private readonly AppOptions _options = new();
    private readonly List<WindowBuilder> _windows = [];
    private readonly List<TrayBuilder> _trays = [];
    private readonly List<Signal<Theme>> _systemThemeSignals = [];
    private AppMenuGroup[]? _menuBar;
    private int _openWindows;
    private Action? _onReady;
    private Action<bool>? _onThemeChanged;

    private Theme? _defaultTheme = Ui.Theme.Dark;

    public AppBuilder Theme(Theme theme) { _defaultTheme = theme; return this; }
    /// <summary>Follow the system light/dark appearance dynamically for windows without an explicit theme.</summary>
    public AppBuilder SystemTheme() { _defaultTheme = null; return this; }
    /// <summary>
    /// Configures how the application handles shutdown when the last window closes.
    /// Defaults to <see cref="AppCloseMode.ExitWhenLastWindowClosed"/> (no background residency unless opted in).
    /// </summary>
    public AppBuilder CloseMode(AppCloseMode mode) { _options.CloseMode = mode; return this; }

    /// <summary>
    /// Explicitly opts this application into background residency: registers a system tray / menu-bar icon
    /// and sets <see cref="AppCloseMode.KeepAlive"/> so the process stays running after windows close/hide.
    /// </summary>
    public AppBuilder BackgroundResident(Action<TrayBuilder> configureTray)
    {
        _options.CloseMode = AppCloseMode.KeepAlive;
        return Tray(configureTray);
    }
    /// <summary>Configures the native application top menu bar (macOS <c>NSMenu</c>).</summary>
    public AppBuilder Menu(params AppMenuGroup[] menus) { _menuBar = menus; return this; }
    public AppBuilder OnThemeChanged(Action<bool> handler) { _onThemeChanged += handler; return this; }
    public AppBuilder Window<T>(string title, int width = 800, int height = 600) where T : Component, new() =>
        Window(title, width, height, w => w.Content(() => new T().Build()));
    public void Run() => LunoApp.RunBuilder(this);

    public AppBuilder Name(string name) { _options.Name = name; return this; }

    public AppBuilder OnReady(Action handler)
    {
        _onReady += handler;
        return this;
    }

    public AppBuilder Tray(Action<TrayBuilder> configure)
    {
        var tb = new TrayBuilder();
        configure(tb);
        _trays.Add(tb);
        return this;
    }

    public AppBuilder Window(Action<WindowBuilder> configure)
    {
        var wb = new WindowBuilder();
        configure(wb);
        _windows.Add(wb);
        return this;
    }

    public AppBuilder Window(string title, int width, int height, Action<WindowBuilder> configure) =>
        Window(w =>
        {
            w.Title(title).Size(width, height);
            configure(w);
        });

    private readonly List<LunoWindow> _createdWindows = [];
    internal IReadOnlyList<LunoWindow> CreatedWindows => _createdWindows;
    internal AppOptions Options => _options;

    internal void Start()
    {
        _createdWindows.Clear();
        ImageLoader.NativeDecoder ??= App.ImageDecoder;
        ImageLoader.PostToMain ??= App.Post;
        if (_menuBar is { Length: > 0 } menus)
        {
            App.Menu.SetMenuBar(menus);
        }
        _onReady?.Invoke();
        foreach (TrayBuilder tb in _trays)
        {
            ITrayIcon tray = tb.Create();
            App.Tray ??= tray;
        }
        bool followSystem = _defaultTheme is null;
        Theme resolvedDefault = _defaultTheme ?? (App.Theme.IsDark ? Ui.Theme.Dark : Ui.Theme.Light);
        foreach (WindowBuilder wb in _windows)
        {
            _openWindows++;
            LunoWindow win = wb.CreateAndShow(resolvedDefault, followSystem, _systemThemeSignals, OnWindowClosed);
            _createdWindows.Add(win);
        }
    }

    private void OnWindowClosed()
    {
        if (--_openWindows <= 0 && _options.CloseMode == AppCloseMode.ExitWhenLastWindowClosed)
        {
            App.Quit();
        }
    }

    internal void HandleSystemThemeChanged(bool isDark)
    {
        Theme next = isDark ? Ui.Theme.Dark : Ui.Theme.Light;
        Reactive.Reactive.Batch(() =>
        {
            for (int i = 0; i < _systemThemeSignals.Count; i++)
            {
                _systemThemeSignals[i].Set(next);
            }
        });
        _onThemeChanged?.Invoke(isDark);
    }
}

/// <summary>Concise entry point for launching Luno desktop applications.</summary>
public static class LunoApp
{
    public static AppBuilder Create() => new();
    public static LunoWindow UseWindow() => Views.Use<LunoWindow>();

    public static void Run(string title, Func<Element> content, int width = 800, int height = 600) =>
        Run(title, width, height, _ => content());

    internal static void RunBuilder(AppBuilder builder) => App.Run(new BuilderAppHandler(builder), builder.Options);

    /// <summary>Configures and runs a Luno desktop application until exit.</summary>
    public static void Run(Action<AppBuilder> configure)
    {
        var builder = new AppBuilder();
        configure(builder);
        builder.Run();
    }

    /// <summary>Runs a single-window Luno desktop application with minimal boilerplate.</summary>
    public static void Run(
        string title,
        int width,
        int height,
        Func<LunoWindow, Element> content,
        Action<WindowBuilder>? configure = null)
    {
        Run(app => app
            .Name(title)
            .Window(title, width, height, w =>
            {
                w.Content(content);
                configure?.Invoke(w);
            }));
    }

    internal static Func<ITextEngine>? TextEngineFactoryOverride;

    /// <summary>Creates the best available native <see cref="ITextEngine"/> for the current OS,
    /// falling back gracefully to <see cref="StubTextEngine"/> when native text libraries are unavailable.</summary>
    public static ITextEngine CreateDefaultTextEngine()
    {
        if (TextEngineFactoryOverride is { } factory)
        {
            return factory();
        }
        try
        {
#if LUNO_WINDOWS
            if (OperatingSystem.IsWindows())
            {
                return new Luno.Windows.Text.DirectWriteEngine();
            }
#endif
#if LUNO_MACOS
            if (OperatingSystem.IsMacOS())
            {
                return new Luno.MacOS.Text.CoreTextEngine();
            }
#endif
#if LUNO_LINUX
            if (OperatingSystem.IsLinux())
            {
                return new Luno.Linux.Text.FreeTypeEngine();
            }
#endif
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException or InvalidOperationException)
        {
            // Minimal headless containers without native font stacks fall back cleanly to StubTextEngine.
        }
        return new StubTextEngine();
    }

    /// <summary>
    /// Controls whether <see cref="CreateAutoRenderer"/> / <see cref="RenderBackend.Auto"/> may fall back
    /// to the standalone CPU software renderer (<see cref="RasterSurfaceRenderer"/>) when no GPU backend is available.
    /// Set <c>&lt;RuntimeHostConfigurationOption Include="Luno.EnableCpuFallback" Value="false" Trim="true" /&gt;</c>
    /// in a NativeAOT project to trim <c>Luno.Raster</c> out of pure-GPU binaries.
    /// </summary>
    [FeatureSwitchDefinition("Luno.EnableCpuFallback")]
    public static bool EnableCpuFallback =>
        !AppContext.TryGetSwitch("Luno.EnableCpuFallback", out bool enabled) || enabled;

    /// <summary>Creates a surface renderer for the requested <see cref="RenderBackend"/>.</summary>
    public static ISurfaceRenderer CreateRenderer(ISurface surface, RenderBackend backend = RenderBackend.Auto)
    {
        return backend switch
        {
            RenderBackend.Cpu => CreateCpuRenderer(surface),
            RenderBackend.Vulkan => CreateVulkanRenderer(surface),
            RenderBackend.D3D11 => CreateD3D11Renderer(surface),
            RenderBackend.Metal => CreateMetalRenderer(surface),
            _ => CreateAutoRenderer(surface),
        };
    }

    /// <summary>Creates the best available native GPU renderer (Direct3D 11 -&gt; Vulkan on Windows, Metal on macOS, Vulkan on Linux), falling back to CPU when <see cref="EnableCpuFallback"/> is enabled.</summary>
    public static ISurfaceRenderer CreateAutoRenderer(ISurface surface)
    {
        if (TryCreateDefaultGpuRenderer(surface) is { } gpu)
        {
            return gpu;
        }
        if (EnableCpuFallback)
        {
            return CreateCpuRenderer(surface);
        }
        throw new PlatformNotSupportedException(
            "No native GPU rendering backend is available and Luno.EnableCpuFallback is disabled.");
    }

    /// <summary>Creates the default native GPU renderer (Direct3D 11 with Vulkan fallback on Windows, Metal on macOS, Vulkan on Linux) without referencing the CPU software backend.</summary>
    public static ISurfaceRenderer CreateGpuRenderer(ISurface surface) =>
        TryCreateDefaultGpuRenderer(surface)
        ?? throw new PlatformNotSupportedException("No native GPU rendering backend is available on this host.");

    /// <summary>Creates the Vulkan 1.3 GPU renderer without referencing other rendering backends.</summary>
    public static ISurfaceRenderer CreateVulkanRenderer(ISurface surface) =>
        TryCreateVulkan(surface)
        ?? throw new PlatformNotSupportedException("Vulkan rendering backend is not available on this host.");

    /// <summary>Creates the Windows Direct3D 11 GPU renderer without referencing other rendering backends.</summary>
    public static ISurfaceRenderer CreateD3D11Renderer(ISurface surface) =>
        TryCreateD3D11(surface)
        ?? throw new PlatformNotSupportedException("Direct3D 11 rendering backend is not available on this host.");

    /// <summary>Creates the macOS Metal GPU renderer without referencing other rendering backends.</summary>
    public static ISurfaceRenderer CreateMetalRenderer(ISurface surface) =>
        TryCreateMetal(surface)
        ?? throw new PlatformNotSupportedException("Metal rendering backend is not available on this host.");

    /// <summary>Creates the standalone CPU software renderer (<see cref="RasterSurfaceRenderer"/>).</summary>
    public static ISurfaceRenderer CreateCpuRenderer(ISurface surface) =>
        RasterSurfaceRenderer.Create(surface);

    /// <summary>Creates the default native GPU renderer (Direct3D 11 with Vulkan fallback on Windows, Metal on macOS, Vulkan on Linux), or <see langword="null"/> if unavailable.</summary>
    public static ISurfaceRenderer? TryCreateDefaultGpuRenderer(ISurface surface)
    {
        SurfaceNative native = surface.Native;
        if (native.Hwnd == 0 && native.MetalLayer == 0 && native.XlibWindow == 0)
        {
            return null;
        }
        if (OperatingSystem.IsMacOS()) return TryCreateMetal(surface);
        if (OperatingSystem.IsWindows()) return TryCreateD3D11(surface) ?? TryCreateVulkan(surface);
        if (OperatingSystem.IsLinux()) return TryCreateVulkan(surface);
        return null;
    }

    private static ISurfaceRenderer? TryCreateD3D11(ISurface surface)
    {
#if LUNO_WINDOWS
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return Luno.D3D11.D3D11SurfaceRenderer.Create(surface);
            }
            catch (Exception ex) when (ex is Luno.D3D11.Interop.D3D11Exception or PlatformNotSupportedException
                or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return null;
            }
        }
#endif
        return null;
    }

    private static ISurfaceRenderer? TryCreateMetal(ISurface surface)
    {
#if LUNO_MACOS
        if (OperatingSystem.IsMacOS())
        {
            try
            {
                return Luno.Metal.MetalSurfaceRenderer.Create(surface);
            }
            catch (Exception ex) when (ex is Luno.Metal.MetalException or PlatformNotSupportedException
                or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return null;
            }
        }
#endif
        return null;
    }

    private static ISurfaceRenderer? TryCreateVulkan(ISurface surface)
    {
#if LUNO_WINDOWS || LUNO_LINUX
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            try
            {
                return Luno.Vulkan.VulkanSurfaceRenderer.Create(surface);
            }
            catch (Exception ex) when (ex is Luno.Vulkan.NoGpuException or Luno.Vulkan.Interop.VkException
                or PlatformNotSupportedException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return null;
            }
        }
#endif
        return null;
    }

    private sealed class BuilderAppHandler(AppBuilder builder) : AppHandler
    {
        public override void Ready() => builder.Start();
        public override void ThemeChanged() => builder.HandleSystemThemeChanged(App.Theme.IsDark);
    }
}
