// The Vulkan bindings against the machine's loader and GPU. They need a
// desktop session with a GPU, and skip where there is none.

using Luno.Testing;
using Luno.Vulkan.Interop;

namespace Luno.Vulkan.Tests;

internal static unsafe class PlatformTests
{
    /// <summary>vulkan-1.dll loads from the system directory, and its global
    /// functions resolve.</summary>
    internal static void Load()
    {
        if (Loader.Error is { } error)
        {
            Console.WriteLine("  skipped: " + error);
            return;
        }
        Version? version = VulkanStatus.LoaderVersion;
        Assert.NotNull(version);
        Console.WriteLine("  loader " + version + ", instance API " + (version!.Major > 1 || version.Minor >= 3 ? "1.3" : version.ToString(2)));
        Console.WriteLine(Indent(VulkanStatus.Describe()));
        void* create = Loader.Global("vkCreateInstance\0"u8);
        Assert.True(create != null, "the loader has no vkCreateInstance");
        Assert.True(Loader.Global("vkNoSuchFunction\0"u8) == null, "resolved a function that does not exist");
        Assert.Equal("VkResult -123", Loader.ResultName(-123));
        Assert.Equal("device lost", Loader.ResultName(-4));
    }

    /// <summary>The renderers share one device, with a queue and a memory
    /// type for what they upload; it goes with its last renderer.</summary>
    internal static void SharedDevice()
    {
        SharedDevice device;
        try
        {
            device = Devices.Acquire(false);
        }
        catch (NoGpuException e)
        {
            Assert.False(VulkanStatus.IsAvailable());
            Console.WriteLine("  skipped: " + e.Message);
            return;
        }
        try
        {
            Console.WriteLine($"  {device.Name}, Vulkan {device.Api >> 22}.{(device.Api >> 12) & 0x3FF}, queue family {device.Family}");
            Assert.True(device.Handle != 0, "no device");
            Assert.True(device.Queue != 0, "no queue");
            Assert.True(device.Api >= Vk.ApiVersion11, "Vulkan 1.0 alone");
            Assert.True(VulkanStatus.IsAvailable());
            Assert.Equal(1, device.Refs);
            Assert.True(device.MaxImage >= 4096, "max image " + device.MaxImage);
            Assert.True(device.Align >= 256 && (device.Align & (device.Align - 1)) == 0, "alignment " + device.Align);
            Assert.NotEqual(Guid.Empty, device.Uuid);

            // The same device again: one reference more.
            Assert.True(ReferenceEquals(device, Devices.Acquire(false)), "a second device was made");
            Assert.Equal(2, device.Refs);
            Devices.Release(device);

            // A memory the CPU can write, for the buffers the shaders read.
            uint hostVisible = Vk.MemoryProperty.HostVisible | Vk.MemoryProperty.HostCoherent;
            for (uint bits = 1; bits != 0 && bits < 1u << (int)device.Memory.TypeCount; bits <<= 1)
            {
                int type = device.MemoryType(bits, hostVisible, Vk.MemoryProperty.HostCached);
                if (type >= 0)
                {
                    Assert.Equal(hostVisible, device.Memory.Type(type).Flags & hostVisible);
                    Assert.True(type < device.Memory.TypeCount, "memory type " + type);
                }
            }
            Assert.Equal(-1, device.MemoryType(0, hostVisible, 0), "a memory type among none");
            device.WaitIdle();
        }
        finally
        {
            Devices.Release(device);
        }
    }

    private static string Indent(string text) => "  " + text.Replace("\n", "\n  ", StringComparison.Ordinal).TrimEnd();
}
