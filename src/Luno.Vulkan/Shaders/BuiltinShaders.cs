// Loads the ahead-of-time compiled SPIR-V shader modules embedded in Luno.Vulkan,
// and reconstructs the dual-source fragment shader from its compact word delta.

using System.Reflection;
using System.Runtime.InteropServices;

namespace Luno.Vulkan.Shaders;

internal static partial class BuiltinShaders
{
    private static readonly Assembly ResourceAssembly = typeof(BuiltinShaders).Assembly;

    private static byte[]? _vertex;
    private static byte[]? _fragment;
    private static byte[]? _fragmentDual;
    private static byte[]? _passVertex;
    private static byte[]? _down;
    private static byte[]? _blur;

    public static ReadOnlySpan<byte> Vertex => _vertex ??= LoadBytes("Luno.Vulkan.Shaders.vertex.spv");
    public static ReadOnlySpan<byte> Fragment => _fragment ??= LoadBytes("Luno.Vulkan.Shaders.fragment.spv");
    public static ReadOnlySpan<byte> FragmentDual => _fragmentDual ??= ApplyDelta(Fragment, LoadBytes("Luno.Vulkan.Shaders.fragment_dual.delta"));
    public static ReadOnlySpan<byte> PassVertex => _passVertex ??= LoadBytes("Luno.Vulkan.Shaders.pass_vertex.spv");
    public static ReadOnlySpan<byte> Down => _down ??= LoadBytes("Luno.Vulkan.Shaders.down.spv");
    public static ReadOnlySpan<byte> Blur => _blur ??= LoadBytes("Luno.Vulkan.Shaders.blur.spv");

    /// <summary>Applies a [keep, drop, insertCount, inserted...] word delta to a SPIR-V module.</summary>
    internal static byte[] ApplyDelta(ReadOnlySpan<byte> baseBytes, ReadOnlySpan<byte> deltaBytes)
    {
        ReadOnlySpan<uint> baseWords = MemoryMarshal.Cast<byte, uint>(baseBytes);
        ReadOnlySpan<uint> deltaWords = MemoryMarshal.Cast<byte, uint>(deltaBytes);

        // First pass: exact output word count so we allocate once.
        int outWords = 0;
        int bi = 0;
        int di = 0;
        while (di + 3 <= deltaWords.Length)
        {
            int keep = (int)deltaWords[di];
            int drop = (int)deltaWords[di + 1];
            int ins = (int)deltaWords[di + 2];
            outWords += keep + ins;
            bi += keep + drop;
            di += 3 + ins;
        }
        outWords += baseWords.Length - bi;

        byte[] result = new byte[outWords * 4];
        Span<uint> dst = MemoryMarshal.Cast<byte, uint>(result.AsSpan());

        int wi = 0;
        bi = 0;
        di = 0;
        while (di + 3 <= deltaWords.Length)
        {
            int keep = (int)deltaWords[di];
            int drop = (int)deltaWords[di + 1];
            int ins = (int)deltaWords[di + 2];
            baseWords.Slice(bi, keep).CopyTo(dst.Slice(wi, keep));
            wi += keep;
            bi += keep + drop;
            deltaWords.Slice(di + 3, ins).CopyTo(dst.Slice(wi, ins));
            wi += ins;
            di += 3 + ins;
        }
        baseWords[bi..].CopyTo(dst[wi..]);
        return result;
    }

    private static byte[] LoadBytes(string resourceName)
    {
        using Stream stream = ResourceAssembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded shader resource '{resourceName}'.");
        byte[] buffer = new byte[stream.Length];
        stream.ReadExactly(buffer);
        return buffer;
    }
}
