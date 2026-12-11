// Ported from MyGo (MIT), internal/gpu/vulkan/pick_test.go.

using Luno.Testing;
using Luno.Vulkan.Interop;

namespace Luno.Vulkan.Tests;

internal static unsafe class PickTests
{
    private static Candidate LlvmPipe() => new() { Index = 0, Name = "llvmpipe (LLVM 19.1.7, 256 bits)", Kind = Vk.DeviceType.Cpu };
    private static Candidate Nvidia() => new() { Index = 1, Name = "NVIDIA GeForce RTX 3060 Laptop GPU", Kind = Vk.DeviceType.Discrete };
    private static Candidate Intel() => new() { Index = 2, Name = "Intel(R) Graphics (ADL GT2)", Kind = Vk.DeviceType.Integrated };

    /// <summary>Checks that the renderer draws on the first GPU Vulkan lists,
    /// whatever its kind: on a laptop whose loader lists its NVIDIA GPU
    /// first, a frame drawn on the Intel one crosses GPUs.</summary>
    internal static void PickDeviceFollowsVulkanOrder()
    {
        (string Name, Func<List<Candidate>> Devices, string Pick, bool Software, int Want)[] cases =
        [
            ("discrete listed first", () => [Nvidia(), Intel()], "", false, 1),
            ("integrated listed first", () => [Intel(), Nvidia()], "", false, 2),
            ("a CPU listed first", All, "", false, 1),
            ("a CPU listed first, with software", All, "", true, 1),
            ("a CPU alone", () => [LlvmPipe()], "", false, -1),
            ("a CPU alone, with software", () => [LlvmPipe()], "", true, 0),
            ("the first unusable", UnusableFirst, "", false, 2),
            ("by name", All, "intel", false, 2),
            ("by index", All, "2", false, 2),
        ];
        foreach (var (name, devices, pick, software, want) in cases)
        {
            Test.Run("  " + name, () => Pick(devices(), pick, software, want));
        }

        // A device none is named is an error of its own: the app asked for it,
        // and must hear that there is none, not fall back to the CPU.
        Test.Run("  a device none is named", () =>
        {
            try
            {
                PickDevice.Pick(All(), "radeon", false);
            }
            catch (NoGpuException e)
            {
                Assert.Fail("said no GPU: " + e.Message);
            }
            catch (VkException e)
            {
                Assert.True(e.Message.Contains("LUNO_GPU_DEVICE", StringComparison.Ordinal), e.Message);
                return;
            }
            Assert.Fail("picked a device none is named");
        });
    }

    private static List<Candidate> All() => [LlvmPipe(), Nvidia(), Intel()];

    private static List<Candidate> UnusableFirst()
    {
        List<Candidate> devices = [Nvidia(), Intel()];
        devices[0].Unusable = "no dynamic rendering";
        return devices;
    }

    /// <summary>Picks, and checks the index picked: -1 for no GPU.</summary>
    private static void Pick(List<Candidate> candidates, string pick, bool software, int want)
    {
        Candidate? chosen = null;
        string? failure = null;
        try
        {
            chosen = PickDevice.Pick(candidates, pick, software);
        }
        catch (NoGpuException e)
        {
            failure = e.Message;
        }
        if (want < 0)
        {
            Assert.NotNull(failure, chosen == null ? "" : $"picked device {chosen.Index} ({chosen.Name}); want no GPU");
            return;
        }
        Assert.Null(failure, failure ?? "");
        Assert.Equal(want, chosen?.Index ?? -1);
    }
}
