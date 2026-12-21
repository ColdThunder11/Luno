// Fully offscreen, zero-display-server IBackend implementation for deterministic
// E2E testing and headless CI across Windows, Linux (no X11/Xvfb), and macOS.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Luno.Core;

namespace Luno.Platform;

/// <summary>
/// Cross-platform headless <see cref="IBackend"/> requiring no OS display server (no X11, Xvfb, Win32 HWND, or AppKit).
/// Supports deterministic main-thread pumping, offscreen pixel capture, and programmable desktop service mocks.
/// </summary>
public sealed class HeadlessBackend : IBackend, IDisposable
{
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly List<HeadlessWindow> _windows = [];
    private readonly List<HeadlessTrayIcon> _trayIcons = [];
    private readonly int _mainThreadId;
    private readonly double _defaultScale;
    private readonly bool _nonBlockingRun;

    private AppHandler? _handler;
    private AppOptions _options = new();
    private volatile bool _running;
    private volatile bool _quitRequested;
    private volatile bool _signaled;
    private int _nextHandle = 1;
    private bool _disposed;

    public HeadlessBackend(double defaultScale = 1.0, bool darkTheme = true, bool nonBlockingRun = true)
    {
        _mainThreadId = Environment.CurrentManagedThreadId;
        _defaultScale = defaultScale > 0 ? defaultScale : 1.0;
        _nonBlockingRun = nonBlockingRun;
        ThemeController = new HeadlessTheme(darkTheme);
        ClipboardController = new MemoryClipboard();
        FileDialogsController = new HeadlessFileDialogs();
        NotificationsController = new HeadlessNotifications();
        AppIconController = new HeadlessAppIcon();
        AppMenuController = new HeadlessAppMenu();
        ImageDecoderController = new HeadlessImageDecoder();
    }

    public string Name => "headless";
    public PlatformCapabilities Capabilities => new()
    {
        Clipboard = true,
        FileClipboard = true,
        FileDialogs = true,
        Notifications = true,
        TrayIcon = true,
        Accessibility = true,
    };

    public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
    public bool IsRunning => _running;
    public bool QuitCalled => _quitRequested;

    public HeadlessTheme ThemeController { get; }
    public MemoryClipboard ClipboardController { get; }
    public HeadlessFileDialogs FileDialogsController { get; }
    public HeadlessNotifications NotificationsController { get; }
    public HeadlessAppIcon AppIconController { get; }
    public HeadlessAppMenu AppMenuController { get; }
    public HeadlessImageDecoder ImageDecoderController { get; }

    public ITheme Theme => ThemeController;
    public IClipboard Clipboard => ClipboardController;
    public IFileDialogs FileDialogs => FileDialogsController;
    public INotificationCenter Notifications => NotificationsController;
    public IAppIcon AppIcon => AppIconController;
    public IAppMenu AppMenu => AppMenuController;
    public IImageDecoder ImageDecoder => ImageDecoderController;

    public IReadOnlyList<HeadlessWindow> Windows => _windows;
    public IReadOnlyList<HeadlessTrayIcon> TrayIcons => _trayIcons;

    public void Init(AppHandler handler, AppOptions options)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _options = options ?? new AppOptions();
        _quitRequested = false;
    }

    public void Run()
    {
        _running = true;
        _handler?.Ready();
        Pump();
        if (_nonBlockingRun)
        {
            return;
        }

        // Blocking loop (used when running standalone via LUNO_HEADLESS=1)
        while (!_quitRequested)
        {
            if (PumpOnce() == 0)
            {
                Thread.Sleep(5);
            }
        }
        _running = false;
    }

    public void Quit()
    {
        if (_handler is not null && !_handler.QuitRequested())
        {
            return;
        }
        _quitRequested = true;
        _running = false;
    }

    public void Signal() => _signaled = true;

    public void Post(Action action)
    {
        if (action is null) return;
        _posted.Enqueue(action);
    }

    public IWindow NewWindow(WindowOptions options, WindowHandler handler)
    {
        nint handle = Interlocked.Increment(ref _nextHandle);
        var win = new HeadlessWindow(this, handle, options, handler, _defaultScale);
        _windows.Add(win);
        return win;
    }

    public ITrayIcon CreateTrayIcon(string tooltip, Action? onClick = null, Action? onRightClick = null)
    {
        var icon = new HeadlessTrayIcon(tooltip, onClick, onRightClick);
        _trayIcons.Add(icon);
        return icon;
    }

    /// <summary>Changes the simulated OS dark/light theme and notifies the app handler.</summary>
    public void SetSystemTheme(bool isDark)
    {
        if (ThemeController.IsDark == isDark) return;
        ThemeController.IsDark = isDark;
        _handler?.ThemeChanged();
        Pump();
    }

    /// <summary>Drains all queued <see cref="Post"/> callbacks and delivers pending requested frames deterministically.</summary>
    public int Pump(int maxIterations = 32)
    {
        int totalWork = 0;
        for (int iter = 0; iter < maxIterations; iter++)
        {
            int work = PumpOnce();
            totalWork += work;
            if (work == 0) break;
        }
        return totalWork;
    }

    private int PumpOnce()
    {
        int work = 0;
        if (_signaled)
        {
            _signaled = false;
            _handler?.Dispatch();
            work++;
        }

        while (_posted.TryDequeue(out Action? action))
        {
            action();
            work++;
        }

        // Deliver frames to any open window whose surface requested a frame.
        for (int i = 0; i < _windows.Count; i++)
        {
            HeadlessWindow w = _windows[i];
            if (!w.IsClosed && w.HeadlessSurface is { FrameRequested: true } s)
            {
                s.DeliverFrame();
                work++;
            }
        }

        return work;
    }

    internal void RemoveWindow(HeadlessWindow window) => _windows.Remove(window);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _quitRequested = true;
        _running = false;
        foreach (HeadlessWindow w in _windows.ToArray())
        {
            w.Dispose();
        }
        _windows.Clear();
        foreach (HeadlessTrayIcon t in _trayIcons.ToArray())
        {
            t.Dispose();
        }
        _trayIcons.Clear();
        while (_posted.TryDequeue(out _)) { }
    }
}

/// <summary>Offscreen <see cref="IWindow"/> hosted by <see cref="HeadlessBackend"/>.</summary>
public sealed class HeadlessWindow : IWindow
{
    private readonly HeadlessBackend _backend;
    private readonly WindowHandler _handler;
    private readonly bool _resizable;
    private readonly DipSize _maxSize;
    private DipSize _minSize;
    private DipRect _bounds;
    private bool _visible;
    private bool _minimized;
    private bool _maximized;
    private bool _closed;

    internal HeadlessWindow(HeadlessBackend backend, nint handle, WindowOptions options, WindowHandler handler, double scale)
    {
        _backend = backend;
        Handle = handle;
        _handler = handler;
        Title = options.Title ?? string.Empty;
        _resizable = options.Resizable;
        _minSize = options.MinSize;
        _maxSize = options.MaxSize;
        double w = Math.Max(1.0, options.Width);
        double h = Math.Max(1.0, options.Height);
        if (_minSize.Width > 0) w = Math.Max(w, _minSize.Width);
        if (_minSize.Height > 0) h = Math.Max(h, _minSize.Height);
        if (_maxSize.Width > 0) w = Math.Min(w, _maxSize.Width);
        if (_maxSize.Height > 0) h = Math.Min(h, _maxSize.Height);
        _bounds = new DipRect(options.X, options.Y, w, h);
        _maximized = options.Maximized;
        if (options.Surface)
        {
            HeadlessSurface = new HeadlessSurface(this, handler, w, h, scale);
        }
    }

    public nint Handle { get; }
    public HeadlessSurface? HeadlessSurface { get; }
    public ISurface? Surface => HeadlessSurface;
    public WindowHandler Handler => _handler;
    public string Title { get; set; }
    public bool IsVisible => _visible && !_closed;
    public bool IsResizable => _resizable;
    public bool IsMinimized => _minimized;
    public bool IsMaximized => _maximized;
    public bool IsClosed => _closed;

    public DipRect Bounds
    {
        get => _bounds;
        set
        {
            bool moved = Math.Abs(value.X - _bounds.X) > 0.01 || Math.Abs(value.Y - _bounds.Y) > 0.01;
            bool resized = Math.Abs(value.Width - _bounds.Width) > 0.01 || Math.Abs(value.Height - _bounds.Height) > 0.01;
            _bounds = new DipRect(value.X, value.Y, Math.Max(1.0, value.Width), Math.Max(1.0, value.Height));
            if (moved) _handler.Moved();
            if (resized) ApplySize(_bounds.Width, _bounds.Height);
        }
    }

    public DipSize ContentSize
    {
        get => new(_bounds.Width, _bounds.Height);
        set
        {
            if (_maximized || _closed) return;
            if (!double.IsFinite(value.Width) || !double.IsFinite(value.Height)) return;
            double w = Math.Max(1.0, value.Width);
            double h = Math.Max(1.0, value.Height);
            if (_minSize.Width > 0) w = Math.Max(w, _minSize.Width);
            if (_minSize.Height > 0) h = Math.Max(h, _minSize.Height);
            if (_maxSize.Width > 0) w = Math.Min(w, _maxSize.Width);
            if (_maxSize.Height > 0) h = Math.Min(h, _maxSize.Height);
            ApplySize(w, h);
        }
    }

    public DipSize MinSize
    {
        get => _minSize;
        set
        {
            double w = double.IsFinite(value.Width) ? Math.Max(0.0, value.Width) : 0.0;
            double h = double.IsFinite(value.Height) ? Math.Max(0.0, value.Height) : 0.0;
            if (Math.Abs(w - _minSize.Width) < 0.5 && Math.Abs(h - _minSize.Height) < 0.5) return;
            _minSize = new DipSize(w, h);
            if (_closed || _minimized || _maximized) return;
            double nextW = w > 0 ? Math.Max(_bounds.Width, w) : _bounds.Width;
            double nextH = h > 0 ? Math.Max(_bounds.Height, h) : _bounds.Height;
            if (nextW > _bounds.Width + 0.5 || nextH > _bounds.Height + 0.5)
            {
                ApplySize(nextW, nextH);
            }
        }
    }

    /// <summary>Resizes the window content area (and optionally changes DPI scale), notifying the handler and surface.</summary>
    public void ResizeTo(double widthDip, double heightDip, double? scale = null)
    {
        if (_closed) return;
        double w = Math.Max(1.0, widthDip);
        double h = Math.Max(1.0, heightDip);
        if (scale is { } s && s > 0 && HeadlessSurface is not null)
        {
            HeadlessSurface.SetScale(s);
        }
        ApplySize(w, h);
    }

    /// <summary>Simulates dropping files onto the window at (<paramref name="xDip"/>, <paramref name="yDip"/>).</summary>
    public void DropFiles(string[] paths, double xDip = 0, double yDip = 0)
    {
        if (_closed) return;
        _handler.FilesDropped(paths, xDip, yDip);
    }

    public void Show()
    {
        if (_closed) return;
        _visible = true;
        _minimized = false;
        _handler.Focused();
        HeadlessSurface?.RequestFrame();
    }

    public void ShowInactive()
    {
        if (_closed) return;
        _visible = true;
        HeadlessSurface?.RequestFrame();
    }

    public void Hide()
    {
        if (_closed) return;
        _visible = false;
        _handler.Blurred();
    }

    public void Activate()
    {
        if (_closed) return;
        _visible = true;
        _minimized = false;
        _handler.Focused();
    }

    public void BeginDragMove() { }

    public void Minimize()
    {
        if (_closed || _minimized) return;
        _minimized = true;
        _handler.Minimized();
    }

    public void ToggleMaximize()
    {
        if (_closed) return;
        _maximized = !_maximized;
        if (_maximized) _handler.Maximized();
        else _handler.Unmaximized();
    }

    public void Close()
    {
        if (_closed) return;
        if (!_handler.ShouldClose()) return;
        Dispose();
    }

    private void ApplySize(double w, double h)
    {
        if (Math.Abs(w - _bounds.Width) < 0.01 && Math.Abs(h - _bounds.Height) < 0.01)
        {
            HeadlessSurface?.RequestFrame();
            return;
        }
        _bounds = new DipRect(_bounds.X, _bounds.Y, w, h);
        HeadlessSurface?.SetSize(w, h);
        _handler.Resized();
        HeadlessSurface?.DeliverEvent(new SurfaceEvent { Kind = SurfaceEventKind.Resize });
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _visible = false;
        HeadlessSurface?.Dispose();
        _backend.RemoveWindow(this);
        _handler.Closed();
    }
}

/// <summary>Offscreen <see cref="ISurface"/> that records rendered premultiplied BGRA pixels and accepts injected events.</summary>
public sealed class HeadlessSurface : ISurface
{
    private readonly HeadlessWindow _window;
    private readonly WindowHandler _handler;
    private double _width;
    private double _height;
    private double _scale;
    private byte[] _pixels = [];
    private int _pixelWidth;
    private int _pixelHeight;
    private int _pixelStride;
    private bool _frameRequested;
    private bool _disposed;

    internal HeadlessSurface(HeadlessWindow window, WindowHandler handler, double width, double height, double scale)
    {
        _window = window;
        _handler = handler;
        _width = width;
        _height = height;
        _scale = scale > 0 ? scale : 1.0;
    }

    public SurfaceNative Native => default;
    public bool FrameRequested => _frameRequested;
    public int PresentedFrames { get; private set; }
    public Cursor LastCursor { get; private set; } = Cursor.Default;
    public TextInputState LastTextInput { get; private set; } = TextInputState.Inactive;
    public IAccessibilityTree? AccessibilityTree { get; private set; }

    /// <summary>Last presented premultiplied BGRA8888 pixel buffer.</summary>
    public ReadOnlySpan<byte> LastBgraPixels => _pixels.AsSpan(0, _pixelStride * _pixelHeight);
    public int LastPixelWidth => _pixelWidth;
    public int LastPixelHeight => _pixelHeight;
    public int LastPixelStride => _pixelStride;

    public SurfaceSize Size() => new(_width, _height, _scale);
    public double RefreshRate() => 60.0;

    public void RequestFrame()
    {
        if (!_disposed) _frameRequested = true;
    }

    public void PresentPixels(ReadOnlySpan<byte> pixels, int stride, int width, int height)
    {
        if (width <= 0 || height <= 0 || stride <= 0) return;
        int needed = stride * height;
        if (_pixels.Length < needed) _pixels = new byte[needed];
        pixels[..Math.Min(pixels.Length, needed)].CopyTo(_pixels);
        _pixelWidth = width;
        _pixelHeight = height;
        _pixelStride = stride;
    }

    public void MarkPresented() => PresentedFrames++;
    public void SetTextInput(in TextInputState state) => LastTextInput = state;
    public void SetCursor(Cursor cursor) => LastCursor = cursor;
    public void SetAccessibility(IAccessibilityTree? tree) => AccessibilityTree = tree;

    internal void SetSize(double width, double height)
    {
        _width = width;
        _height = height;
    }

    internal void SetScale(double scale)
    {
        if (scale > 0) _scale = scale;
    }

    /// <summary>Delivers a <see cref="SurfaceEvent"/> directly to the attached <see cref="WindowHandler"/>.</summary>
    public bool DeliverEvent(SurfaceEvent e) => !_disposed && !_window.IsClosed && _handler.SurfaceEvent(e);

    /// <summary>Delivers a <see cref="SurfaceEventKind.Frame"/> event immediately.</summary>
    public void DeliverFrame()
    {
        if (_disposed || _window.IsClosed) return;
        _frameRequested = false;
        _handler.SurfaceEvent(new SurfaceEvent { Kind = SurfaceEventKind.Frame, Paced = false });
    }

    public void Dispose()
    {
        _disposed = true;
        _frameRequested = false;
        AccessibilityTree = null;
    }
}

public sealed class HeadlessTheme(bool isDark = true) : ITheme
{
    public bool IsDark { get; set; } = isDark;
}

public sealed class HeadlessFileDialogs : IFileDialogs
{
    private readonly Queue<string?> _openResults = new();
    private readonly Queue<string?> _saveResults = new();

    public Func<string, string, string?>? OpenHandler { get; set; }
    public Func<string, string, string, string?>? SaveHandler { get; set; }
    public List<string> OpenCalls { get; } = [];
    public List<string> SaveCalls { get; } = [];

    public void EnqueueOpenResult(string? path) => _openResults.Enqueue(path);
    public void EnqueueSaveResult(string? path) => _saveResults.Enqueue(path);

    public string? OpenFile(IWindow? owner = null, string title = "Open", string filter = "All Files (*.*)|*.*")
    {
        OpenCalls.Add(title);
        if (_openResults.Count > 0) return _openResults.Dequeue();
        return OpenHandler?.Invoke(title, filter);
    }

    public string? SaveFile(IWindow? owner = null, string title = "Save", string defaultFileName = "", string filter = "All Files (*.*)|*.*")
    {
        SaveCalls.Add(title);
        if (_saveResults.Count > 0) return _saveResults.Dequeue();
        return SaveHandler?.Invoke(title, defaultFileName, filter);
    }
}

public sealed class HeadlessNotifications : INotificationCenter
{
    public bool IsSupported => true;
    public event Action<string>? Clicked;
    public List<Notification> Delivered { get; } = [];

    public bool Show(Notification notification)
    {
        Delivered.Add(notification);
        return true;
    }

    public void Remove(string id) => Delivered.RemoveAll(n => n.Id == id);
    public void RemoveAll() => Delivered.Clear();

    /// <summary>Simulates the user clicking a delivered OS notification.</summary>
    public void SimulateClick(string id) => Clicked?.Invoke(id);
}

public sealed class HeadlessAppIcon : IAppIcon
{
    public string? Badge { get; private set; }
    public AppIconProgressState ProgressState { get; private set; }
    public double ProgressValue { get; private set; }
    public int AttentionRequests { get; private set; }
    public int IconWidth { get; private set; }
    public int IconHeight { get; private set; }

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height)
    {
        IconWidth = width;
        IconHeight = height;
    }

    public void SetBadge(string? label) => Badge = label;
    public void SetProgress(AppIconProgressState state, double value = 0.0) { ProgressState = state; ProgressValue = value; }
    public void RequestAttention(AttentionKind kind = AttentionKind.Informational) => AttentionRequests++;
    public void CancelAttention() { }
}

public sealed class HeadlessAppMenu : IAppMenu
{
    public bool IsSupported => true;
    public AppMenuGroup[] Menus { get; private set; } = [];
    public void SetMenuBar(params AppMenuGroup[] menus) => Menus = menus ?? [];
    public void Clear() => Menus = [];
}

public sealed class HeadlessTrayIcon : ITrayIcon
{
    private readonly Action? _onClick;
    private readonly Action? _onRightClick;

    internal HeadlessTrayIcon(string tooltip, Action? onClick, Action? onRightClick)
    {
        Tooltip = tooltip;
        _onClick = onClick;
        _onRightClick = onRightClick;
    }

    public bool Visible { get; set; } = true;
    public string Tooltip { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Badge { get; private set; }
    public TrayMenuItem[] MenuItems { get; private set; } = [];
    public List<(string Title, string Text)> Balloons { get; } = [];
    public bool IsDisposed { get; private set; }

    public event Action? Clicked;
    public event Action? RightClicked;

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height, bool templateOnMacOS = false) { }
    public void SetBadge(string? label) => Badge = label;
    public void SetMenu(params TrayMenuItem[] items) => MenuItems = items ?? [];
    public void ShowBalloon(string title, string text) => Balloons.Add((title, text));

    public void SimulateClick() { _onClick?.Invoke(); Clicked?.Invoke(); }
    public void SimulateRightClick() { _onRightClick?.Invoke(); RightClicked?.Invoke(); }
    public void Dispose() { IsDisposed = true; Visible = false; }
}

public sealed class HeadlessImageDecoder : IImageDecoder
{
    public Func<ReadOnlySpan<byte>, DecodedImage>? CustomDecoder { get; set; }

    public DecodedImage Decode(ReadOnlySpan<byte> bytes)
    {
        if (CustomDecoder is not null) return CustomDecoder(bytes);
        return default;
    }

    public DecodedImage DecodeFile(string path) =>
        File.Exists(path) ? Decode(File.ReadAllBytes(path)) : default;
}
