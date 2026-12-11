// Ported in spirit from MyGo (MIT), internal/gpu/vulkan/mem.go.
// Sub-allocates device memory from 16 MiB blocks via a coalescing first-fit
// free list, keeping dedicated allocations only for large images (>= 4 MiB).

using System.Runtime.CompilerServices;
using Luno.Vulkan.Interop;

namespace Luno.Vulkan.Memory;

internal readonly record struct MemorySpan(ulong Offset, ulong Size);

/// <summary>A single VkDeviceMemory block managed by a coalescing first-fit free list.</summary>
internal sealed unsafe class MemoryBlock(nint memory, ulong size, int memoryTypeIndex, byte* mappedPtr)
{
    public nint Memory { get; } = memory;
    public ulong Size { get; } = size;
    public int MemoryTypeIndex { get; } = memoryTypeIndex;
    public byte* MappedPtr { get; } = mappedPtr;
    public ulong Used { get; private set; }

    private readonly List<MemorySpan> _free = [new(0, size)];

    internal int FreeSpanCount => _free.Count;

    /// <summary>Takes <paramref name="size"/> bytes aligned to <paramref name="align"/>, first fit.</summary>
    public bool TryTake(ulong size, ulong align, out ulong offset)
    {
        if (align < 1)
        {
            align = 1;
        }
        for (int i = 0; i < _free.Count; i++)
        {
            MemorySpan span = _free[i];
            ulong aligned = AlignUp(span.Offset, align);
            ulong end = span.Offset + span.Size;
            if (aligned < span.Offset || aligned + size > end)
            {
                continue;
            }

            bool hasBefore = aligned > span.Offset;
            bool hasAfter = aligned + size < end;
            if (hasBefore && hasAfter)
            {
                _free[i] = new MemorySpan(span.Offset, aligned - span.Offset);
                _free.Insert(i + 1, new MemorySpan(aligned + size, end - (aligned + size)));
            }
            else if (hasBefore)
            {
                _free[i] = new MemorySpan(span.Offset, aligned - span.Offset);
            }
            else if (hasAfter)
            {
                _free[i] = new MemorySpan(aligned + size, end - (aligned + size));
            }
            else
            {
                _free.RemoveAt(i);
            }

            Used += size;
            offset = aligned;
            return true;
        }
        offset = 0;
        return false;
    }

    /// <summary>Returns a previously taken span and coalesces adjacent free spans.</summary>
    public void Give(ulong offset, ulong size)
    {
        Used -= size;
        int i = 0;
        while (i < _free.Count && _free[i].Offset < offset)
        {
            i++;
        }
        _free.Insert(i, new MemorySpan(offset, size));

        // Merge with next neighbor if contiguous.
        if (i + 1 < _free.Count && _free[i].Offset + _free[i].Size == _free[i + 1].Offset)
        {
            _free[i] = new MemorySpan(_free[i].Offset, _free[i].Size + _free[i + 1].Size);
            _free.RemoveAt(i + 1);
        }
        // Merge with previous neighbor if contiguous.
        if (i > 0 && _free[i - 1].Offset + _free[i - 1].Size == _free[i].Offset)
        {
            _free[i - 1] = new MemorySpan(_free[i - 1].Offset, _free[i - 1].Size + _free[i].Size);
            _free.RemoveAt(i);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ulong AlignUp(ulong value, ulong align) => (value + align - 1) / align * align;
}

internal unsafe struct DeviceAllocation
{
    public nint Memory;
    public ulong Offset;
    public ulong Size;
    public MemoryBlock? Block;
    public byte* MappedPtr;
}

/// <summary>Sub-allocator for a Vulkan renderer's images and host buffers.</summary>
internal sealed unsafe class DeviceAllocator(SharedDevice device) : IDisposable
{
    public const ulong BlockSize = 16UL << 20;      // 16 MiB
    public const ulong DedicatedSize = 4UL << 20;   // 4 MiB

    private readonly List<MemoryBlock> _blocks = [];

    public ulong TotalAllocated { get; private set; }

    public DeviceAllocation Allocate(in MemoryRequirements req, uint wantFlags, uint preferFlags = 0, bool dedicated = false)
    {
        int typeIndex = device.MemoryType(req.TypeBits, wantFlags, preferFlags);
        if (typeIndex < 0)
        {
            throw new VkException("vulkan: no suitable memory type");
        }
        bool hostVisible = (wantFlags & Vk.MemoryProperty.HostVisible) != 0;
        if (dedicated || req.Size >= DedicatedSize)
        {
            nint mem = AllocateRaw(req.Size, typeIndex, hostVisible, out byte* ptr);
            return new DeviceAllocation { Memory = mem, Offset = 0, Size = req.Size, Block = null, MappedPtr = ptr };
        }

        ulong align = Math.Max(req.Alignment, 1);
        foreach (MemoryBlock block in _blocks)
        {
            if (block.MemoryTypeIndex == typeIndex && block.TryTake(req.Size, align, out ulong off))
            {
                return new DeviceAllocation
                {
                    Memory = block.Memory,
                    Offset = off,
                    Size = req.Size,
                    Block = block,
                    MappedPtr = block.MappedPtr != null ? block.MappedPtr + off : null,
                };
            }
        }

        nint newMem = AllocateRaw(BlockSize, typeIndex, hostVisible, out byte* newPtr);
        var created = new MemoryBlock(newMem, BlockSize, typeIndex, newPtr);
        _blocks.Add(created);
        if (!created.TryTake(req.Size, align, out ulong offset))
        {
            throw new VkException("vulkan: fresh memory block cannot fit allocation");
        }
        return new DeviceAllocation
        {
            Memory = created.Memory,
            Offset = offset,
            Size = req.Size,
            Block = created,
            MappedPtr = created.MappedPtr != null ? created.MappedPtr + offset : null,
        };
    }

    public nint AllocateRaw(ulong size, int memoryTypeIndex, bool map, out byte* mappedPtr)
    {
        var info = new MemoryAllocateInfo
        {
            SType = Vk.StructureType.MemoryAllocateInfo,
            Size = size,
            TypeIndex = (uint)memoryTypeIndex,
        };
        nint mem = 0;
        Loader.Check("vkAllocateMemory", device.Functions.AllocateMemory(device.Handle, &info, null, &mem));
        mappedPtr = null;
        if (map)
        {
            void* mapped = null;
            int res = device.Functions.MapMemory(device.Handle, mem, 0, ulong.MaxValue, 0, &mapped);
            if (res < 0)
            {
                device.Functions.FreeMemory(device.Handle, mem, null);
                Loader.Check("vkMapMemory", res);
            }
            mappedPtr = (byte*)mapped;
        }
        TotalAllocated += size;
        return mem;
    }

    public void Free(in DeviceAllocation allocation)
    {
        if (allocation.Memory == 0)
        {
            return;
        }
        if (allocation.Block is { } block)
        {
            block.Give(allocation.Offset, allocation.Size);
            return;
        }
        device.Functions.FreeMemory(device.Handle, allocation.Memory, null);
        TotalAllocated -= allocation.Size;
    }

    public void FreeRaw(nint memory, ulong size)
    {
        if (memory == 0)
        {
            return;
        }
        device.Functions.FreeMemory(device.Handle, memory, null);
        TotalAllocated -= size;
    }

    /// <summary>Releases completely unused device memory blocks back to the driver.</summary>
    public void Trim()
    {
        for (int i = _blocks.Count - 1; i >= 0; i--)
        {
            if (_blocks[i].Used == 0)
            {
                device.Functions.FreeMemory(device.Handle, _blocks[i].Memory, null);
                TotalAllocated -= _blocks[i].Size;
                _blocks.RemoveAt(i);
            }
        }
    }

    public GpuImage CreateImage(int width, int height, uint format, uint usage)
    {
        if (width <= 0 || height <= 0 || width > device.MaxImage || height > device.MaxImage)
        {
            throw new VkException($"vulkan: invalid image dimensions {width}x{height}");
        }
        var ci = new ImageCreateInfo
        {
            SType = Vk.StructureType.ImageCreateInfo,
            ImageType = Vk.ImageType2D,
            Format = format,
            Extent = new Extent3D { Width = (uint)width, Height = (uint)height, Depth = 1 },
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = Vk.SampleCount1,
            Tiling = Vk.ImageTilingOptimal,
            Usage = usage,
            Sharing = Vk.SharingMode.Exclusive,
            InitialLayout = Vk.ImageLayout.Undefined,
        };
        nint image = 0;
        Loader.Check("vkCreateImage", device.Functions.CreateImage(device.Handle, &ci, null, &image));
        try
        {
            MemoryRequirements req = default;
            device.Functions.GetImageMemoryRequirements(device.Handle, image, &req);
            DeviceAllocation alloc = Allocate(in req, Vk.MemoryProperty.DeviceLocal);
            try
            {
                Loader.Check("vkBindImageMemory", device.Functions.BindImageMemory(device.Handle, image, alloc.Memory, alloc.Offset));
                var vci = new ImageViewCreateInfo
                {
                    SType = Vk.StructureType.ImageViewCreateInfo,
                    Image = image,
                    ViewType = Vk.ImageViewType2D,
                    Format = format,
                    SubresourceRange = new ImageSubresourceRange { Aspect = Vk.ImageAspectColor, Levels = 1, Layers = 1 },
                };
                nint view = 0;
                Loader.Check("vkCreateImageView", device.Functions.CreateImageView(device.Handle, &vci, null, &view));
                return new GpuImage(image, view, alloc, width, height, format);
            }
            catch
            {
                Free(in alloc);
                throw;
            }
        }
        catch
        {
            device.Functions.DestroyImage(device.Handle, image, null);
            throw;
        }
    }

    public void DestroyImage(GpuImage? image)
    {
        if (image is null)
        {
            return;
        }
        if (image.View != 0)
        {
            device.Functions.DestroyImageView(device.Handle, image.View, null);
        }
        if (image.Handle != 0)
        {
            device.Functions.DestroyImage(device.Handle, image.Handle, null);
        }
        Free(in image.Allocation);
        image.Clear();
    }

    public HostBuffer CreateHostBuffer(ulong size, bool preferCached = false)
    {
        const uint usage = Vk.BufferUsage.TransferSrc | Vk.BufferUsage.TransferDst | Vk.BufferUsage.Storage | Vk.BufferUsage.Uniform;
        var ci = new BufferCreateInfo
        {
            SType = Vk.StructureType.BufferCreateInfo,
            Size = size,
            Usage = usage,
            Sharing = Vk.SharingMode.Exclusive,
        };
        nint buf = 0;
        Loader.Check("vkCreateBuffer", device.Functions.CreateBuffer(device.Handle, &ci, null, &buf));
        try
        {
            MemoryRequirements req = default;
            device.Functions.GetBufferMemoryRequirements(device.Handle, buf, &req);
            uint prefer = preferCached ? Vk.MemoryProperty.HostCached : 0u;
            int typeIndex = device.MemoryType(req.TypeBits, Vk.MemoryProperty.HostVisible | Vk.MemoryProperty.HostCoherent, prefer);
            if (typeIndex < 0)
            {
                throw new VkException("vulkan: no host-visible coherent memory");
            }
            nint mem = AllocateRaw(req.Size, typeIndex, map: true, out byte* ptr);
            try
            {
                Loader.Check("vkBindBufferMemory", device.Functions.BindBufferMemory(device.Handle, buf, mem, 0));
                return new HostBuffer(buf, mem, ptr, req.Size);
            }
            catch
            {
                FreeRaw(mem, req.Size);
                throw;
            }
        }
        catch
        {
            device.Functions.DestroyBuffer(device.Handle, buf, null);
            throw;
        }
    }

    public void DestroyHostBuffer(HostBuffer? buffer)
    {
        if (buffer is null)
        {
            return;
        }
        if (buffer.Handle != 0)
        {
            device.Functions.DestroyBuffer(device.Handle, buffer.Handle, null);
        }
        FreeRaw(buffer.Memory, buffer.Size);
        buffer.Clear();
    }

    public void Dispose()
    {
        foreach (MemoryBlock block in _blocks)
        {
            device.Functions.FreeMemory(device.Handle, block.Memory, null);
            TotalAllocated -= block.Size;
        }
        _blocks.Clear();
    }
}

/// <summary>A 2D device-local image with its view and tracked layout.</summary>
internal sealed class GpuImage(nint handle, nint view, DeviceAllocation allocation, int width, int height, uint format)
{
    public nint Handle { get; private set; } = handle;
    public nint View { get; private set; } = view;
    public DeviceAllocation Allocation = allocation;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public uint Format { get; } = format;
    public uint Layout { get; set; } = Vk.ImageLayout.Undefined;

    public unsafe void Transition(DeviceFuncs vk, nint commandBuffer, uint newLayout)
    {
        if (Layout == newLayout)
        {
            return;
        }
        RecordBarrier(vk, commandBuffer, Handle, Layout, newLayout);
        Layout = newLayout;
    }

    public static unsafe void RecordBarrier(DeviceFuncs vk, nint commandBuffer, nint image, uint oldLayout, uint newLayout)
    {
        uint srcStage = oldLayout == Vk.ImageLayout.Undefined ? Vk.PipelineStage.Top : Vk.PipelineStage.AllCommands;
        var barrier = new ImageMemoryBarrier
        {
            SType = Vk.StructureType.ImageMemoryBarrier,
            Src = oldLayout == Vk.ImageLayout.Undefined ? 0u : Vk.Access.MemoryWrite,
            Dst = Vk.Access.MemoryRead | Vk.Access.MemoryWrite,
            OldLayout = oldLayout,
            NewLayout = newLayout,
            SrcFamily = Vk.QueueFamilyIgnored,
            DstFamily = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = new ImageSubresourceRange { Aspect = Vk.ImageAspectColor, Levels = 1, Layers = 1 },
        };
        vk.CmdPipelineBarrier(commandBuffer, srcStage, Vk.PipelineStage.AllCommands, 0, 0, null, 0, null, 1, &barrier);
    }

    internal void Clear()
    {
        Handle = 0;
        View = 0;
        Allocation = default;
    }
}

/// <summary>A persistently mapped host-visible buffer for per-frame uploads.</summary>
internal sealed unsafe class HostBuffer(nint handle, nint memory, byte* ptr, ulong size)
{
    public nint Handle { get; private set; } = handle;
    public nint Memory { get; private set; } = memory;
    public byte* Ptr { get; private set; } = ptr;
    public ulong Size { get; private set; } = size;
    public ulong Used { get; private set; }

    public void Reset() => Used = 0;

    public bool TryReserve(int byteCount, ulong align, out ulong offset, out Span<byte> span)
    {
        ulong need = (ulong)Math.Max(byteCount, 16);
        ulong at = MemoryBlock.AlignUp(Used, Math.Max(align, 1));
        if (at + need > Size)
        {
            offset = 0;
            span = default;
            return false;
        }
        Used = at + need;
        offset = at;
        span = new Span<byte>(Ptr + at, byteCount);
        return true;
    }

    internal void Clear()
    {
        Handle = 0;
        Memory = 0;
        Ptr = null;
        Size = 0;
        Used = 0;
    }
}
