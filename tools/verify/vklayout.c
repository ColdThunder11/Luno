// Prints what the C compiler makes of Vulkan's structs, to check the C# ones against.
// The surface of Windows is printed on Windows alone, as its header needs
// windows.h; with -DLUNO_XLIB, where X11's headers are, the Xlib surface's too.
#ifdef _WIN32
#define VK_USE_PLATFORM_WIN32_KHR
#endif
#ifdef LUNO_XLIB
#define VK_USE_PLATFORM_XLIB_KHR
#endif
#include <vulkan.h>
#include <stddef.h>
#include <stdio.h>

#define S(t) printf("size %-58s %zu\n", #t, sizeof(t))
#define O(t, m) printf("at   %-58s %zu\n", #t "." #m, offsetof(t, m))

int main(void) {
    S(VkExtent3D); S(VkOffset3D); S(VkRect2D); S(VkViewport); S(VkApplicationInfo); S(VkInstanceCreateInfo);
    S(VkDeviceQueueCreateInfo); S(VkDeviceCreateInfo); S(VkPhysicalDeviceFeatures2); S(VkPhysicalDeviceDynamicRenderingFeatures);
    S(VkPhysicalDeviceShaderDemoteToHelperInvocationFeatures); S(VkPhysicalDeviceProperties); S(VkPhysicalDeviceLimits);
    S(VkQueueFamilyProperties); S(VkMemoryType); S(VkMemoryHeap); S(VkPhysicalDeviceMemoryProperties); S(VkExtensionProperties);
    S(VkMemoryAllocateInfo); S(VkMemoryRequirements); S(VkMappedMemoryRange); S(VkBufferCreateInfo); S(VkImageCreateInfo);
    S(VkImageSubresourceRange); S(VkImageSubresourceLayers); S(VkImageSubresource); S(VkImageViewCreateInfo); S(VkSamplerCreateInfo);
    S(VkShaderModuleCreateInfo); S(VkPipelineCacheCreateInfo); S(VkDescriptorSetLayoutBinding); S(VkPushConstantRange);
    S(VkPipelineLayoutCreateInfo); S(VkDescriptorPoolSize); S(VkDescriptorPoolCreateInfo); S(VkDescriptorSetAllocateInfo);
    S(VkDescriptorImageInfo); S(VkDescriptorBufferInfo); S(VkWriteDescriptorSet); S(VkSpecializationMapEntry); S(VkSpecializationInfo);
    S(VkPipelineShaderStageCreateInfo); S(VkPipelineVertexInputStateCreateInfo); S(VkPipelineInputAssemblyStateCreateInfo);
    S(VkPipelineViewportStateCreateInfo); S(VkPipelineRasterizationStateCreateInfo); S(VkPipelineMultisampleStateCreateInfo);
    S(VkPipelineColorBlendAttachmentState); S(VkPipelineColorBlendStateCreateInfo); S(VkPipelineDynamicStateCreateInfo);
    S(VkPipelineRenderingCreateInfo); S(VkGraphicsPipelineCreateInfo); S(VkCommandPoolCreateInfo); S(VkCommandBufferAllocateInfo);
    S(VkCommandBufferBeginInfo); S(VkSubmitInfo); S(VkSemaphoreCreateInfo); S(VkFenceCreateInfo); S(VkMemoryBarrier);
    S(VkBufferMemoryBarrier); S(VkImageMemoryBarrier); S(VkBufferImageCopy); S(VkImageCopy); S(VkClearValue); S(VkClearColorValue);
    S(VkClearAttachment); S(VkClearRect); S(VkRenderingAttachmentInfo); S(VkRenderingInfo); S(VkSubresourceLayout); S(VkFormatProperties);
    S(VkFormatProperties2); S(VkPhysicalDeviceImageFormatInfo2); S(VkImageFormatProperties2);
    S(VkSurfaceCapabilitiesKHR); S(VkExtent2D); S(VkSurfaceFormatKHR); S(VkSwapchainCreateInfoKHR); S(VkPresentInfoKHR);
    O(VkPhysicalDeviceProperties, apiVersion); O(VkPhysicalDeviceProperties, deviceType); O(VkPhysicalDeviceProperties, deviceName);
    O(VkPhysicalDeviceProperties, pipelineCacheUUID); O(VkPhysicalDeviceProperties, limits);
    O(VkPhysicalDeviceLimits, maxImageDimension2D); O(VkPhysicalDeviceLimits, maxPushConstantsSize);
    O(VkPhysicalDeviceLimits, minUniformBufferOffsetAlignment); O(VkPhysicalDeviceLimits, minStorageBufferOffsetAlignment);
    O(VkPhysicalDeviceLimits, nonCoherentAtomSize); O(VkPhysicalDeviceLimits, maxPushConstantsSize);
    O(VkPhysicalDeviceMemoryProperties, memoryTypeCount); O(VkPhysicalDeviceMemoryProperties, memoryTypes);
    O(VkPhysicalDeviceMemoryProperties, memoryHeapCount); O(VkPhysicalDeviceMemoryProperties, memoryHeaps);
    O(VkPhysicalDeviceFeatures2, features); O(VkPhysicalDeviceFeatures, dualSrcBlend);
    O(VkPhysicalDeviceFeatures, shaderClipDistance); O(VkPhysicalDeviceFeatures, fillModeNonSolid);
    O(VkExtensionProperties, extensionName); O(VkSpecializationInfo, pData); O(VkRenderingAttachmentInfo, clearValue);
    O(VkImageMemoryBarrier, oldLayout); O(VkImageMemoryBarrier, newLayout); O(VkImageMemoryBarrier, srcQueueFamilyIndex);
    O(VkImageMemoryBarrier, dstQueueFamilyIndex); O(VkBufferMemoryBarrier, srcQueueFamilyIndex); O(VkBufferMemoryBarrier, dstQueueFamilyIndex);
    O(VkSwapchainCreateInfoKHR, imageExtent); O(VkSwapchainCreateInfoKHR, preTransform); O(VkSwapchainCreateInfoKHR, compositeAlpha);
    O(VkSwapchainCreateInfoKHR, presentMode); O(VkSwapchainCreateInfoKHR, clipped); O(VkSwapchainCreateInfoKHR, oldSwapchain);
    O(VkPresentInfoKHR, pResults);
    O(VkWriteDescriptorSet, pImageInfo); O(VkWriteDescriptorSet, pBufferInfo);
#ifdef _WIN32
    S(VkWin32SurfaceCreateInfoKHR);
    O(VkWin32SurfaceCreateInfoKHR, hinstance); O(VkWin32SurfaceCreateInfoKHR, hwnd);
#endif
#ifdef VK_USE_PLATFORM_XLIB_KHR
    S(VkXlibSurfaceCreateInfoKHR); O(VkXlibSurfaceCreateInfoKHR, dpy); O(VkXlibSurfaceCreateInfoKHR, window);
#endif
    printf("const VK_STRUCTURE_TYPE_XLIB_SURFACE_CREATE_INFO_KHR %d\n", (int)VK_STRUCTURE_TYPE_XLIB_SURFACE_CREATE_INFO_KHR);
    printf("const VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR %d\n", (int)VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR);
    return 0;
}
