// Backend-agnostic surface renderer contract implemented by all Luno rendering backends
// (Luno.Vulkan, Luno.Metal, and Luno.Raster CPU software backend).

using System;

namespace Luno.Scene;

/// <summary>Thrown by a GPU <see cref="ISurfaceRenderer"/> when the underlying graphics device or surface is lost and must be recreated or fallen back.</summary>
public sealed class SurfaceDeviceLostException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Renders a retained <see cref="Scene"/> to a platform surface.</summary>
public interface ISurfaceRenderer : IDisposable
{
    /// <summary>Human-readable backend name (e.g. "Vulkan (RTX 5070 Ti)", "Metal (Apple M3)", "CPU (Luno.Raster)").</summary>
    string Name { get; }

    /// <summary>Notifies the renderer that the target surface was resized or invalidated.</summary>
    void InvalidateSize();

    /// <summary>Renders and presents <paramref name="scene"/>. Returns true if a frame was presented.</summary>
    bool Render(Scene scene);
}
