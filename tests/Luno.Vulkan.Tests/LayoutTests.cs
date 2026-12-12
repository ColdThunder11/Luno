// Ported from MyGo (MIT), internal/gpu/vulkan/layout_test.go. The sizes and
// offsets wanted here are what a C compiler makes of Vulkan's headers on x64:
// MSVC against the Vulkan SDK's (tools/verify/vklayout.bat), and for the Xlib
// surface gcc against Vulkan-Headers (tools/verify/vklayout.sh).

using System.Runtime.InteropServices;
using Luno.Testing;
using Luno.Vulkan.Interop;

namespace Luno.Vulkan.Tests;

internal static unsafe class LayoutTests
{
    /// <summary>Checks the structs passed to Vulkan against Vulkan's own: the
    /// sizes, and the offsets the renderer fills by hand.</summary>
    internal static void Layouts()
    {
        if (sizeof(nint) != 8)
        {
            Assert.Fail("the layouts are those of 64-bit systems");
        }
        (string Name, int Got, int Want)[] sizes =
        [
            ("extent3D", sizeof(Extent3D), 12),
            ("offset3D", sizeof(Offset3D), 12),
            ("rect2D", sizeof(Rect2D), 16),
            ("viewport", sizeof(Viewport), 24),
            ("applicationInfo", sizeof(ApplicationInfo), 48),
            ("instanceCreateInfo", sizeof(InstanceCreateInfo), 64),
            ("deviceQueueCreateInfo", sizeof(DeviceQueueCreateInfo), 40),
            ("deviceCreateInfo", sizeof(DeviceCreateInfo), 72),
            ("physicalDeviceFeatures2", sizeof(PhysicalDeviceFeatures2), 240),
            ("dynamicRenderingFeatures", sizeof(DynamicRenderingFeatures), 24),
            ("demoteFeatures", sizeof(DemoteFeatures), 24),
            ("physicalDeviceProperties", sizeof(PhysicalDeviceProperties), 824),
            ("queueFamilyProperties", sizeof(QueueFamilyProperties), 24),
            ("memoryType", sizeof(MemoryType), 8),
            ("memoryHeap", sizeof(MemoryHeap), 16),
            ("physicalDeviceMemoryProperties", sizeof(PhysicalDeviceMemoryProperties), 520),
            ("extensionProperties", sizeof(ExtensionProperties), 260),
            ("memoryAllocateInfo", sizeof(MemoryAllocateInfo), 32),
            ("memoryRequirements", sizeof(MemoryRequirements), 24),
            ("mappedMemoryRange", sizeof(MappedMemoryRange), 40),
            ("bufferCreateInfo", sizeof(BufferCreateInfo), 56),
            ("imageCreateInfo", sizeof(ImageCreateInfo), 88),
            ("imageSubresourceRange", sizeof(ImageSubresourceRange), 20),
            ("imageSubresourceLayers", sizeof(ImageSubresourceLayers), 16),
            ("imageSubresource", sizeof(ImageSubresource), 12),
            ("imageViewCreateInfo", sizeof(ImageViewCreateInfo), 80),
            ("samplerCreateInfo", sizeof(SamplerCreateInfo), 80),
            ("shaderModuleCreateInfo", sizeof(ShaderModuleCreateInfo), 40),
            ("pipelineCacheCreateInfo", sizeof(PipelineCacheCreateInfo), 40),
            ("descriptorSetLayoutBinding", sizeof(DescriptorSetLayoutBinding), 24),
            ("descriptorSetLayoutCreateInfo", sizeof(DescriptorSetLayoutCreateInfo), 32),
            ("pushConstantRange", sizeof(PushConstantRange), 12),
            ("pipelineLayoutCreateInfo", sizeof(PipelineLayoutCreateInfo), 48),
            ("descriptorPoolSize", sizeof(DescriptorPoolSize), 8),
            ("descriptorPoolCreateInfo", sizeof(DescriptorPoolCreateInfo), 40),
            ("descriptorSetAllocateInfo", sizeof(DescriptorSetAllocateInfo), 40),
            ("descriptorImageInfo", sizeof(DescriptorImageInfo), 24),
            ("descriptorBufferInfo", sizeof(DescriptorBufferInfo), 24),
            ("writeDescriptorSet", sizeof(WriteDescriptorSet), 64),
            ("specializationMapEntry", sizeof(SpecializationMapEntry), 16),
            ("specializationInfo", sizeof(SpecializationInfo), 32),
            ("pipelineShaderStageCreateInfo", sizeof(PipelineShaderStageCreateInfo), 48),
            ("pipelineVertexInputStateCreateInfo", sizeof(PipelineVertexInputStateCreateInfo), 48),
            ("pipelineInputAssemblyStateCreateInfo", sizeof(PipelineInputAssemblyStateCreateInfo), 32),
            ("pipelineViewportStateCreateInfo", sizeof(PipelineViewportStateCreateInfo), 48),
            ("pipelineRasterizationStateCreateInfo", sizeof(PipelineRasterizationStateCreateInfo), 64),
            ("pipelineMultisampleStateCreateInfo", sizeof(PipelineMultisampleStateCreateInfo), 48),
            ("pipelineColorBlendAttachmentState", sizeof(PipelineColorBlendAttachmentState), 32),
            ("pipelineColorBlendStateCreateInfo", sizeof(PipelineColorBlendStateCreateInfo), 56),
            ("pipelineDynamicStateCreateInfo", sizeof(PipelineDynamicStateCreateInfo), 32),
            ("pipelineRenderingCreateInfo", sizeof(PipelineRenderingCreateInfo), 40),
            ("graphicsPipelineCreateInfo", sizeof(GraphicsPipelineCreateInfo), 144),
            ("commandPoolCreateInfo", sizeof(CommandPoolCreateInfo), 24),
            ("commandBufferAllocateInfo", sizeof(CommandBufferAllocateInfo), 32),
            ("commandBufferBeginInfo", sizeof(CommandBufferBeginInfo), 32),
            ("submitInfo", sizeof(SubmitInfo), 72),
            ("semaphoreCreateInfo", sizeof(SemaphoreCreateInfo), 24),
            ("fenceCreateInfo", sizeof(FenceCreateInfo), 24),
            ("memoryBarrier", sizeof(MemoryBarrier), 24),
            ("bufferMemoryBarrier", sizeof(BufferMemoryBarrier), 56),
            ("imageMemoryBarrier", sizeof(ImageMemoryBarrier), 72),
            ("bufferImageCopy", sizeof(BufferImageCopy), 56),
            ("imageCopy", sizeof(ImageCopy), 68),
            ("clearColorValue", sizeof(ClearColorValue), 16),
            ("clearAttachment", sizeof(ClearAttachment), 24),
            ("clearRect", sizeof(ClearRect), 24),
            ("renderingAttachmentInfo", sizeof(RenderingAttachmentInfo), 72),
            ("renderingInfo", sizeof(RenderingInfo), 72),
            ("subresourceLayout", sizeof(SubresourceLayout), 40),
            ("formatProperties", sizeof(FormatProperties), 12),
            ("formatProperties2", sizeof(FormatProperties2), 32),
            ("physicalDeviceImageFormatInfo2", sizeof(PhysicalDeviceImageFormatInfo2), 40),
            ("imageFormatProperties2", sizeof(ImageFormatProperties2), 48),
            ("win32SurfaceCreateInfoKHR", sizeof(Win32SurfaceCreateInfoKHR), 40),
            ("xlibSurfaceCreateInfoKHR", sizeof(XlibSurfaceCreateInfoKHR), 40),
            ("surfaceCapabilitiesKHR", sizeof(SurfaceCapabilitiesKHR), 52),
            ("surfaceFormatKHR", sizeof(SurfaceFormatKHR), 8),
            ("swapchainCreateInfoKHR", sizeof(SwapchainCreateInfoKHR), 104),
            ("presentInfoKHR", sizeof(PresentInfoKHR), 64),
        ];
        foreach (var (name, got, want) in sizes)
        {
            if (got != want)
            {
                Assert.Fail($"{name} is {got} bytes, Vulkan's {want}");
            }
        }

        // Where Vulkan reads what the renderer writes through a pointer.
        (string What, long Got, int Want)[] offsets =
        [
            (nameof(PhysicalDeviceFeatures2.Features), Marshal.OffsetOf<PhysicalDeviceFeatures2>(nameof(PhysicalDeviceFeatures2.Features)), 16),
            (nameof(PhysicalDeviceMemoryProperties.Types), Marshal.OffsetOf<PhysicalDeviceMemoryProperties>(nameof(PhysicalDeviceMemoryProperties.Types)), 4),
            (nameof(PhysicalDeviceMemoryProperties.Heap0), Marshal.OffsetOf<PhysicalDeviceMemoryProperties>(nameof(PhysicalDeviceMemoryProperties.Heap0)), 264),
            (nameof(SpecializationInfo.Data), Marshal.OffsetOf<SpecializationInfo>(nameof(SpecializationInfo.Data)), 24),
            (nameof(RenderingAttachmentInfo.Clear), Marshal.OffsetOf<RenderingAttachmentInfo>(nameof(RenderingAttachmentInfo.Clear)), 52),
            (nameof(ImageMemoryBarrier.OldLayout), Marshal.OffsetOf<ImageMemoryBarrier>(nameof(ImageMemoryBarrier.OldLayout)), 24),
            (nameof(ImageMemoryBarrier.SrcFamily), Marshal.OffsetOf<ImageMemoryBarrier>(nameof(ImageMemoryBarrier.SrcFamily)), 32),
            (nameof(BufferMemoryBarrier.SrcFamily), Marshal.OffsetOf<BufferMemoryBarrier>(nameof(BufferMemoryBarrier.SrcFamily)), 24),
            (nameof(SwapchainCreateInfoKHR.ImageExtent), Marshal.OffsetOf<SwapchainCreateInfoKHR>(nameof(SwapchainCreateInfoKHR.ImageExtent)), 44),
            (nameof(SwapchainCreateInfoKHR.PresentMode), Marshal.OffsetOf<SwapchainCreateInfoKHR>(nameof(SwapchainCreateInfoKHR.PresentMode)), 88),
            (nameof(SwapchainCreateInfoKHR.OldSwapchain), Marshal.OffsetOf<SwapchainCreateInfoKHR>(nameof(SwapchainCreateInfoKHR.OldSwapchain)), 96),
            (nameof(Win32SurfaceCreateInfoKHR.Instance), Marshal.OffsetOf<Win32SurfaceCreateInfoKHR>(nameof(Win32SurfaceCreateInfoKHR.Instance)), 24),
            (nameof(Win32SurfaceCreateInfoKHR.Window), Marshal.OffsetOf<Win32SurfaceCreateInfoKHR>(nameof(Win32SurfaceCreateInfoKHR.Window)), 32),
            (nameof(XlibSurfaceCreateInfoKHR.Dpy), Marshal.OffsetOf<XlibSurfaceCreateInfoKHR>(nameof(XlibSurfaceCreateInfoKHR.Dpy)), 24),
            (nameof(XlibSurfaceCreateInfoKHR.Window), Marshal.OffsetOf<XlibSurfaceCreateInfoKHR>(nameof(XlibSurfaceCreateInfoKHR.Window)), 32),
            (nameof(PresentInfoKHR.Results), Marshal.OffsetOf<PresentInfoKHR>(nameof(PresentInfoKHR.Results)), 56),
            (nameof(WriteDescriptorSet.Image), Marshal.OffsetOf<WriteDescriptorSet>(nameof(WriteDescriptorSet.Image)), 40),
            (nameof(WriteDescriptorSet.Buffer), Marshal.OffsetOf<WriteDescriptorSet>(nameof(WriteDescriptorSet.Buffer)), 48),
        ];
        foreach (var (what, got, want) in offsets)
        {
            if (got != want)
            {
                Assert.Fail($"{what} is at {got}, Vulkan's at {want}");
            }
        }

        // What the structs of the surfaces say they are: Vulkan's own numbers.
        (string Type, uint Got, uint Want)[] structureTypes =
        [
            ("VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR", Vk.StructureType.Win32SurfaceCreateInfoKHR, 1000009000),
            ("VK_STRUCTURE_TYPE_XLIB_SURFACE_CREATE_INFO_KHR", Vk.StructureType.XlibSurfaceCreateInfoKHR, 1000004000),
        ];
        foreach (var (type, got, want) in structureTypes)
        {
            if (got != want)
            {
                Assert.Fail($"{type} is {got}, Vulkan's {want}");
            }
        }

        // VkPhysicalDeviceProperties is read at offsets, as it has a 504-byte
        // member: where each field read is, in the whole struct.
        (string Field, int Got, int Want)[] properties =
        [
            ("apiVersion", Properties.ApiVersion, 0),
            ("deviceType", Properties.DeviceType, 16),
            ("deviceName", Properties.DeviceName, 20),
            ("pipelineCacheUUID", Properties.PipelineCacheUuid, 276),
            ("limits.maxImageDimension2D", Properties.MaxImageDimension2D, 300),
            ("limits.maxPushConstantsSize", Properties.MaxPushConstants, 328),
            ("limits.minUniformBufferOffsetAlignment", Properties.MinUniformAlign, 616),
            ("limits.minStorageBufferOffsetAlignment", Properties.MinStorageAlign, 624),
            ("limits.nonCoherentAtomSize", Properties.NonCoherentAtomSize, 792),
        ];
        foreach (var (field, got, want) in properties)
        {
            if (got != want)
            {
                Assert.Fail($"VkPhysicalDeviceProperties.{field} is read at {got}, where Vulkan has it at {want}");
            }
        }
    }
}
