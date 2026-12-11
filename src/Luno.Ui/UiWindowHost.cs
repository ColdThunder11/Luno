// Pluggable surface renderer abstraction and WindowHandler host connecting
// Luno.Ui to any Luno.Platform window/surface without hardcoding Vulkan.

using System;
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

/// <summary>Built-in CPU surface renderer backed by <see cref="RasterRenderer"/>.</summary>
public sealed class CpuSurfaceRenderer(ISurface surface) : ISurfaceRenderer
{
    private readonly RasterRenderer _raster = new();
    private RasterImage? _image;

    public string Name => "cpu (Luno.Raster)";
    public RasterImage? LastFrame => _image;

    public void InvalidateSize() { }

    public bool Render(Scene.Scene scene)
    {
        if (scene.Width <= 0 || scene.Height <= 0) return false;
        if (_image is null || _image.Width != scene.Width || _image.Height != scene.Height)
        {
            _image = new RasterImage(scene.Width, scene.Height);
        }
        _raster.Render(_image, scene);
        surface.PresentPixels(_image.Pixels, _image.Stride, _image.Width, _image.Height);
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
    private readonly string? _savePngPath;

    private IWindow? _window;
    private ISurfaceRenderer? _renderer;
    private string _rendererName = "uninitialized";
    private bool _rendererInitTried;
    private bool _savedPng;

    public UiTree Tree { get; }
    public int FramesDrawn { get; private set; }
    public string RendererName => _renderer?.Name ?? _rendererName;

    public event Action<IWindow>? Ready;
    public event Action? FramePresented;

    public UiWindowHost(
        Func<Element> buildView,
        ITextEngine? textEngine = null,
        Theme? initialTheme = null,
        Signal<Theme>? themeSignal = null,
        IClipboard? clipboard = null,
        Func<ISurface, ISurfaceRenderer?>? gpuRendererFactory = null,
        string? savePngPath = null)
    {
        _gpuFactory = gpuRendererFactory;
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

    public override void Closed()
    {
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
        Tree.Paint(_scene, widthDip, heightDip, scale);

        if (_renderer!.Render(_scene))
        {
            surface.MarkPresented();
            FramesDrawn++;
            FramePresented?.Invoke();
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
