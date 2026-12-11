// Embedded Metal Shading Language source (compiled via MTLDevice newLibraryWithSource:options:error:).

using System;
using System.IO;

namespace Luno.Metal;

/// <summary>Provides the embedded Metal Shading Language source matching Luno.Gpu's 224-byte GpuInstance layout.</summary>
public static class BuiltinMetalShaders
{
    private static readonly Lazy<string> LazySource = new(LoadSource);

    public static string Source => LazySource.Value;

    private static string LoadSource()
    {
        using Stream? stream = typeof(BuiltinMetalShaders).Assembly.GetManifestResourceStream("Luno.Metal.Shaders.shader.metal");
        if (stream is null)
        {
            throw new InvalidOperationException("luno.metal: embedded shader.metal resource not found");
        }
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
