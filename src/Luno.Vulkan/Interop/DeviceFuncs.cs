// Ported from MyGo (MIT), internal/gpu/vulkan/vk.go. Vulkan takes no floats
// by value in the functions called here: they go in structs.

namespace Luno.Vulkan.Interop;

/// <summary>Vulkan's functions that take a device.</summary>
internal sealed unsafe class DeviceFuncs
{
    public delegate* unmanaged<nint, void*, void> DestroyDevice;
    public delegate* unmanaged<nint, uint, uint, nint*, void> GetDeviceQueue;
    public delegate* unmanaged<nint, uint, SubmitInfo*, nint, int> QueueSubmit;
    public delegate* unmanaged<nint, int> QueueWaitIdle, DeviceWaitIdle;
    public delegate* unmanaged<nint, MemoryAllocateInfo*, void*, nint*, int> AllocateMemory;
    public delegate* unmanaged<nint, nint, void*, void> FreeMemory;
    public delegate* unmanaged<nint, nint, ulong, ulong, uint, void**, int> MapMemory;
    public delegate* unmanaged<nint, nint, void> UnmapMemory;
    public delegate* unmanaged<nint, uint, MappedMemoryRange*, int> FlushMappedMemoryRanges, InvalidateMappedMemoryRanges;
    public delegate* unmanaged<nint, nint, nint, ulong, int> BindBufferMemory, BindImageMemory;
    public delegate* unmanaged<nint, nint, MemoryRequirements*, void> GetBufferMemoryRequirements, GetImageMemoryRequirements;
    public delegate* unmanaged<nint, nint, ImageSubresource*, SubresourceLayout*, void> GetImageSubresourceLayout;
    public delegate* unmanaged<nint, FenceCreateInfo*, void*, nint*, int> CreateFence;
    public delegate* unmanaged<nint, nint, void*, void> DestroyFence;
    public delegate* unmanaged<nint, uint, nint*, int> ResetFences;
    public delegate* unmanaged<nint, int> GetFenceStatus;
    public delegate* unmanaged<nint, uint, nint*, uint, ulong, int> WaitForFences;
    public delegate* unmanaged<nint, BufferCreateInfo*, void*, nint*, int> CreateBuffer;
    public delegate* unmanaged<nint, nint, void*, void> DestroyBuffer;
    public delegate* unmanaged<nint, ImageCreateInfo*, void*, nint*, int> CreateImage;
    public delegate* unmanaged<nint, nint, void*, void> DestroyImage;
    public delegate* unmanaged<nint, ImageViewCreateInfo*, void*, nint*, int> CreateImageView;
    public delegate* unmanaged<nint, nint, void*, void> DestroyImageView;
    public delegate* unmanaged<nint, ShaderModuleCreateInfo*, void*, nint*, int> CreateShaderModule;
    public delegate* unmanaged<nint, nint, void*, void> DestroyShaderModule;
    public delegate* unmanaged<nint, PipelineCacheCreateInfo*, void*, nint*, int> CreatePipelineCache;
    public delegate* unmanaged<nint, nint, void*, void> DestroyPipelineCache;
    public delegate* unmanaged<nint, nint, nuint*, void*, int> GetPipelineCacheData;
    public delegate* unmanaged<nint, nint, uint, GraphicsPipelineCreateInfo*, void*, nint*, int> CreateGraphicsPipelines;
    public delegate* unmanaged<nint, nint, void*, void> DestroyPipeline;
    public delegate* unmanaged<nint, PipelineLayoutCreateInfo*, void*, nint*, int> CreatePipelineLayout;
    public delegate* unmanaged<nint, nint, void*, void> DestroyPipelineLayout;
    public delegate* unmanaged<nint, SamplerCreateInfo*, void*, nint*, int> CreateSampler;
    public delegate* unmanaged<nint, nint, void*, void> DestroySampler;
    public delegate* unmanaged<nint, DescriptorSetLayoutCreateInfo*, void*, nint*, int> CreateDescriptorSetLayout;
    public delegate* unmanaged<nint, nint, void*, void> DestroyDescriptorSetLayout;
    public delegate* unmanaged<nint, DescriptorPoolCreateInfo*, void*, nint*, int> CreateDescriptorPool;
    public delegate* unmanaged<nint, nint, void*, void> DestroyDescriptorPool;
    public delegate* unmanaged<nint, nint, uint, int> ResetDescriptorPool;
    public delegate* unmanaged<nint, DescriptorSetAllocateInfo*, nint*, int> AllocateDescriptorSets;
    public delegate* unmanaged<nint, uint, WriteDescriptorSet*, uint, void*, void> UpdateDescriptorSets;
    public delegate* unmanaged<nint, CommandPoolCreateInfo*, void*, nint*, int> CreateCommandPool;
    public delegate* unmanaged<nint, nint, void*, void> DestroyCommandPool;
    public delegate* unmanaged<nint, nint, uint, int> ResetCommandPool;
    public delegate* unmanaged<nint, CommandBufferAllocateInfo*, nint*, int> AllocateCommandBuffers;
    public delegate* unmanaged<nint, CommandBufferBeginInfo*, int> BeginCommandBuffer;
    public delegate* unmanaged<nint, int> EndCommandBuffer;
    public delegate* unmanaged<nint, uint, nint, void> CmdBindPipeline;
    public delegate* unmanaged<nint, uint, uint, Viewport*, void> CmdSetViewport;
    public delegate* unmanaged<nint, uint, uint, Rect2D*, void> CmdSetScissor;
    public delegate* unmanaged<nint, uint, nint, uint, uint, nint*, uint, uint*, void> CmdBindDescriptorSets;
    public delegate* unmanaged<nint, uint, uint, uint, uint, void> CmdDraw;
    public delegate* unmanaged<nint, nint, nint, uint, uint, BufferImageCopy*, void> CmdCopyBufferToImage;
    public delegate* unmanaged<nint, nint, uint, nint, uint, uint, ImageCopy*, void> CmdCopyImage;
    public delegate* unmanaged<nint, nint, uint, nint, uint, BufferImageCopy*, void> CmdCopyImageToBuffer;
    public delegate* unmanaged<nint, nint, uint, ClearColorValue*, uint, ImageSubresourceRange*, void> CmdClearColorImage;
    public delegate* unmanaged<nint, uint, ClearAttachment*, uint, ClearRect*, void> CmdClearAttachments;
    public delegate* unmanaged<nint, uint, uint, uint, uint, MemoryBarrier*, uint, BufferMemoryBarrier*, uint, ImageMemoryBarrier*, void> CmdPipelineBarrier;
    public delegate* unmanaged<nint, nint, uint, uint, uint, void*, void> CmdPushConstants;
    public delegate* unmanaged<nint, RenderingInfo*, void> CmdBeginRendering;
    public delegate* unmanaged<nint, void> CmdEndRendering;

    // Presentation.
    public delegate* unmanaged<nint, SemaphoreCreateInfo*, void*, nint*, int> CreateSemaphore;
    public delegate* unmanaged<nint, nint, void*, void> DestroySemaphore;
    public delegate* unmanaged<nint, SwapchainCreateInfoKHR*, void*, nint*, int> CreateSwapchainKHR;
    public delegate* unmanaged<nint, nint, void*, void> DestroySwapchainKHR;
    public delegate* unmanaged<nint, nint, uint*, nint*, int> GetSwapchainImagesKHR;
    public delegate* unmanaged<nint, nint, ulong, nint, nint, uint*, int> AcquireNextImageKHR;
    public delegate* unmanaged<nint, PresentInfoKHR*, int> QueuePresentKHR;

    /// <summary>The rendering commands, of Vulkan 1.3 or of VK_KHR_dynamic_rendering.</summary>
    public bool Core13 { get; private set; }

    /// <summary>Finds the functions of the device. The swapchain ones are left
    /// null when the device does not have VK_KHR_swapchain.</summary>
    public void Load(nint device, delegate* unmanaged<nint, byte*, void*> getDeviceProcAddr, bool core13)
    {
        Core13 = core13;
        const string owner = "the device";
        DestroyDevice = (delegate* unmanaged<nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyDevice\0"u8);
        GetDeviceQueue = (delegate* unmanaged<nint, uint, uint, nint*, void>)Need(device, getDeviceProcAddr, owner, "vkGetDeviceQueue\0"u8);
        QueueSubmit = (delegate* unmanaged<nint, uint, SubmitInfo*, nint, int>)Need(device, getDeviceProcAddr, owner, "vkQueueSubmit\0"u8);
        QueueWaitIdle = (delegate* unmanaged<nint, int>)Need(device, getDeviceProcAddr, owner, "vkQueueWaitIdle\0"u8);
        DeviceWaitIdle = (delegate* unmanaged<nint, int>)Need(device, getDeviceProcAddr, owner, "vkDeviceWaitIdle\0"u8);
        AllocateMemory = (delegate* unmanaged<nint, MemoryAllocateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkAllocateMemory\0"u8);
        FreeMemory = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkFreeMemory\0"u8);
        MapMemory = (delegate* unmanaged<nint, nint, ulong, ulong, uint, void**, int>)Need(device, getDeviceProcAddr, owner, "vkMapMemory\0"u8);
        UnmapMemory = (delegate* unmanaged<nint, nint, void>)Need(device, getDeviceProcAddr, owner, "vkUnmapMemory\0"u8);
        FlushMappedMemoryRanges = (delegate* unmanaged<nint, uint, MappedMemoryRange*, int>)Need(device, getDeviceProcAddr, owner, "vkFlushMappedMemoryRanges\0"u8);
        InvalidateMappedMemoryRanges = (delegate* unmanaged<nint, uint, MappedMemoryRange*, int>)Need(device, getDeviceProcAddr, owner, "vkInvalidateMappedMemoryRanges\0"u8);
        BindBufferMemory = (delegate* unmanaged<nint, nint, nint, ulong, int>)Need(device, getDeviceProcAddr, owner, "vkBindBufferMemory\0"u8);
        BindImageMemory = (delegate* unmanaged<nint, nint, nint, ulong, int>)Need(device, getDeviceProcAddr, owner, "vkBindImageMemory\0"u8);
        GetBufferMemoryRequirements = (delegate* unmanaged<nint, nint, MemoryRequirements*, void>)Need(device, getDeviceProcAddr, owner, "vkGetBufferMemoryRequirements\0"u8);
        GetImageMemoryRequirements = (delegate* unmanaged<nint, nint, MemoryRequirements*, void>)Need(device, getDeviceProcAddr, owner, "vkGetImageMemoryRequirements\0"u8);
        GetImageSubresourceLayout = (delegate* unmanaged<nint, nint, ImageSubresource*, SubresourceLayout*, void>)Need(device, getDeviceProcAddr, owner, "vkGetImageSubresourceLayout\0"u8);
        CreateFence = (delegate* unmanaged<nint, FenceCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateFence\0"u8);
        DestroyFence = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyFence\0"u8);
        ResetFences = (delegate* unmanaged<nint, uint, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkResetFences\0"u8);
        GetFenceStatus = (delegate* unmanaged<nint, int>)Need(device, getDeviceProcAddr, owner, "vkGetFenceStatus\0"u8);
        WaitForFences = (delegate* unmanaged<nint, uint, nint*, uint, ulong, int>)Need(device, getDeviceProcAddr, owner, "vkWaitForFences\0"u8);
        CreateBuffer = (delegate* unmanaged<nint, BufferCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateBuffer\0"u8);
        DestroyBuffer = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyBuffer\0"u8);
        CreateImage = (delegate* unmanaged<nint, ImageCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateImage\0"u8);
        DestroyImage = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyImage\0"u8);
        CreateImageView = (delegate* unmanaged<nint, ImageViewCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateImageView\0"u8);
        DestroyImageView = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyImageView\0"u8);
        CreateShaderModule = (delegate* unmanaged<nint, ShaderModuleCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateShaderModule\0"u8);
        DestroyShaderModule = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyShaderModule\0"u8);
        CreatePipelineCache = (delegate* unmanaged<nint, PipelineCacheCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreatePipelineCache\0"u8);
        DestroyPipelineCache = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyPipelineCache\0"u8);
        GetPipelineCacheData = (delegate* unmanaged<nint, nint, nuint*, void*, int>)Need(device, getDeviceProcAddr, owner, "vkGetPipelineCacheData\0"u8);
        CreateGraphicsPipelines = (delegate* unmanaged<nint, nint, uint, GraphicsPipelineCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateGraphicsPipelines\0"u8);
        DestroyPipeline = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyPipeline\0"u8);
        CreatePipelineLayout = (delegate* unmanaged<nint, PipelineLayoutCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreatePipelineLayout\0"u8);
        DestroyPipelineLayout = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyPipelineLayout\0"u8);
        CreateSampler = (delegate* unmanaged<nint, SamplerCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateSampler\0"u8);
        DestroySampler = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroySampler\0"u8);
        CreateDescriptorSetLayout = (delegate* unmanaged<nint, DescriptorSetLayoutCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateDescriptorSetLayout\0"u8);
        DestroyDescriptorSetLayout = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyDescriptorSetLayout\0"u8);
        CreateDescriptorPool = (delegate* unmanaged<nint, DescriptorPoolCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateDescriptorPool\0"u8);
        DestroyDescriptorPool = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyDescriptorPool\0"u8);
        ResetDescriptorPool = (delegate* unmanaged<nint, nint, uint, int>)Need(device, getDeviceProcAddr, owner, "vkResetDescriptorPool\0"u8);
        AllocateDescriptorSets = (delegate* unmanaged<nint, DescriptorSetAllocateInfo*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkAllocateDescriptorSets\0"u8);
        UpdateDescriptorSets = (delegate* unmanaged<nint, uint, WriteDescriptorSet*, uint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkUpdateDescriptorSets\0"u8);
        CreateCommandPool = (delegate* unmanaged<nint, CommandPoolCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateCommandPool\0"u8);
        DestroyCommandPool = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroyCommandPool\0"u8);
        ResetCommandPool = (delegate* unmanaged<nint, nint, uint, int>)Need(device, getDeviceProcAddr, owner, "vkResetCommandPool\0"u8);
        AllocateCommandBuffers = (delegate* unmanaged<nint, CommandBufferAllocateInfo*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkAllocateCommandBuffers\0"u8);
        BeginCommandBuffer = (delegate* unmanaged<nint, CommandBufferBeginInfo*, int>)Need(device, getDeviceProcAddr, owner, "vkBeginCommandBuffer\0"u8);
        EndCommandBuffer = (delegate* unmanaged<nint, int>)Need(device, getDeviceProcAddr, owner, "vkEndCommandBuffer\0"u8);
        CmdBindPipeline = (delegate* unmanaged<nint, uint, nint, void>)Need(device, getDeviceProcAddr, owner, "vkCmdBindPipeline\0"u8);
        CmdSetViewport = (delegate* unmanaged<nint, uint, uint, Viewport*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdSetViewport\0"u8);
        CmdSetScissor = (delegate* unmanaged<nint, uint, uint, Rect2D*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdSetScissor\0"u8);
        CmdBindDescriptorSets = (delegate* unmanaged<nint, uint, nint, uint, uint, nint*, uint, uint*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdBindDescriptorSets\0"u8);
        CmdDraw = (delegate* unmanaged<nint, uint, uint, uint, uint, void>)Need(device, getDeviceProcAddr, owner, "vkCmdDraw\0"u8);
        CmdCopyBufferToImage = (delegate* unmanaged<nint, nint, nint, uint, uint, BufferImageCopy*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdCopyBufferToImage\0"u8);
        CmdCopyImage = (delegate* unmanaged<nint, nint, uint, nint, uint, uint, ImageCopy*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdCopyImage\0"u8);
        CmdCopyImageToBuffer = (delegate* unmanaged<nint, nint, uint, nint, uint, BufferImageCopy*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdCopyImageToBuffer\0"u8);
        CmdClearColorImage = (delegate* unmanaged<nint, nint, uint, ClearColorValue*, uint, ImageSubresourceRange*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdClearColorImage\0"u8);
        CmdClearAttachments = (delegate* unmanaged<nint, uint, ClearAttachment*, uint, ClearRect*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdClearAttachments\0"u8);
        CmdPipelineBarrier = (delegate* unmanaged<nint, uint, uint, uint, uint, MemoryBarrier*, uint, BufferMemoryBarrier*, uint, ImageMemoryBarrier*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdPipelineBarrier\0"u8);
        CmdPushConstants = (delegate* unmanaged<nint, nint, uint, uint, uint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkCmdPushConstants\0"u8);
        CmdBeginRendering = (delegate* unmanaged<nint, RenderingInfo*, void>)Need(device, getDeviceProcAddr, owner, core13 ? "vkCmdBeginRendering\0"u8 : "vkCmdBeginRenderingKHR\0"u8);
        CmdEndRendering = (delegate* unmanaged<nint, void>)Need(device, getDeviceProcAddr, owner, core13 ? "vkCmdEndRendering\0"u8 : "vkCmdEndRenderingKHR\0"u8);

        CreateSemaphore = (delegate* unmanaged<nint, SemaphoreCreateInfo*, void*, nint*, int>)Need(device, getDeviceProcAddr, owner, "vkCreateSemaphore\0"u8);
        DestroySemaphore = (delegate* unmanaged<nint, nint, void*, void>)Need(device, getDeviceProcAddr, owner, "vkDestroySemaphore\0"u8);
        CreateSwapchainKHR = (delegate* unmanaged<nint, SwapchainCreateInfoKHR*, void*, nint*, int>)Proc(device, getDeviceProcAddr, "vkCreateSwapchainKHR\0"u8);
        DestroySwapchainKHR = (delegate* unmanaged<nint, nint, void*, void>)Proc(device, getDeviceProcAddr, "vkDestroySwapchainKHR\0"u8);
        GetSwapchainImagesKHR = (delegate* unmanaged<nint, nint, uint*, nint*, int>)Proc(device, getDeviceProcAddr, "vkGetSwapchainImagesKHR\0"u8);
        AcquireNextImageKHR = (delegate* unmanaged<nint, nint, ulong, nint, nint, uint*, int>)Proc(device, getDeviceProcAddr, "vkAcquireNextImageKHR\0"u8);
        QueuePresentKHR = (delegate* unmanaged<nint, PresentInfoKHR*, int>)Proc(device, getDeviceProcAddr, "vkQueuePresentKHR\0"u8);
    }

    private static void* Need(nint device, delegate* unmanaged<nint, byte*, void*> getDeviceProcAddr, string owner, ReadOnlySpan<byte> name)
    {
        return Loader.Need(Loader.DeviceProc(device, getDeviceProcAddr, name), owner, name);
    }

    private static void* Proc(nint device, delegate* unmanaged<nint, byte*, void*> getDeviceProcAddr, ReadOnlySpan<byte> name)
    {
        return Loader.DeviceProc(device, getDeviceProcAddr, name);
    }
}
