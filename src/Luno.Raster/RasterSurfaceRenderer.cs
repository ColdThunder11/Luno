// Standalone CPU software surface rendering backend implementing ISurfaceRenderer.
// Uses RasterRenderer + Scene.Differ incremental dirty-rect updates, matching the exact
// surface renderer lifecycle of VulkanSurfaceRenderer and MetalSurfaceRenderer.

using Luno.Core;
using Luno.Platform;
using Luno.Scene;

namespace Luno.Raster;

/// <summary>CPU software rendering backend backed by <see cref="RasterRenderer"/> with incremental dirty-rect repaint.</summary>
public sealed class RasterSurfaceRenderer(ISurface surface) : ISurfaceRenderer
{
    private readonly RasterRenderer _raster = new();
    private readonly Differ _differ = new();
    private RasterImage? _image;

    public string Name => "CPU (Luno.Raster)";
    public RasterImage? LastFrame => _image;

    public static RasterSurfaceRenderer Create(ISurface surface) => new(surface);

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
                IntRect merged = rects[0];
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
