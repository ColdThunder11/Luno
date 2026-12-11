// Pluggable surface renderer abstraction and WindowHandler host connecting
// Luno.Ui to any Luno.Platform window/surface without hardcoding Vulkan.

using System;
using System.Threading;
using System.Threading.Tasks;
using Luno.Platform;
using Luno.Raster;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

/// <summary>Backend-agnostic surface renderer consumed by <see cref="UiWindowHost"/>.</summary>
public interface ISurfaceRenderer : IDisposable
{
    string Name { get; }
    void InvalidateSize();
    bool Render(Scene.Scene scene);
}

/// <summary>Built-in CPU surface renderer backed by <see cref="RasterRenderer"/> with incremental dirty-rect updates.</summary>
public sealed class CpuSurfaceRenderer(ISurface surface) : ISurfaceRenderer
{
    private readonly RasterRenderer _raster = new();
    private readonly Scene.Differ _differ = new();
    private RasterImage? _image;

    public string Name => "cpu (Luno.Raster)";
    public RasterImage? LastFrame => _image;

    public void InvalidateSize() => _differ.Invalidate();

    public bool Render(Scene.Scene scene)
    {
        if (scene.Width <= 0 || scene.Height <= 0) return false;
        bool fresh = _image is null || _image.Width != scene.Width || _image.Height != scene.Height;
        if (fresh)
        {
            _image = new RasterImage(scene.Width, scene.Height);
            _differ.Invalidate();
            _ = _differ.Diff(scene);
            _raster.Render(_image, scene);
        }
        else
        {
            (var rects, bool ok) = _differ.Diff(scene);
            if (!ok || (rects.Count > 0 && scene.Effects.Count > 0))
            {
                _raster.Render(_image!, scene);
            }
            else if (rects.Count > 0)
            {
                Luno.Core.IntRect merged = rects[0];
                for (int i = 1; i < rects.Count; i++) merged = merged.Union(rects[i]);
                if (!merged.Empty()) _raster.Render(_image!, scene, merged);
            }
        }
        _differ.Remember(scene);
        surface.PresentPixels(_image!.Pixels, _image.Stride, _image.Width, _image.Height);
        return true;
    }

    public void Dispose() { }
}

/// <summary>
/// Hosts a <see cref="UiTree"/> inside an <see cref="IWindow"/>. Uses event-driven
/// invalidation: frames are requested only when reactive state, input, or window size changes.
/// </summary>
public sealed class UiWindowHost : WindowHandler
{
    private readonly Scene.Scene _scene = new();
    private readonly Func<ISurface, ISurfaceRenderer?>? _gpuFactory;
    private readonly Action<Action>? _postToMain;
    private readonly string? _savePngPath;

    private IWindow? _window;
    private ISurfaceRenderer? _renderer;
    private string _rendererName = "uninitialized";
    private bool _rendererInitTried;
    private bool _savedPng;
    private int _wakeGeneration;

    public UiTree Tree { get; }
    public int FramesDrawn { get; private set; }
    public string RendererName => _renderer?.Name ?? _rendererName;

    public event Action<IWindow>? Ready;
    public event Action? FramePresented;
    public event Action<string[]>? FilesReceived;

    public UiWindowHost(
        Func<Element> buildView,
        ITextEngine? textEngine = null,
        Theme? initialTheme = null,
        Signal<Theme>? themeSignal = null,
        IClipboard? clipboard = null,
        Func<ISurface, ISurfaceRenderer?>? gpuRendererFactory = null,
        Action<Action>? postToMain = null,
        string? savePngPath = null)
    {
        _gpuFactory = gpuRendererFactory;
        _postToMain = postToMain;
        _savePngPath = savePngPath;
        Tree = new UiTree(buildView, textEngine, initialTheme, themeSignal, clipboard);
        Tree.DirtyChanged += OnTreeDirty;
        Tree.CursorChanged += OnCursorChanged;
        Tree.TextInputChanged += OnTextInputChanged;
    }

    public void Attach(IWindow window)
    {
        _window = window;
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
        Tree.Tick();
        Tree.Paint(_scene, widthDip, heightDip, scale);

        if (_renderer!.Render(_scene))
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

        if (_savePngPath is not null && !_savedPng)
        {
            _savedPng = true;
            if (_renderer is CpuSurfaceRenderer cpu && cpu.LastFrame is not null)
            {
                cpu.LastFrame.SavePng(_savePngPath);
            }
            else
            {
                var snap = new RasterImage(_scene.Width, _scene.Height);
                new RasterRenderer().Render(snap, _scene);
                snap.SavePng(_savePngPath);
            }
        }

        return false;
    }

    private void EnsureRenderer(ISurface surface)
    {
        if (_rendererInitTried) return;
        _rendererInitTried = true;

        if (_gpuFactory is not null)
        {
            try
            {
                _renderer = _gpuFactory(surface);
            }
            catch
            {
                _renderer = null;
            }
        }
        _renderer ??= new CpuSurfaceRenderer(surface);
        _rendererName = _renderer.Name;
    }
}
