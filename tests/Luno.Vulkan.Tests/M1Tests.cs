// Unit tests for M1 Vulkan infrastructure: GpuInstance layout, embedded SPIR-V
// shaders & Myers delta reconstruction, and MemoryBlock free-list coalescing.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Luno.Gpu;
using Luno.Testing;
using Luno.Vulkan.Memory;
using Luno.Vulkan.Shaders;

namespace Luno.Vulkan.Tests;

internal static class M1Tests
{
    private const uint SpirvMagic = 0x07230203;

    public static void GpuInstanceLayout()
    {
        Assert.Equal(224, Unsafe.SizeOf<GpuInstance>(), "GpuInstance size must match 14 * vec4 in shader.glsl ");
    }

    public static void EmbeddedShadersAndDelta()
    {
        AssertValidSpirv(BuiltinShaders.Vertex, "vertex.spv");
        AssertValidSpirv(BuiltinShaders.Fragment, "fragment.spv");
        AssertValidSpirv(BuiltinShaders.FragmentDual, "fragmentDual (patched)");
        AssertValidSpirv(BuiltinShaders.PassVertex, "pass_vertex.spv");
        AssertValidSpirv(BuiltinShaders.Down, "down.spv");
        AssertValidSpirv(BuiltinShaders.Blur, "blur.spv");

        Assert.False(BuiltinShaders.Fragment.SequenceEqual(BuiltinShaders.FragmentDual),
            "fragmentDual must differ from fragment");

        // Source GLSL and effect_stub.spv are verified from disk (not embedded in runtime DLL).
        string? shadersDir = FindShadersDirectory();
        if (shadersDir is not null)
        {
            AssertValidSpirv(File.ReadAllBytes(Path.Combine(shadersDir, "Compiled", "effect_stub.spv")), "effect_stub.spv");
            string glsl = File.ReadAllText(Path.Combine(shadersDir, "shader.glsl"))
                + File.ReadAllText(Path.Combine(shadersDir, "effect.glsl"));
            string normalized = glsl.Replace("\r\n", "\n", StringComparison.Ordinal);
            string actualSum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
            Assert.Equal(BuiltinShaders.ShaderSum, actualSum, "ShaderSum mismatch against GLSL sources ");
        }
    }

    private static string? FindShadersDirectory()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "src", "Luno.Vulkan", "Shaders");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    public static void DeltaPatchRoundTrip()
    {
        uint[] baseWords = [10, 20, 30, 40, 50, 60];
        // Keep 1 (10), drop 2 (20, 30), insert 3 (99, 98, 97); keep 1 (40), drop 1 (50), insert 0; trailing keep (60).
        uint[] deltaWords = [1, 2, 3, 99, 98, 97, 1, 1, 0];
        uint[] expected = [10, 99, 98, 97, 40, 60];

        byte[] patched = BuiltinShaders.ApplyDelta(
            MemoryMarshal.AsBytes(baseWords.AsSpan()),
            MemoryMarshal.AsBytes(deltaWords.AsSpan()));
        ReadOnlySpan<uint> got = MemoryMarshal.Cast<byte, uint>(patched);
        Assert.True(got.SequenceEqual(expected), "ApplyDelta output mismatch");
    }

    public static unsafe void MemoryBlockCoalescing()
    {
        var block = new MemoryBlock(memory: 1, size: 1024, memoryTypeIndex: 0, mappedPtr: null);
        Assert.Equal(1, block.FreeSpanCount, "initial free spans ");

        Assert.True(block.TryTake(100, 16, out ulong a), "take a");
        Assert.Equal(0UL, a, "a offset ");

        Assert.True(block.TryTake(100, 64, out ulong b), "take b aligned 64");
        Assert.Equal(128UL, b, "b aligned offset ");
        Assert.Equal(2, block.FreeSpanCount, "gap [100..128) + tail [228..1024) ");

        Assert.True(block.TryTake(16, 16, out ulong c), "take c fits into alignment gap");
        Assert.Equal(112UL, c, "c offset ");

        // Return in non-sequential order to exercise left, right, and both-side coalescing.
        block.Give(b, 100);
        block.Give(a, 100);
        block.Give(c, 16);

        Assert.Equal(0UL, block.Used, "used after returning all ");
        Assert.Equal(1, block.FreeSpanCount, "all spans must coalesce back into one ");

        Assert.True(block.TryTake(1024, 16, out ulong full), "full block reusable");
        Assert.Equal(0UL, full, "full offset ");
    }

    private static void AssertValidSpirv(ReadOnlySpan<byte> bytes, string name)
    {
        Assert.True(bytes.Length >= 20 && bytes.Length % 4 == 0, $"{name}: invalid length {bytes.Length}");
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        Assert.Equal(SpirvMagic, magic, $"{name} SPIR-V magic ");
    }
}
