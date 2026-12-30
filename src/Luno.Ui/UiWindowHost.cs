// Renderer-agnostic WindowHandler host connecting Luno.Ui to any Luno.Platform window/surface
// and any pluggable ISurfaceRenderer backend (Luno.Vulkan, Luno.Metal, or Luno.Raster CPU).

using System;
using System.Threading;
using Luno.Platform;
using Luno.Reactive;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

/// <summary>
/// Hosts a <see cref="UiTree"/> inside an <see cref="IWindow"/>. Uses event-driven
/// invalidation: frames are requested only when reactive state, input, or window size changes.
/// Completely decoupled from concrete rendering backends (Vulkan, Metal, CPU).
/// </summary>
public sealed class UiWindowHost : WindowHandler
{
    private readonly Scene.Scene[] _scenes = [new(), new()];
    private int _sceneIndex;
    private readonly Func<ISurface, ISurfaceRenderer> _rendererFactory;
    private readonly Func<ISurface, ISurfaceRenderer>? _fallbackRendererFactory;
    private readonly Action<Action>? _postToMain;
    private readonly object _timerGate = new();

    private IWindow? _window;
    private ISurfaceRenderer? _renderer;
    private Timer? _wakeTimer;
    private DipSize _baseMinSize;
    private DipSize _lastAppliedMinSize;
    private ulong _lastMinSizeLayoutVersion = ulong.MaxValue;
    private bool _minSizeSyncPending;
    private bool? _autoMinSize;
    private string _rendererName = "uninitialized";
    private bool _rendererInitTried;
    private bool _closed;

    public UiTree Tree { get; }
    public int FramesDrawn { get; private set; }
    public string RendererName => _renderer?.Name ?? _rendererName;

    /// <summary>Reactive signal tracking whether the hosted native window is currently maximized.</summary>
    public Signal<bool> MaximizedState { get; }

    /// <summary>Reactive signal tracking whether the hosted native window is currently active/focused.</summary>
    public Signal<bool> ActiveState { get; }

    /// <summary>
    /// Controls automatic window minimum-size enforcement derived from content layout:
    /// <see langword="null"/> (default) enforces automatically when any visible control uses <see cref="Element.NoEllipsis"/>;
    /// <see langword="true"/> always enforces content minimum size; <see langword="false"/> disables automatic enforcement.
    /// </summary>
    public bool? AutoMinSize
    {
        get => _autoMinSize;
        set
        {
            if (_autoMinSize == value) return;
            _autoMinSize = value;
            _lastMinSizeLayoutVersion = ulong.MaxValue;
        }
    }

    /// <summary>Optional handler invoked before closing the window; returning false vetoes destruction (e.g. hide to tray).</summary>
    public Func<bool>? ShouldCloseHandler { get; set; }

    public event Action<IWindow>? Ready;
    public event Action? FramePresented;
    public event Action<string[]>? FilesReceived;
    public event Action? ClosedEvent;

    public UiWindowHost(
        Func<Element> buildView,
        Func<ISurface, ISurfaceRenderer> rendererFactory,
        ITextEngine? textEngine = null,
        Theme? initialTheme = null,
        Signal<Theme>? themeSignal = null,
        IClipboard? clipboard = null,
        Action<Action>? postToMain = null,
        Func<ISurface, ISurfaceRenderer>? fallbackRendererFactory = null,
        Signal<bool>? maximizedState = null,
        Signal<bool>? activeState = null)
    {
        _rendererFactory = rendererFactory ?? throw new ArgumentNullException(nameof(rendererFactory));
        _fallbackRendererFactory = fallbackRendererFactory;
        _postToMain = postToMain;
        MaximizedState = maximizedState ?? Views.State(false);
        ActiveState = activeState ?? Views.State(true);
        Tree = new UiTree(buildView, textEngine, initialTheme, themeSignal, clipboard);
        Tree.DirtyChanged += OnTreeDirty;
        Tree.CursorChanged += OnCursorChanged;
        Tree.TextInputChanged += OnTextInputChanged;
    }

    public void Attach(IWindow window)
    {
        _window = window;
        _baseMinSize = window.MinSize;
        _lastAppliedMinSize = _baseMinSize;
        MaximizedState.Set(window.IsMaximized);
        Tree.AccessibilityInternal.WindowTitle = window.Title;
        window.Surface?.SetAccessibility(Tree.Accessibility);
        Tree.DragDrop.StartNative = paths => window.Surface?.BeginFileDrag(paths) == true;
        SyncAutoMinSize(deferApply: false);
        Ready?.Invoke(window);
        window.Show();
        window.Surface?.RequestFrame();
    }

    private void SyncAutoMinSize(bool deferApply)
    {
        if (_window is not { } win || _closed || _autoMinSize == false) return;
        ulong layoutVer = Tree.LayoutVersion;
        if (layoutVer == _lastMinSizeLayoutVersion) return;
        _lastMinSizeLayoutVersion = layoutVer;

        (float minW, float minH) = Tree.ComputeMinContentSize(out bool hasNoEllipsis);
        double targetW, targetH;
        if (_autoMinSize != true && !hasNoEllipsis)
        {
            targetW = _baseMinSize.Width;
            targetH = _baseMinSize.Height;
        }
        else
        {
            double cw = float.IsFinite(minW) && minW > 0f ? Math.Ceiling(minW) : 0.0;
            double ch = float.IsFinite(minH) && minH > 0f ? Math.Ceiling(minH) : 0.0;
            targetW = Math.Max(_baseMinSize.Width, cw);
            targetH = Math.Max(_baseMinSize.Height, ch);
        }

        if (Math.Abs(targetW - _lastAppliedMinSize.Width) >= 1.0 || Math.Abs(targetH - _lastAppliedMinSize.Height) >= 1.0)
        {
            _lastAppliedMinSize = new DipSize(targetW, targetH);
            if (deferApply && _postToMain is not null)
            {
                if (!_minSizeSyncPending)
                {
                    _minSizeSyncPending = true;
                    _postToMain(() =>
                    {
                        _minSizeSyncPending = false;
                        if (!_closed && _window is { } w)
                        {
                            w.MinSize = _lastAppliedMinSize;
                        }
                    });
                }
            }
            else
            {
                win.MinSize = _lastAppliedMinSize;
            }
        }
    }

    private void OnTreeDirty() => _window?.Surface?.RequestFrame();
    private void OnCursorChanged(Cursor cursor) => _window?.Surface?.SetCursor(cursor);
    private void OnTextInputChanged(TextInputState state) => _window?.Surface?.SetTextInput(in state);

    public override bool ShouldClose() => ShouldCloseHandler?.Invoke() ?? true;

    public override void Resized()
    {
        _renderer?.InvalidateSize();
        _window?.Surface?.RequestFrame();
    }

    public override void Maximized() => MaximizedState.Set(true);
    public override void Unmaximized() => MaximizedState.Set(false);
    public override void Focused() => ActiveState.Set(true);
    public override void Blurred() => ActiveState.Set(false);

    public override void FilesDropped(string[] paths) => FilesReceived?.Invoke(paths);

    public override void FilesDropped(string[] paths, double x, double y)
    {
        if (!Tree.DragDrop.Drop(new DragData(Files: paths), (float)x, (float)y)) FilesDropped(paths);
    }

    public override void Closed()
    {
        _closed = true;
        _window?.Surface?.SetAccessibility(null);
        lock (_timerGate)
        {
            _wakeTimer?.Dispose();
            _wakeTimer = null;
        }
        Tree.DirtyChanged -= OnTreeDirty;
        Tree.CursorChanged -= OnCursorChanged;
        Tree.TextInputChanged -= OnTextInputChanged;
        _renderer?.Dispose();
        _renderer = null;
        Tree.Dispose();
        ClosedEvent?.Invoke();
    }

    public override bool SurfaceEvent(SurfaceEvent e)
    {
        if (e.Kind == SurfaceEventKind.Resize)
        {
            _renderer?.InvalidateSize();
            _window?.Surface?.RequestFrame();
            return false;
        }

        if (e.Kind != SurfaceEventKind.Frame)
        {
            return Tree.DispatchEvent(e);
        }

        if (_window?.Surface is not { } surface)
        {
            return false;
        }

        SurfaceSize size = surface.Size();
        float scale = size.Scale > 0 ? (float)size.Scale : 1f;
        float widthDip = (float)size.Width;
        float heightDip = (float)size.Height;
        if (widthDip <= 0f || heightDip <= 0f)
        {
            return false;
        }

        EnsureRenderer(surface);
        if (_renderer is null)
        {
            return false;
        }

        Tree.Tick();
        Scene.Scene scene = _scenes[_sceneIndex];
        _sceneIndex ^= 1;
        Tree.Paint(scene, widthDip, heightDip, scale);

        if (RenderWithRecovery(surface, scene))
        {
            surface.MarkPresented();
            FramesDrawn++;
            FramePresented?.Invoke();
        }
        else if (_window is { IsMinimized: false })
        {
            // Render was skipped (e.g. swapchain recreate or CAMetalLayer nextDrawable exhausted).
            // UiPainter already cleared dirty flags, so force a clean full redraw on the next tick.
            _renderer?.InvalidateSize();
            surface.RequestFrame();
        }

        // Apply after rendering (deferred out of WM_PAINT when a main-thread dispatcher is present)
        // to avoid synchronous re-entrant WM_SIZE / WM_PAINT clobbering the frame we just painted.
        SyncAutoMinSize(deferApply: true);

        // Demand-driven animation scheduling: 0 idle frames and 0 timer allocations when at rest!
        if (Tree.HasActiveAnimations)
        {
            CancelWakeTimer();
            surface.RequestFrame();
        }
        else if (Tree.NextWakeDelaySeconds is { } delay && _postToMain is not null)
        {
            int delayMs = Math.Clamp((int)Math.Ceiling(delay * 1000.0), 10, 60_000);
            ScheduleWakeTimer(delayMs);
        }
        else
        {
            CancelWakeTimer();
        }

        return false;
    }

    private bool RenderWithRecovery(ISurface surface, Scene.Scene scene)
    {
        try
        {
            return _renderer!.Render(scene);
        }
        catch (SurfaceDeviceLostException)
        {
            // GPU device lost (driver reset / sleep-wake / GPU switch): try recreating primary renderer once,
            // then seamlessly fall back to CPU software renderer if configured.
            _renderer?.Dispose();
            _renderer = null;

            try
            {
                _renderer = _rendererFactory(surface);
                _rendererName = _renderer.Name;
                return _renderer.Render(scene);
            }
            catch
            {
                _renderer?.Dispose();
                _renderer = null;
                if (_fallbackRendererFactory is not null)
                {
                    _renderer = _fallbackRendererFactory(surface);
                    _rendererName = _renderer.Name;
                    return _renderer.Render(scene);
                }
                throw;
            }
        }
    }

    private void ScheduleWakeTimer(int delayMs)
    {
        lock (_timerGate)
        {
            if (_closed) return;
            _wakeTimer ??= new Timer(static state => ((UiWindowHost)state!).OnWakeTimerFired(), this, Timeout.Infinite, Timeout.Infinite);
            _wakeTimer.Change(delayMs, Timeout.Infinite);
        }
    }

    private void CancelWakeTimer()
    {
        lock (_timerGate)
        {
            _wakeTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    private void OnWakeTimerFired()
    {
        if (_closed) return;
        _postToMain?.Invoke(() =>
        {
            if (!_closed)
            {
                _window?.Surface?.RequestFrame();
            }
        });
    }

    private void EnsureRenderer(ISurface surface)
    {
        if (_rendererInitTried) return;
        _rendererInitTried = true;
        _renderer = _rendererFactory(surface);
        _rendererName = _renderer.Name;
    }
}
