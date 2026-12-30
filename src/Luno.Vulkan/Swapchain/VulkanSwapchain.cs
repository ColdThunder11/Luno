// A window's Vulkan swapchain, on a Win32 or an X11 window, paired with a
// single persistent offscreen backing image. Dirty rectangles are
// incrementally painted into the single backing image and then copied to the
// acquired swapchain image, avoiding per-swapchain-image VRAM duplication
// and multi-frame damage history tracking.

using Luno.Platform;
using Luno.Vulkan.Interop;
using Luno.Vulkan.Memory;

namespace Luno.Vulkan.Swapchain;

internal sealed unsafe class VulkanSwapchain : IDisposable
{
    private readonly SharedDevice _device;
    private readonly DeviceAllocator _allocator;
    private nint _surface;
    private nint _swapchain;
    private nint[] _images = [];
    private nint[] _renderFinished = []; // indexed by swapchain image index
    private GpuImage? _backing;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint Format { get; private set; }
    public bool NeedsRecreate { get; set; } = true;
    public bool BackingValid { get; set; }
    public GpuImage Backing => _backing ?? throw new InvalidOperationException("Swapchain has no backing image.");

    /// <summary>Makes the swapchain of the window of <paramref name="native"/>:
    /// on Windows by its HWND, on Linux by its X11 window.</summary>
    public VulkanSwapchain(SharedDevice device, DeviceAllocator allocator, SurfaceNative native)
    {
        _device = device;
        _allocator = allocator;

        if (_device.Functions.CreateSwapchainKHR == null)
        {
            throw new VkException("vulkan: device does not support VK_KHR_swapchain");
        }
        _surface = CreateSurface(native);

        try
        {
            uint supported = 0;
            Loader.Check("vkGetPhysicalDeviceSurfaceSupportKHR",
                _device.Inst.GetPhysicalDeviceSurfaceSupportKHR(_device.Physical, _device.Family, _surface, &supported));
            if (supported == 0)
            {
                throw new VkException("vulkan: graphics queue family cannot present to this surface");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Makes Vulkan's surface for the window, by the extension of
    /// its platform: VK_KHR_win32_surface or VK_KHR_xlib_surface.</summary>
    private nint CreateSurface(SurfaceNative native)
    {
        nint surface = 0;
        if (native.Hwnd != 0)
        {
            if (_device.Inst.CreateWin32SurfaceKHR == null)
            {
                throw new VkException("vulkan: instance does not support VK_KHR_win32_surface");
            }
            var info = new Win32SurfaceCreateInfoKHR
            {
                SType = Vk.StructureType.Win32SurfaceCreateInfoKHR,
                Instance = Native.GetModuleHandleW(null),
                Window = native.Hwnd,
            };
            Loader.Check("vkCreateWin32SurfaceKHR", _device.Inst.CreateWin32SurfaceKHR(_device.Instance, &info, null, &surface));
        }
        else if (native.XlibWindow != 0)
        {
            if (_device.Inst.CreateXlibSurfaceKHR == null)
            {
                throw new VkException("vulkan: instance does not support VK_KHR_xlib_surface");
            }
            var info = new XlibSurfaceCreateInfoKHR
            {
                SType = Vk.StructureType.XlibSurfaceCreateInfoKHR,
                Dpy = native.XlibDisplay,
                Window = native.XlibWindow,
            };
            Loader.Check("vkCreateXlibSurfaceKHR", _device.Inst.CreateXlibSurfaceKHR(_device.Instance, &info, null, &surface));
        }
        else
        {
            throw new VkException("vulkan: surface has no window Vulkan presents to");
        }
        return surface;
    }

    /// <summary>Ensures swapchain and backing image match the current surface size.
    /// Returns false when the window is minimized (0x0) and drawing should be skipped.</summary>
    public bool EnsureReady(int requestedWidth, int requestedHeight)
    {
        if (requestedWidth <= 0 || requestedHeight <= 0)
        {
            return false;
        }
        if (!NeedsRecreate && _swapchain != 0 && _backing != null && Width == requestedWidth && Height == requestedHeight)
        {
            return true;
        }

        SurfaceCapabilitiesKHR caps = default;
        Loader.Check("vkGetPhysicalDeviceSurfaceCapabilitiesKHR",
            _device.Inst.GetPhysicalDeviceSurfaceCapabilitiesKHR(_device.Physical, _surface, &caps));

        uint targetW = caps.CurrentExtent.Width != uint.MaxValue
            ? caps.CurrentExtent.Width
            : Math.Clamp((uint)requestedWidth, caps.MinImageExtent.Width, caps.MaxImageExtent.Width);
        uint targetH = caps.CurrentExtent.Height != uint.MaxValue
            ? caps.CurrentExtent.Height
            : Math.Clamp((uint)requestedHeight, caps.MinImageExtent.Height, caps.MaxImageExtent.Height);

        if (targetW == 0 || targetH == 0)
        {
            return false;
        }

        Recreate(caps, targetW, targetH);
        return true;
    }

    private void Recreate(in SurfaceCapabilitiesKHR caps, uint width, uint height)
    {
        _device.WaitIdle();

        SurfaceFormatKHR chosenFormat = ChooseFormat();
        uint presentMode = ChoosePresentMode();

        uint imageCount = Math.Max(2u, caps.MinImageCount);
        if (caps.MaxImageCount > 0 && imageCount > caps.MaxImageCount)
        {
            imageCount = caps.MaxImageCount;
        }

        uint usage = Vk.ImageUsage.Color | Vk.ImageUsage.TransferDst;
        if ((caps.SupportedUsageFlags & Vk.ImageUsage.TransferDst) == 0)
        {
            throw new VkException("vulkan: swapchain does not support TRANSFER_DST");
        }

        nint oldSwapchain = _swapchain;
        var ci = new SwapchainCreateInfoKHR
        {
            SType = Vk.StructureType.SwapchainCreateInfoKHR,
            Surface = _surface,
            MinImageCount = imageCount,
            ImageFormat = chosenFormat.Format,
            ImageColorSpace = chosenFormat.ColorSpace,
            ImageExtent = new Extent2D { Width = width, Height = height },
            ImageArrayLayers = 1,
            ImageUsage = usage,
            ImageSharingMode = Vk.SharingMode.Exclusive,
            PreTransform = (caps.SupportedTransforms & Vk.SurfaceTransformIdentity) != 0
                ? Vk.SurfaceTransformIdentity
                : caps.CurrentTransform,
            CompositeAlpha = Vk.CompositeAlphaOpaque,
            PresentMode = presentMode,
            Clipped = 1,
            OldSwapchain = oldSwapchain,
        };

        nint nextSwapchain = 0;
        Loader.Check("vkCreateSwapchainKHR", _device.Functions.CreateSwapchainKHR(_device.Handle, &ci, null, &nextSwapchain));

        if (oldSwapchain != 0)
        {
            _device.Functions.DestroySwapchainKHR(_device.Handle, oldSwapchain, null);
        }
        _swapchain = nextSwapchain;

        uint count = 0;
        Loader.Check("vkGetSwapchainImagesKHR", _device.Functions.GetSwapchainImagesKHR(_device.Handle, _swapchain, &count, null));
        _images = new nint[count];
        fixed (nint* p = _images)
        {
            Loader.Check("vkGetSwapchainImagesKHR", _device.Functions.GetSwapchainImagesKHR(_device.Handle, _swapchain, &count, p));
        }

        RebuildRenderSemaphores(_images.Length);

        // Rebuild the single persistent offscreen backing image if size or format changed.
        if (_backing is null || _backing.Width != (int)width || _backing.Height != (int)height || _backing.Format != chosenFormat.Format)
        {
            _allocator.DestroyImage(_backing);
            const uint backingUsage = Vk.ImageUsage.Color | Vk.ImageUsage.TransferSrc | Vk.ImageUsage.TransferDst | Vk.ImageUsage.Sampled;
            _backing = _allocator.CreateImage((int)width, (int)height, chosenFormat.Format, backingUsage);
            BackingValid = false;
        }

        Width = (int)width;
        Height = (int)height;
        Format = chosenFormat.Format;
        NeedsRecreate = false;
    }

    private void RebuildRenderSemaphores(int count)
    {
        foreach (nint sem in _renderFinished)
        {
            if (sem != 0)
            {
                _device.Functions.DestroySemaphore(_device.Handle, sem, null);
            }
        }
        _renderFinished = new nint[count];
        var sci = new SemaphoreCreateInfo { SType = Vk.StructureType.SemaphoreCreateInfo };
        for (int i = 0; i < count; i++)
        {
            nint sem = 0;
            Loader.Check("vkCreateSemaphore", _device.Functions.CreateSemaphore(_device.Handle, &sci, null, &sem));
            _renderFinished[i] = sem;
        }
    }

    private SurfaceFormatKHR ChooseFormat()
    {
        uint count = 0;
        Loader.Check("vkGetPhysicalDeviceSurfaceFormatsKHR",
            _device.Inst.GetPhysicalDeviceSurfaceFormatsKHR(_device.Physical, _surface, &count, null));
        if (count == 0)
        {
            throw new VkException("vulkan: surface reports no formats");
        }
        var formats = new SurfaceFormatKHR[count];
        fixed (SurfaceFormatKHR* p = formats)
        {
            Loader.Check("vkGetPhysicalDeviceSurfaceFormatsKHR",
                _device.Inst.GetPhysicalDeviceSurfaceFormatsKHR(_device.Physical, _surface, &count, p));
        }

        // shader.glsl outputs sRGB-encoded premultiplied color directly, so prefer UNORM (not SRGB).
        foreach (SurfaceFormatKHR fmt in formats)
        {
            if (fmt.ColorSpace == Vk.ColorSpaceSrgbNonlinear && fmt.Format == Vk.Format.B8G8R8A8Unorm)
            {
                return fmt;
            }
        }
        foreach (SurfaceFormatKHR fmt in formats)
        {
            if (fmt.ColorSpace == Vk.ColorSpaceSrgbNonlinear && fmt.Format == Vk.Format.R8G8B8A8Unorm)
            {
                return fmt;
            }
        }
        return formats[0];
    }

    private uint ChoosePresentMode()
    {
        // FIFO is guaranteed by the Vulkan spec and paces cleanly with DWM without spinning the GPU.
        return Vk.PresentMode.Fifo;
    }

    /// <summary>Acquires the next swapchain image. Returns false if the swapchain is out of date and needs recreation.</summary>
    public bool TryAcquireNextImage(nint signalSemaphore, out uint imageIndex, out nint renderFinishedSemaphore)
    {
        uint idx = 0;
        int res = _device.Functions.AcquireNextImageKHR(_device.Handle, _swapchain, ulong.MaxValue, signalSemaphore, 0, &idx);
        if (res == Vk.Result.ErrorOutOfDate)
        {
            NeedsRecreate = true;
            imageIndex = 0;
            renderFinishedSemaphore = 0;
            return false;
        }
        if (res == Vk.Result.Suboptimal)
        {
            NeedsRecreate = true;
        }
        else
        {
            Loader.Check("vkAcquireNextImageKHR", res);
        }
        imageIndex = idx;
        renderFinishedSemaphore = _renderFinished[idx];
        return true;
    }

    /// <summary>Copies the single persistent backing image into the acquired swapchain image and transitions it to PRESENT_SRC.</summary>
    public void RecordCopyBackingToSwapchain(nint commandBuffer, uint imageIndex)
    {
        GpuImage backing = Backing;
        nint swapImage = _images[imageIndex];

        backing.Transition(_device.Functions, commandBuffer, Vk.ImageLayout.TransferSrc);
        GpuImage.RecordBarrier(_device.Functions, commandBuffer, swapImage, Vk.ImageLayout.Undefined, Vk.ImageLayout.TransferDst);

        var copy = new ImageCopy
        {
            Src = new ImageSubresourceLayers { Aspect = Vk.ImageAspectColor, Layers = 1 },
            Dst = new ImageSubresourceLayers { Aspect = Vk.ImageAspectColor, Layers = 1 },
            Extent = new Extent3D { Width = (uint)Width, Height = (uint)Height, Depth = 1 },
        };
        _device.Functions.CmdCopyImage(
            commandBuffer,
            backing.Handle, Vk.ImageLayout.TransferSrc,
            swapImage, Vk.ImageLayout.TransferDst,
            1, &copy);

        GpuImage.RecordBarrier(_device.Functions, commandBuffer, swapImage, Vk.ImageLayout.TransferDst, Vk.ImageLayout.PresentSrc);
    }

    public void Present(uint imageIndex, nint waitSemaphore)
    {
        nint swapchain = _swapchain;
        var info = new PresentInfoKHR
        {
            SType = Vk.StructureType.PresentInfoKHR,
            WaitSemaphoreCount = 1,
            WaitSemaphores = &waitSemaphore,
            SwapchainCount = 1,
            Swapchains = &swapchain,
            ImageIndices = &imageIndex,
        };
        int res;
        lock (_device.QueueLock)
        {
            res = _device.Functions.QueuePresentKHR(_device.Queue, &info);
        }
        if (res == Vk.Result.ErrorOutOfDate || res == Vk.Result.Suboptimal)
        {
            NeedsRecreate = true;
        }
        else
        {
            Loader.Check("vkQueuePresentKHR", res);
        }
    }

    public void Dispose()
    {
        if (_swapchain != 0 || _backing != null)
        {
            _device.WaitIdle();
        }
        _allocator.DestroyImage(_backing);
        _backing = null;

        foreach (nint sem in _renderFinished)
        {
            if (sem != 0)
            {
                _device.Functions.DestroySemaphore(_device.Handle, sem, null);
            }
        }
        _renderFinished = [];

        if (_swapchain != 0)
        {
            _device.Functions.DestroySwapchainKHR(_device.Handle, _swapchain, null);
            _swapchain = 0;
        }
        if (_surface != 0)
        {
            _device.Inst.DestroySurfaceKHR(_device.Instance, _surface, null);
            _surface = 0;
        }
    }
}
