// Headless Vulkan offscreen renderer: renders a Scene into a device-local
// R8G8B8A8_UNORM image and reads back premultiplied RGBA8888 pixels for
// pixel-by-pixel comparison against Luno.Raster and automated tests.

using Luno.Core;
using Luno.Vulkan.Interop;
using Luno.Vulkan.Memory;

namespace Luno.Vulkan;

/// <summary>Renders <see cref="Scene.Scene"/>s offscreen on Vulkan and reads back premultiplied RGBA8888 pixels.</summary>
public sealed unsafe class VulkanOffscreenRenderer : IDisposable
{
    private readonly SharedDevice _device;
    private readonly DeviceAllocator _allocator;
    private readonly VulkanScenePass _pass;
    private readonly FrameSlot _slot;

    private GpuImage? _target;
    private HostBuffer? _readback;
    private bool _disposed;

    public string DeviceName => _device.Name;

    private VulkanOffscreenRenderer(SharedDevice device)
    {
        _device = device;
        _allocator = new DeviceAllocator(device);
        try
        {
            _pass = new VulkanScenePass(device, _allocator);
            _slot = _pass.CreateFrameSlot(withImageAvailableSemaphore: false);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public static VulkanOffscreenRenderer Create(bool allowSoftware = false)
    {
        SharedDevice device = Devices.Acquire(allowSoftware);
        try
        {
            return new VulkanOffscreenRenderer(device);
        }
        catch
        {
            Devices.Release(device);
            throw;
        }
    }

    /// <summary>Renders <paramref name="scene"/> offscreen and returns tightly packed premultiplied RGBA8888 bytes.
    /// Pass <paramref name="damage"/> to perform an incremental dirty-rect update on top of the previous offscreen frame.</summary>
    public byte[] RenderToPremulRgba(Scene.Scene scene, IntRect? damage = null)
    {
        if (damage is { } dmg)
        {
            ReadOnlySpan<IntRect> single = [dmg];
            return RenderToPremulRgba(scene, single);
        }
        return RenderToPremulRgba(scene, ReadOnlySpan<IntRect>.Empty);
    }

    /// <summary>Renders <paramref name="scene"/> offscreen with multi-rectangle incremental dirty-rect updates.</summary>
    public byte[] RenderToPremulRgba(Scene.Scene scene, ReadOnlySpan<IntRect> damageRects)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int width = scene.Width;
        int height = scene.Height;
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        EnsureTarget(width, height);

        nint fence = _slot.Fence;
        Loader.Check("vkWaitForFences", _device.Functions.WaitForFences(_device.Handle, 1, &fence, 1, ulong.MaxValue));
        Loader.Check("vkResetFences", _device.Functions.ResetFences(_device.Handle, 1, &fence));
        Loader.Check("vkResetCommandPool", _device.Functions.ResetCommandPool(_device.Handle, _slot.CommandPool, 0));
        Loader.Check("vkResetDescriptorPool", _device.Functions.ResetDescriptorPool(_device.Handle, _slot.DescriptorPool, 0));
        _slot.ResetForFrame(_allocator);

        var beginInfo = new CommandBufferBeginInfo
        {
            SType = Vk.StructureType.CommandBufferBeginInfo,
            Flags = Vk.CommandBufferUsageOneTimeSubmit,
        };
        Loader.Check("vkBeginCommandBuffer", _device.Functions.BeginCommandBuffer(_slot.CommandBuffer, &beginInfo));

        _pass.RecordScene(_slot, _target!, scene, damageRects);

        // Copy rendered offscreen image to cached host-visible readback buffer.
        _target!.Transition(_device.Functions, _slot.CommandBuffer, Vk.ImageLayout.TransferSrc);
        var copy = new BufferImageCopy
        {
            Offset = 0,
            SubresourceLayers = new ImageSubresourceLayers { Aspect = Vk.ImageAspectColor, Layers = 1 },
            ImageOffset = default,
            ImageExtent = new Extent3D { Width = (uint)width, Height = (uint)height, Depth = 1 },
        };
        _device.Functions.CmdCopyImageToBuffer(_slot.CommandBuffer, _target.Handle, Vk.ImageLayout.TransferSrc, _readback!.Handle, 1, &copy);

        Loader.Check("vkEndCommandBuffer", _device.Functions.EndCommandBuffer(_slot.CommandBuffer));

        _device.Submit(_slot.CommandBuffer, _slot.Fence, wait: 0, signal: 0);
        Loader.Check("vkWaitForFences", _device.Functions.WaitForFences(_device.Handle, 1, &fence, 1, ulong.MaxValue));

        int byteCount = width * height * 4;
        byte[] result = new byte[byteCount];
        new ReadOnlySpan<byte>(_readback.Ptr, byteCount).CopyTo(result);
        return result;
    }

    private void EnsureTarget(int width, int height)
    {
        if (_target is null || _target.Width != width || _target.Height != height)
        {
            _device.WaitIdle();
            _allocator.DestroyImage(_target);
            _target = _allocator.CreateImage(width, height, Vk.Format.R8G8B8A8Unorm, Vk.ImageUsage.Color | Vk.ImageUsage.TransferSrc | Vk.ImageUsage.Sampled);
        }
        ulong need = (ulong)width * (ulong)height * 4;
        if (_readback is null || _readback.Size < need)
        {
            _device.WaitIdle();
            _allocator.DestroyHostBuffer(_readback);
            _readback = _allocator.CreateHostBuffer(Math.Max(need, 4096), preferCached: true);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _device.WaitIdle();
        _slot?.Dispose(_device, _allocator);
        _pass?.Dispose();
        _allocator.DestroyHostBuffer(_readback);
        _allocator.DestroyImage(_target);
        _allocator.Dispose();
        Devices.Keep(_device);
    }
}
