// Renderer-agnostic WindowHandler host connecting Luno.Ui to any Luno.Platform window/surface
// and any pluggable ISurfaceRenderer backend (Luno.Vulkan, Luno.Metal, or Luno.Raster CPU).

using System;
using System.Threading;
using System.Threading.Tasks;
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
    private readonly Scene.Scene _scene = new();
    private readonly Func<ISurface, ISurfaceRenderer> _rendererFactory;
    private readonly Action<Action>? _postToMain;

    private IWindow? _window;
    private ISurfaceRenderer? _renderer;
    private string _rendererName = "uninitialized";
    private bool _rendererInitTried;
    private int _wakeGeneration;

    public UiTree Tree { get; }
    public int FramesDrawn { get; private set; }
    public string RendererName => _renderer?.Name ?? _rendererName;

    public event Action<IWindow>? Ready;
    public event Action? FramePresented;
    public event Action<string[]>? FilesReceived;

    public UiWindowHost(
        Func<Element> buildView,
        Func<ISurface, ISurfaceRenderer> rendererFactory,
        ITextEngine? textEngine = null,
        Theme? initialTheme = null,
        Signal<Theme>? themeSignal = null,
        IClipboard? clipboard = null,
        Action<Action>? postToMain = null)
    {
        _rendererFactory = rendererFactory ?? throw new ArgumentNullException(nameof(rendererFactory));
        _postToMain = postToMain;
        Tree = new UiTree(buildView, textEngine, initialTheme, themeSignal, clipboard);
        Tree.DirtyChanged += OnTreeDirty;
        Tree.CursorChanged += OnCursorChanged;
        Tree.TextInputChanged += OnTextInputChanged;
    }

    public void Attach(IWindow window)
    {
        _window = window;
        Tree.DragDrop.StartNative = paths => window.Surface?.BeginFileDrag(paths) == true;
        Ready?.Invoke(window);
        window.Show();
        window.Surface?.RequestFrame();
    }

    private void OnTreeDirty() => _window?.Surface?.RequestFrame();
    private void OnCursorChanged(Cursor cursor) => _window?.Surface?.SetCursor(cursor);
    private void OnTextInputChanged(TextInputState state) => _window?.Surface?.SetTextInput(in state);

    public override void Resized()
    {
        _renderer?.InvalidateSize();
        _window?.Surface?.RequestFrame();
    }

    public override void FilesDropped(string[] paths) => FilesReceived?.Invoke(paths);

    public override void FilesDropped(string[] paths, double x, double y)
    {
        if (!Tree.DragDrop.Drop(new DragData(Files: paths), (float)x, (float)y)) FilesDropped(paths);
    }

    public override void Closed()
    {
        Interlocked.Increment(ref _wakeGeneration);
        Tree.DirtyChanged -= OnTreeDirty;
        Tree.CursorChanged -= OnCursorChanged;
        Tree.TextInputChanged -= OnTextInputChanged;
        _renderer?.Dispose();
        _renderer = null;
        Tree.Dispose();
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
        Tree.Paint(_scene, widthDip, heightDip, scale);

        if (_renderer.Render(_scene))
        {
            surface.MarkPresented();
            FramesDrawn++;
            FramePresented?.Invoke();
        }

        // Demand-driven animation scheduling: 0 idle frames when at rest!
        if (Tree.HasActiveAnimations)
        {
            surface.RequestFrame();
        }
        else if (Tree.NextWakeDelaySeconds is { } delay && _postToMain is not null)
        {
            int gen = Interlocked.Increment(ref _wakeGeneration);
            int delayMs = Math.Clamp((int)Math.Ceiling(delay * 1000.0), 10, 60_000);
            _ = Task.Delay(delayMs).ContinueWith(_ =>
            {
                if (Volatile.Read(ref _wakeGeneration) == gen)
                {
                    _postToMain(() => _window?.Surface?.RequestFrame());
                }
            }, TaskScheduler.Default);
        }

        return false;
    }

    private void EnsureRenderer(ISurface surface)
    {
        if (_rendererInitTried) return;
        _rendererInitTried = true;
        _renderer = _rendererFactory(surface);
        _rendererName = _renderer.Name;
    }
}
