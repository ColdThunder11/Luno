// Ported from MyGo (MIT), internal/gpu/vulkan/vk.go, with the functions of
// VK_KHR_surface, VK_KHR_win32_surface, VK_KHR_xlib_surface and
// VK_KHR_swapchain that MyGo, which presents through DMA-BUFs, did not need.

namespace Luno.Vulkan.Interop;

/// <summary>Vulkan's functions that take an instance.</summary>
internal sealed unsafe class InstanceFuncs
{
    public delegate* unmanaged<nint, uint*, nint*, int> EnumeratePhysicalDevices;
    public delegate* unmanaged<nint, PhysicalDeviceProperties*, void> GetPhysicalDeviceProperties;
    public delegate* unmanaged<nint, PhysicalDeviceFeatures2*, void> GetPhysicalDeviceFeatures2;
    public delegate* unmanaged<nint, uint*, QueueFamilyProperties*, void> GetPhysicalDeviceQueueFamilyProperties;
    public delegate* unmanaged<nint, PhysicalDeviceMemoryProperties*, void> GetPhysicalDeviceMemoryProperties;
    public delegate* unmanaged<nint, uint, FormatProperties*, void> GetPhysicalDeviceFormatProperties;
    public delegate* unmanaged<nint, FormatProperties2*, void> GetPhysicalDeviceFormatProperties2;
    public delegate* unmanaged<nint, PhysicalDeviceImageFormatInfo2*, ImageFormatProperties2*, int> GetPhysicalDeviceImageFormatProperties2;
    public delegate* unmanaged<nint, byte*, uint*, ExtensionProperties*, int> EnumerateDeviceExtensionProperties;
    public delegate* unmanaged<nint, DeviceCreateInfo*, void*, nint*, int> CreateDevice;
    public delegate* unmanaged<nint, byte*, void*> GetDeviceProcAddr;
    public delegate* unmanaged<nint, void*, void> DestroyInstance;

    // Presentation: null without the instance's surface extensions.
    public delegate* unmanaged<nint, Win32SurfaceCreateInfoKHR*, void*, nint*, int> CreateWin32SurfaceKHR;
    public delegate* unmanaged<nint, XlibSurfaceCreateInfoKHR*, void*, nint*, int> CreateXlibSurfaceKHR;
    public delegate* unmanaged<nint, nint, void*, void> DestroySurfaceKHR;
    public delegate* unmanaged<nint, uint, nint, uint*, int> GetPhysicalDeviceSurfaceSupportKHR;
    public delegate* unmanaged<nint, nint, SurfaceCapabilitiesKHR*, int> GetPhysicalDeviceSurfaceCapabilitiesKHR;
    public delegate* unmanaged<nint, nint, uint*, SurfaceFormatKHR*, int> GetPhysicalDeviceSurfaceFormatsKHR;
    public delegate* unmanaged<nint, nint, uint*, uint*, int> GetPhysicalDeviceSurfacePresentModesKHR;

    /// <summary>Finds the functions of the instance. The surface ones are
    /// left null when the instance does not have the surface extensions.</summary>
    public void Load(nint instance)
    {
        const string owner = "the instance";
        EnumeratePhysicalDevices = (delegate* unmanaged<nint, uint*, nint*, int>)Need(instance, owner, "vkEnumeratePhysicalDevices\0"u8);
        GetPhysicalDeviceProperties = (delegate* unmanaged<nint, PhysicalDeviceProperties*, void>)Need(instance, owner, "vkGetPhysicalDeviceProperties\0"u8);
        GetPhysicalDeviceFeatures2 = (delegate* unmanaged<nint, PhysicalDeviceFeatures2*, void>)Need(instance, owner, "vkGetPhysicalDeviceFeatures2\0"u8);
        GetPhysicalDeviceQueueFamilyProperties = (delegate* unmanaged<nint, uint*, QueueFamilyProperties*, void>)Need(instance, owner, "vkGetPhysicalDeviceQueueFamilyProperties\0"u8);
        GetPhysicalDeviceMemoryProperties = (delegate* unmanaged<nint, PhysicalDeviceMemoryProperties*, void>)Need(instance, owner, "vkGetPhysicalDeviceMemoryProperties\0"u8);
        GetPhysicalDeviceFormatProperties = (delegate* unmanaged<nint, uint, FormatProperties*, void>)Need(instance, owner, "vkGetPhysicalDeviceFormatProperties\0"u8);
        GetPhysicalDeviceFormatProperties2 = (delegate* unmanaged<nint, FormatProperties2*, void>)Need(instance, owner, "vkGetPhysicalDeviceFormatProperties2\0"u8);
        GetPhysicalDeviceImageFormatProperties2 = (delegate* unmanaged<nint, PhysicalDeviceImageFormatInfo2*, ImageFormatProperties2*, int>)Need(instance, owner, "vkGetPhysicalDeviceImageFormatProperties2\0"u8);
        EnumerateDeviceExtensionProperties = (delegate* unmanaged<nint, byte*, uint*, ExtensionProperties*, int>)Need(instance, owner, "vkEnumerateDeviceExtensionProperties\0"u8);
        CreateDevice = (delegate* unmanaged<nint, DeviceCreateInfo*, void*, nint*, int>)Need(instance, owner, "vkCreateDevice\0"u8);
        GetDeviceProcAddr = (delegate* unmanaged<nint, byte*, void*>)Need(instance, owner, "vkGetDeviceProcAddr\0"u8);
        DestroyInstance = (delegate* unmanaged<nint, void*, void>)Need(instance, owner, "vkDestroyInstance\0"u8);

        CreateWin32SurfaceKHR = (delegate* unmanaged<nint, Win32SurfaceCreateInfoKHR*, void*, nint*, int>)Loader.Proc(instance, "vkCreateWin32SurfaceKHR\0"u8);
        CreateXlibSurfaceKHR = (delegate* unmanaged<nint, XlibSurfaceCreateInfoKHR*, void*, nint*, int>)Loader.Proc(instance, "vkCreateXlibSurfaceKHR\0"u8);
        DestroySurfaceKHR = (delegate* unmanaged<nint, nint, void*, void>)Loader.Proc(instance, "vkDestroySurfaceKHR\0"u8);
        GetPhysicalDeviceSurfaceSupportKHR = (delegate* unmanaged<nint, uint, nint, uint*, int>)Loader.Proc(instance, "vkGetPhysicalDeviceSurfaceSupportKHR\0"u8);
        GetPhysicalDeviceSurfaceCapabilitiesKHR = (delegate* unmanaged<nint, nint, SurfaceCapabilitiesKHR*, int>)Loader.Proc(instance, "vkGetPhysicalDeviceSurfaceCapabilitiesKHR\0"u8);
        GetPhysicalDeviceSurfaceFormatsKHR = (delegate* unmanaged<nint, nint, uint*, SurfaceFormatKHR*, int>)Loader.Proc(instance, "vkGetPhysicalDeviceSurfaceFormatsKHR\0"u8);
        GetPhysicalDeviceSurfacePresentModesKHR = (delegate* unmanaged<nint, nint, uint*, uint*, int>)Loader.Proc(instance, "vkGetPhysicalDeviceSurfacePresentModesKHR\0"u8);
    }

    private static void* Need(nint instance, string owner, ReadOnlySpan<byte> name)
    {
        return Loader.Need(Loader.Proc(instance, name), owner, name);
    }
}
