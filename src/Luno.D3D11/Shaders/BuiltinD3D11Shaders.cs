// Loads ahead-of-time compiled DXBC SM5.0 shader bytecode embedded in Luno.D3D11.
// Zero runtime d3dcompiler_47.dll dependency and zero startup shader compilation cost.

using System;
using System.IO;
using System.Reflection;

namespace Luno.D3D11.Shaders;

internal static class BuiltinD3D11Shaders
{
    private static readonly Assembly ResourceAssembly = typeof(BuiltinD3D11Shaders).Assembly;

    private static byte[]? _vertex;
    private static byte[]? _fragment;
    private static byte[]? _fragmentPlain;
    private static byte[]? _fragmentDual;
    private static byte[]? _passVertex;
    private static byte[]? _clear;
    private static byte[]? _down;
    private static byte[]? _blur;

    public static ReadOnlySpan<byte> Vertex => _vertex ??= Load("Luno.D3D11.Shaders.vertex.cso");
    public static ReadOnlySpan<byte> Fragment => _fragment ??= Load("Luno.D3D11.Shaders.fragment.cso");
    public static ReadOnlySpan<byte> FragmentPlain => _fragmentPlain ??= Load("Luno.D3D11.Shaders.fragment_plain.cso");
    public static ReadOnlySpan<byte> FragmentDual => _fragmentDual ??= Load("Luno.D3D11.Shaders.fragment_dual.cso");
    public static ReadOnlySpan<byte> PassVertex => _passVertex ??= Load("Luno.D3D11.Shaders.pass_vertex.cso");
    public static ReadOnlySpan<byte> Clear => _clear ??= Load("Luno.D3D11.Shaders.clear.cso");
    public static ReadOnlySpan<byte> Down => _down ??= Load("Luno.D3D11.Shaders.down.cso");
    public static ReadOnlySpan<byte> Blur => _blur ??= Load("Luno.D3D11.Shaders.blur.cso");

    private static byte[] Load(string name)
    {
        using Stream stream = ResourceAssembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded DXBC shader resource '{name}'.");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
