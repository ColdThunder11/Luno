// Ported in spirit from MyGo (MIT), internal/gpu/vulkan/source.go & delta.go.
// Loads the ahead-of-time compiled SPIR-V shader modules embedded in Luno.Vulkan,
// and reconstructs the dual-source fragment shader from its compact word delta.

using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Luno.Vulkan.Shaders;

internal static partial class BuiltinShaders
{
    private static readonly Assembly ResourceAssembly = typeof(BuiltinShaders).Assembly;

    private static readonly Lazy<byte[]> VertexBytes = new(() => LoadBytes("Luno.Vulkan.Shaders.vertex.spv"));
    private static readonly Lazy<byte[]> FragmentBytes = new(() => LoadBytes("Luno.Vulkan.Shaders.fragment.spv"));
    private static readonly Lazy<byte[]> FragmentDualDeltaBytes = new(() => LoadBytes("Luno.Vulkan.Shaders.fragment_dual.delta"));
    private static readonly Lazy<byte[]> FragmentDualBytes = new(() => ApplyDelta(FragmentBytes.Value, FragmentDualDeltaBytes.Value));
    private static readonly Lazy<byte[]> PassVertexBytes = new(() => LoadBytes("Luno.Vulkan.Shaders.pass_vertex.spv"));
    private static readonly Lazy<byte[]> DownBytes = new(() => LoadBytes("Luno.Vulkan.Shaders.down.spv"));
    private static readonly Lazy<byte[]> BlurBytes = new(() => LoadBytes("Luno.Vulkan.Shaders.blur.spv"));
    private static readonly Lazy<byte[]> EffectStubBytes = new(() => LoadBytes("Luno.Vulkan.Shaders.effect_stub.spv"));

    public static ReadOnlySpan<byte> Vertex => VertexBytes.Value;
    public static ReadOnlySpan<byte> Fragment => FragmentBytes.Value;
    public static ReadOnlySpan<byte> FragmentDual => FragmentDualBytes.Value;
    public static ReadOnlySpan<byte> PassVertex => PassVertexBytes.Value;
    public static ReadOnlySpan<byte> Down => DownBytes.Value;
    public static ReadOnlySpan<byte> Blur => BlurBytes.Value;
    public static ReadOnlySpan<byte> EffectStub => EffectStubBytes.Value;

    public static string ShaderSource => LoadText("Luno.Vulkan.Shaders.shader.glsl");
    public static string EffectTemplate => LoadText("Luno.Vulkan.Shaders.effect.glsl");

    /// <summary>Assembles a custom effect's full Vulkan GLSL 4.50 fragment shader source.</summary>
    public static string BuildEffectSource(string effectGlsl)
    {
        string template = EffectTemplate.Replace("\r\n", "\n", StringComparison.Ordinal);
        string shader = ShaderSource.Replace("\r\n", "\n", StringComparison.Ordinal);
        const string marker = "\n// effect\n";
        int cut = template.IndexOf(marker, StringComparison.Ordinal);
        string head = cut >= 0 ? template[..cut] : template;
        string tail = cut >= 0 ? template[(cut + marker.Length)..] : string.Empty;
        return "#version 450\n#define EFFECT\n" + shader + "\n" + head + "\n" + effectGlsl + "\n" + tail;
    }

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

    private static string LoadText(string resourceName) => Encoding.UTF8.GetString(LoadBytes(resourceName));
}
