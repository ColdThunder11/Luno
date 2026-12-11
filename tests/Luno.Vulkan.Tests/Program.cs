// The Vulkan bindings against the machine's loader and GPU.

using Luno.Testing;
using Luno.Vulkan.Tests;

Test.Run("layouts", LayoutTests.Layouts);
Test.Run("pick device follows Vulkan's order", PickTests.PickDeviceFollowsVulkanOrder);
Test.Run("GpuInstance matches shader.glsl layout", M1Tests.GpuInstanceLayout);
Test.Run("embedded SPIR-V shaders and delta", M1Tests.EmbeddedShadersAndDelta);
Test.Run("SPIR-V word delta patch", M1Tests.DeltaPatchRoundTrip);
Test.Run("MemoryBlock free-list coalescing", M1Tests.MemoryBlockCoalescing);
Test.Run("[Platform] loader", PlatformTests.Load);
Test.Run("[Platform] the shared device", PlatformTests.SharedDevice);
Test.Run("[Platform] CPU vs Vulkan pixel parity", PixelParityTests.CompareAllScenes);
return Test.Exit();
