// The Vulkan bindings against the machine's loader and GPU.

using Luno.Testing;
using Luno.Vulkan.Tests;

Test.Run("layouts", LayoutTests.Layouts);
Test.Run("pick device follows Vulkan's order", PickTests.PickDeviceFollowsVulkanOrder);
Test.Run("[Platform] loader", PlatformTests.Load);
Test.Run("[Platform] the shared device", PlatformTests.SharedDevice);
return Test.Exit();
