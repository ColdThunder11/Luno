// Ported from MyGo (MIT), internal/gpu/vulkan/vk.go, with the enumerations of
// VK_KHR_surface, VK_KHR_win32_surface, VK_KHR_xlib_surface and
// VK_KHR_swapchain that MyGo, which presents through DMA-BUFs, did not need.

namespace Luno.Vulkan.Interop;

/// <summary>Vulkan's enumerations, as the renderer uses them.</summary>
internal static class Vk
{
    public const uint ApiVersion11 = 1u << 22 | 1u << 12;
    public const uint ApiVersion13 = 1u << 22 | 3u << 12;
    public const uint ApiVersion12 = 1u << 22 | 2u << 12;

    /// <summary>VkStructureType values.</summary>
    internal static class StructureType
    {
        public const uint ApplicationInfo = 0;
        public const uint InstanceCreateInfo = 1;
        public const uint DeviceQueueCreateInfo = 2;
        public const uint DeviceCreateInfo = 3;
        public const uint SubmitInfo = 4;
        public const uint MemoryAllocateInfo = 5;
        public const uint MappedMemoryRange = 6;
        public const uint FenceCreateInfo = 8;
        public const uint SemaphoreCreateInfo = 9;
        public const uint BufferCreateInfo = 12;
        public const uint ImageCreateInfo = 14;
        public const uint ImageViewCreateInfo = 15;
        public const uint ShaderModuleCreateInfo = 16;
        public const uint PipelineCacheCreateInfo = 17;
        public const uint PipelineShaderStageCreateInfo = 18;
        public const uint PipelineVertexInputStateCreateInfo = 19;
        public const uint PipelineInputAssemblyStateCreateInfo = 20;
        public const uint PipelineViewportStateCreateInfo = 22;
        public const uint PipelineRasterizationStateCreateInfo = 23;
        public const uint PipelineMultisampleStateCreateInfo = 24;
        public const uint PipelineColorBlendStateCreateInfo = 26;
        public const uint PipelineDynamicStateCreateInfo = 27;
        public const uint GraphicsPipelineCreateInfo = 28;
        public const uint PipelineLayoutCreateInfo = 30;
        public const uint SamplerCreateInfo = 31;
        public const uint DescriptorSetLayoutCreateInfo = 32;
        public const uint DescriptorPoolCreateInfo = 33;
        public const uint DescriptorSetAllocateInfo = 34;
        public const uint WriteDescriptorSet = 35;
        public const uint CommandPoolCreateInfo = 39;
        public const uint CommandBufferAllocateInfo = 40;
        public const uint CommandBufferBeginInfo = 42;
        public const uint ImageMemoryBarrier = 45;
        public const uint MemoryBarrier = 46;
        public const uint BufferMemoryBarrier = 47;
        public const uint PhysicalDeviceFeatures2 = 1000059000;
        public const uint FormatProperties2 = 1000059002;
        public const uint ImageFormatProperties2 = 1000059003;
        public const uint PhysicalDeviceImageFormatInfo2 = 1000059004;
        public const uint RenderingInfo = 1000044000;
        public const uint RenderingAttachmentInfo = 1000044001;
        public const uint PipelineRenderingCreateInfo = 1000044002;
        public const uint PhysicalDeviceDynamicRenderingFeatures = 1000044003;
        public const uint PhysicalDeviceShaderDemoteToHelperInvocationFeatures = 1000276000;
        public const uint Win32SurfaceCreateInfoKHR = 1000009000;
        public const uint XlibSurfaceCreateInfoKHR = 1000004000;
        public const uint SwapchainCreateInfoKHR = 1000001000;
        public const uint PresentInfoKHR = 1000001001;
    }

    /// <summary>VkPhysicalDeviceType values.</summary>
    internal static class DeviceType
    {
        public const uint Integrated = 1;
        public const uint Discrete = 2;
        public const uint Virtual = 3;
        public const uint Cpu = 4;
    }

    /// <summary>VkQueueFlagBits.</summary>
    internal static class QueueFlag
    {
        public const uint Graphics = 1;
    }

    /// <summary>VkMemoryPropertyFlagBits.</summary>
    internal static class MemoryProperty
    {
        public const uint DeviceLocal = 1;
        public const uint HostVisible = 2;
        public const uint HostCoherent = 4;
        public const uint HostCached = 8;
    }

    /// <summary>VkFormat values.</summary>
    internal static class Format
    {
        public const uint Undefined = 0;
        public const uint R8Unorm = 9;
        public const uint R8G8Unorm = 16;
        public const uint R8G8B8A8Unorm = 37;
        public const uint B8G8R8A8Unorm = 44;
        public const uint R16G16B16A16Float = 97;
    }

    /// <summary>VkImageUsageFlagBits.</summary>
    internal static class ImageUsage
    {
        public const uint TransferSrc = 1;
        public const uint TransferDst = 2;
        public const uint Sampled = 4;
        public const uint Color = 0x10;
    }

    /// <summary>VkBufferUsageFlagBits.</summary>
    internal static class BufferUsage
    {
        public const uint TransferSrc = 1;
        public const uint TransferDst = 2;
        public const uint Uniform = 0x10;
        public const uint Storage = 0x20;
    }

    /// <summary>VkFormatFeatureFlagBits.</summary>
    internal static class FormatFeature
    {
        public const uint SampledImage = 1;
        public const uint Color = 0x80;
        public const uint ColorBlend = 0x100;
        public const uint TransferSrc = 0x4000;
        public const uint TransferDst = 0x8000;
    }

    /// <summary>VkImageLayout values.</summary>
    internal static class ImageLayout
    {
        public const uint Undefined = 0;
        public const uint General = 1;
        public const uint Color = 2;
        public const uint ShaderRead = 5;
        public const uint TransferSrc = 6;
        public const uint TransferDst = 7;
        public const uint Preinitialized = 8;
        public const uint PresentSrc = 1000001002;
    }

    /// <summary>VkAccessFlagBits.</summary>
    internal static class Access
    {
        public const uint ShaderRead = 0x20;
        public const uint ColorRead = 0x80;
        public const uint ColorWrite = 0x100;
        public const uint TransferRead = 0x800;
        public const uint TransferWrite = 0x1000;
        public const uint HostRead = 0x2000;
        public const uint HostWrite = 0x4000;
        public const uint MemoryRead = 0x8000;
        public const uint MemoryWrite = 0x10000;
    }

    /// <summary>VkPipelineStageFlagBits.</summary>
    internal static class PipelineStage
    {
        public const uint Top = 1;
        public const uint Vertex = 8;
        public const uint Fragment = 0x80;
        public const uint Color = 0x400;
        public const uint Transfer = 0x1000;
        public const uint Bottom = 0x2000;
        public const uint Host = 0x4000;
        public const uint AllCommands = 0x10000;
    }

    /// <summary>VkShaderStageFlagBits.</summary>
    internal static class ShaderStage
    {
        public const uint Vertex = 1;
        public const uint Fragment = 0x10;
    }

    /// <summary>VkDescriptorType values.</summary>
    internal static class DescriptorType
    {
        public const uint CombinedImageSampler = 1;
        public const uint UniformBuffer = 6;
        public const uint StorageBuffer = 7;
    }

    /// <summary>VkFilter values.</summary>
    internal static class Filter
    {
        public const uint Nearest = 0;
        public const uint Linear = 1;
    }

    /// <summary>VkSamplerAddressMode values.</summary>
    internal static class SamplerAddress
    {
        public const uint ClampToEdge = 2;
    }

    /// <summary>VkPrimitiveTopology values.</summary>
    internal static class Topology
    {
        public const uint TriangleStrip = 4;
    }

    /// <summary>VkBlendFactor values.</summary>
    internal static class Blend
    {
        public const uint Zero = 0;
        public const uint One = 1;
        public const uint OneMinusSrcAlpha = 7;
        public const uint OneMinusSrc1Color = 16;
        public const uint OneMinusSrc1Alpha = 18;
    }

    /// <summary>VkColorComponentFlagBits.</summary>
    internal const uint ColorComponentAll = 0xF;

    /// <summary>VkDynamicState values.</summary>
    internal static class DynamicState
    {
        public const uint Viewport = 0;
        public const uint Scissor = 1;
    }

    /// <summary>VkAttachmentLoadOp and VkAttachmentStoreOp values.</summary>
    internal static class AttachmentOp
    {
        public const uint Load = 0;
        public const uint Clear = 1;
        public const uint DontCare = 2;
        public const uint Store = 0;
    }

    /// <summary>VkPipelineBindPoint values.</summary>
    internal const uint PipelineBindPointGraphics = 0;

    /// <summary>VkCommandPoolCreateFlagBits.</summary>
    internal static class CommandPoolFlag
    {
        public const uint Transient = 1;
        public const uint Reset = 2;
    }

    /// <summary>VkCommandBufferUsageFlagBits.</summary>
    internal const uint CommandBufferUsageOneTimeSubmit = 1;

    /// <summary>VkSharingMode values.</summary>
    internal static class SharingMode
    {
        public const uint Exclusive = 0;
    }

    /// <summary>The queue family index that tells none.</summary>
    public const uint QueueFamilyIgnored = uint.MaxValue;

    /// <summary>VkSampleCountFlagBits.</summary>
    public const uint SampleCount1 = 1;

    /// <summary>VkImageType / VkImageViewType / VkImageTiling / VkImageAspectFlagBits.</summary>
    public const uint ImageType2D = 1;
    public const uint ImageViewType2D = 1;
    public const uint ImageTilingOptimal = 0;
    public const uint ImageAspectColor = 1;

    /// <summary>VkFenceCreateFlagBits.</summary>
    public const uint FenceCreateSignaled = 1;

    /// <summary>VkPresentModeKHR values.</summary>
    internal static class PresentMode
    {
        public const uint Immediate = 0;
        public const uint Fifo = 2;
        public const uint FifoRelaxed = 3;
        public const uint Mailbox = 1;
    }

    /// <summary>VkColorSpaceKHR values.</summary>
    public const uint ColorSpaceSrgbNonlinear = 0;

    /// <summary>VkCompositeAlphaFlagBitsKHR values.</summary>
    public const uint CompositeAlphaOpaque = 1;

    /// <summary>VkSurfaceTransformFlagBitsKHR values.</summary>
    public const uint SurfaceTransformIdentity = 1;

    /// <summary>VkResult codes the renderer handles.</summary>
    internal static class Result
    {
        public const int Success = 0;
        public const int NotReady = 1;
        public const int Timeout = 2;
        public const int Incomplete = 5;
        public const int ErrorOutOfPoolMemory = -1000069000;
        public const int ErrorFragmented = -12;
        public const int Suboptimal = 1000001003;
        public const int ErrorOutOfDate = -1000001004;
    }
}
