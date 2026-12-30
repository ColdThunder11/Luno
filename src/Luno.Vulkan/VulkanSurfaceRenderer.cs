// Windowed Vulkan surface renderer: pairs VulkanSwapchain (with a single
// persistent offscreen backing image) with VulkanScenePass and a 2-slot frame ring.

using System.Runtime.InteropServices;
using Luno.Core;
using Luno.Platform;
using Luno.Scene;
using Luno.Vulkan.Interop;
using Luno.Vulkan.Memory;
using Luno.Vulkan.Swapchain;

namespace Luno.Vulkan;

/// <summary>Draws a <see cref="Scene.Scene"/> onto a platform surface with Vulkan.</summary>
public sealed unsafe class VulkanSurfaceRenderer : ISurfaceRenderer
{
    private const int RingSize = 2;

    private readonly SharedDevice _device;
    private readonly DeviceAllocator? _allocator;
    private readonly VulkanSwapchain? _swapchain;
    private readonly VulkanScenePass? _pass;
    private readonly Differ _differ = new() { Reach = 2f };
    private readonly FrameSlot[] _slots = new FrameSlot[RingSize];
    private int _slotIndex;
    private bool _deviceLost;
    private bool _disposed;

    public string Name => $"Vulkan ({_device.Name})";
    public string DeviceName => _device.Name;
    public int Width => _swapchain?.Width ?? 0;
    public int Height => _swapchain?.Height ?? 0;

    private VulkanSurfaceRenderer(SharedDevice device, SurfaceNative native)
    {
        _device = device;
        try
        {
            _allocator = new DeviceAllocator(device);
            _swapchain = new VulkanSwapchain(device, _allocator, native);
            _pass = new VulkanScenePass(device, _allocator);
            for (int i = 0; i < RingSize; i++)
            {
                _slots[i] = _pass.CreateFrameSlot(withImageAvailableSemaphore: true);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Creates a Vulkan renderer bound to <paramref name="surface"/>:
    /// a window's, on Windows or on Linux. Throws <see cref="NoGpuException"/>
    /// when no hardware GPU is available.</summary>
    public static VulkanSurfaceRenderer Create(ISurface surface, bool allowSoftware = false)
    {
        SurfaceNative native = surface.Native;
        if (native.Hwnd == 0 && native.XlibWindow == 0)
        {
            throw new VkException("vulkan: surface has no window Vulkan presents to");
        }
        SharedDevice device = Devices.Acquire(allowSoftware);
        return new VulkanSurfaceRenderer(device, native);
    }

    /// <summary>Marks the swapchain as needing resize/recreation on the next frame.</summary>
    public void InvalidateSize()
    {
        if (_swapchain is not null) _swapchain.NeedsRecreate = true;
        _differ.Invalidate();
    }

    /// <summary>Renders <paramref name="scene"/> into the single persistent backing image and presents it via the swapchain.
    /// Returns false if the surface is minimized (0x0) or skipped for recreation.</summary>
    public bool Render(Scene.Scene scene)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return RenderCore(scene);
        }
        catch (VkException ex) when (ex.IsDeviceLost)
        {
            _deviceLost = true;
            throw new SurfaceDeviceLostException(ex.Message, ex);
        }
    }

    private bool RenderCore(Scene.Scene scene)
    {
        int width = scene.Width;
        int height = scene.Height;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        // Fast zero-damage exit BEFORE waiting on fences or acquiring a swapchain image:
        // when the backing image is still valid and Differ reports 0 changed rects, do 0 GPU work and 0 Present!
        bool diffComputed = false;
        List<IntRect>? diffRects = null;
        bool diffOk = false;
        if (_swapchain!.BackingValid && !_swapchain.NeedsRecreate && _swapchain.Width == width && _swapchain.Height == height)
        {
            (diffRects, diffOk) = _differ.Diff(scene);
            diffComputed = true;
            if (diffOk && diffRects.Count == 0)
            {
                if (!_differ.MatchesLastFrame(scene))
                {
                    _differ.Remember(scene);
                }
                return true;
            }
        }

        if (!_swapchain.EnsureReady(width, height))
        {
            return false;
        }

        FrameSlot slot = _slots[_slotIndex];
        nint fence = slot.Fence;
        Loader.Check("vkWaitForFences", _device.Functions.WaitForFences(_device.Handle, 1, &fence, 1, ulong.MaxValue));

        if (!_swapchain.TryAcquireNextImage(slot.ImageAvailable, out uint imageIndex, out nint renderFinished))
        {
            if (!_swapchain.EnsureReady(width, height))
            {
                return false;
            }
            if (!_swapchain.TryAcquireNextImage(slot.ImageAvailable, out imageIndex, out renderFinished))
            {
                return false;
            }
        }

        Loader.Check("vkResetCommandPool", _device.Functions.ResetCommandPool(_device.Handle, slot.CommandPool, 0));
        slot.ResetForFrame(_device, _allocator!);

        var beginInfo = new CommandBufferBeginInfo
        {
            SType = Vk.StructureType.CommandBufferBeginInfo,
            Flags = Vk.CommandBufferUsageOneTimeSubmit,
        };
        Loader.Check("vkBeginCommandBuffer", _device.Functions.BeginCommandBuffer(slot.CommandBuffer, &beginInfo));

        ReadOnlySpan<IntRect> damageSpan = default;
        bool extentMismatch = _swapchain.Width != width || _swapchain.Height != height;
        if (!_swapchain.BackingValid || extentMismatch)
        {
            _differ.Invalidate();
            _ = _differ.Diff(scene);
        }
        else
        {
            if (!diffComputed)
            {
                (diffRects, diffOk) = _differ.Diff(scene);
            }
            if (diffOk && diffRects is { Count: > 0 })
            {
                if (scene.Effects.Count > 0)
                {
                    diffRects = _differ.AddBackdrops(scene, diffRects);
                }
                ReadOnlySpan<IntRect> candidate = CollectionsMarshal.AsSpan(diffRects);
                if (!DamageRects.ExceedsAreaThreshold(candidate, width, height))
                {
                    damageSpan = candidate;
                }
            }
        }

        _pass!.RecordScene(slot, _swapchain.Backing, scene, damageSpan);
        _differ.Remember(scene);
        _swapchain.BackingValid = !extentMismatch;
        _swapchain.RecordCopyBackingToSwapchain(slot.CommandBuffer, imageIndex);

        Loader.Check("vkEndCommandBuffer", _device.Functions.EndCommandBuffer(slot.CommandBuffer));

        // Reset fence immediately before Submit so any exception during recording cannot leave the fence permanently unsignaled.
        Loader.Check("vkResetFences", _device.Functions.ResetFences(_device.Handle, 1, &fence));
        _device.Submit(slot.CommandBuffer, slot.Fence, slot.ImageAvailable, renderFinished);
        _swapchain.Present(imageIndex, renderFinished);

        _slotIndex = (_slotIndex + 1) % RingSize;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (!_deviceLost)
        {
            try { _device.WaitIdle(); }
            catch (VkException ex) when (ex.IsDeviceLost) { _deviceLost = true; }
        }
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is { } slot)
            {
                slot.Dispose(_device, _allocator!);
                _slots[i] = null!;
            }
        }
        _pass?.Dispose();
        _swapchain?.Dispose();
        _allocator?.Dispose();
        if (_deviceLost) Devices.DiscardLost(_device);
        else Devices.Keep(_device);
    }
}
