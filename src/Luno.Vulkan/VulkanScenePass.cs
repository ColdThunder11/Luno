// Shared Vulkan Scene rendering core used by both VulkanSurfaceRenderer
// (windowed swapchain) and VulkanOffscreenRenderer (headless readback).

using System.Numerics;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.Gpu;
using Luno.Scene;
using Luno.Vulkan.Interop;
using Luno.Vulkan.Memory;
using Luno.Vulkan.Shaders;

namespace Luno.Vulkan;

internal sealed unsafe class FrameSlot
{
    public nint CommandPool { get; }
    public nint CommandBuffer { get; }
    public nint Fence { get; }
    public nint ImageAvailable { get; }
    public nint ActiveDescriptorPool => _descriptorPools[_activePoolIndex];

    private readonly List<nint> _descriptorPools = [];
    private int _activePoolIndex;
    private readonly List<HostBuffer> _uploads = [];
    private readonly List<GpuImage> _garbage = [];

    public FrameSlot(nint commandPool, nint commandBuffer, nint fence, nint imageAvailable, nint descriptorPool)
    {
        CommandPool = commandPool;
        CommandBuffer = commandBuffer;
        Fence = fence;
        ImageAvailable = imageAvailable;
        if (descriptorPool != 0) _descriptorPools.Add(descriptorPool);
    }

    public void ResetForFrame(SharedDevice device, DeviceAllocator allocator)
    {
        for (int i = 0; i < _descriptorPools.Count; i++)
        {
            Loader.Check("vkResetDescriptorPool", device.Functions.ResetDescriptorPool(device.Handle, _descriptorPools[i], 0));
        }
        _activePoolIndex = 0;
        foreach (GpuImage old in _garbage)
        {
            allocator.DestroyImage(old);
        }
        _garbage.Clear();
        foreach (HostBuffer buf in _uploads)
        {
            buf.Reset();
        }
    }

    public nint AdvanceDescriptorPool(Func<nint> createPool)
    {
        _activePoolIndex++;
        if (_activePoolIndex >= _descriptorPools.Count)
        {
            _descriptorPools.Add(createPool());
        }
        return _descriptorPools[_activePoolIndex];
    }

    public void DeferDestroy(GpuImage image) => _garbage.Add(image);

    public Span<byte> Upload(DeviceAllocator allocator, ulong align, int byteCount, out nint buffer, out ulong offset)
    {
        foreach (HostBuffer buf in _uploads)
        {
            if (buf.TryReserve(byteCount, align, out offset, out Span<byte> span))
            {
                buffer = buf.Handle;
                return span;
            }
        }
        ulong size = 1UL << 18; // 256 KiB initial
        ulong need = (ulong)Math.Max(byteCount, 16);
        while (size < need * 2)
        {
            size *= 2;
        }
        HostBuffer created = allocator.CreateHostBuffer(size);
        _uploads.Add(created);
        created.TryReserve(byteCount, align, out offset, out Span<byte> dst);
        buffer = created.Handle;
        return dst;
    }

    public void Dispose(SharedDevice device, DeviceAllocator allocator)
    {
        foreach (GpuImage old in _garbage)
        {
            allocator.DestroyImage(old);
        }
        _garbage.Clear();
        foreach (HostBuffer buf in _uploads)
        {
            allocator.DestroyHostBuffer(buf);
        }
        _uploads.Clear();
        for (int i = 0; i < _descriptorPools.Count; i++)
        {
            if (_descriptorPools[i] != 0) device.Functions.DestroyDescriptorPool(device.Handle, _descriptorPools[i], null);
        }
        _descriptorPools.Clear();
        if (ImageAvailable != 0) device.Functions.DestroySemaphore(device.Handle, ImageAvailable, null);
        if (Fence != 0) device.Functions.DestroyFence(device.Handle, Fence, null);
        if (CommandPool != 0) device.Functions.DestroyCommandPool(device.Handle, CommandPool, null);
    }
}

/// <summary>Owns shared Vulkan pipelines, descriptor layouts, atlases, and texture caches for rendering Scenes.</summary>
internal sealed unsafe class VulkanScenePass : IDisposable
{
    private readonly SharedDevice _device;
    private readonly DeviceAllocator _allocator;
    private readonly SceneBuilder _builder = new();

    private readonly Dictionary<ulong, CachedTexture> _textures = [];
    private readonly List<Image> _pendingUploads = [];
    private readonly HashSet<ulong> _pendingUploadIds = [];
    private readonly Dictionary<nint, nint> _frameSet2Cache = [];
    private readonly List<ulong> _evictScratch = [];
    private readonly Dictionary<(int W, int H, uint Format), BlurPair> _blurPool = [];
    private readonly List<(int W, int H, uint Format)> _evictBlurScratch = [];
    private readonly Dictionary<(uint Format, bool Hole, bool Dual), nint> _pipelines = [];
    private readonly Dictionary<(uint Format, bool IsBlur), nint> _passPipelines = [];

    private ulong _frameCounter;
    private FrameSlot? _activeSlot;

    private CachedAtlas _maskAtlas;
    private CachedAtlas _colorAtlas;

    private nint _sampler;
    private GpuImage? _emptyImage;
    private HostBuffer? _dummyStops;
    private nint _set0Layout;
    private nint _set1Layout;
    private nint _set2Layout;
    private nint _pipelineLayout;
    private nint _passSetLayout;
    private nint _passPipelineLayout;
    private nint _vertexModule;
    private nint _fragmentModule;
    private nint _fragmentDualModule;
    private nint _passVertexModule;
    private nint _downModule;
    private nint _blurModule;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private struct PassPushConstants
    {
        public int OriginX, OriginY;
        public int LimitX, LimitY;
        public int ShiftX, ShiftY;
        public int DirX, DirY;
        public int Down;
        public int Radius;
        public float Sigma;
        public int Mode;
    }

    public VulkanScenePass(SharedDevice device, DeviceAllocator allocator)
    {
        _device = device;
        _allocator = allocator;
        CreateSharedResources();
    }

    public FrameSlot CreateFrameSlot(bool withImageAvailableSemaphore)
    {
        var cpInfo = new CommandPoolCreateInfo
        {
            SType = Vk.StructureType.CommandPoolCreateInfo,
            Flags = Vk.CommandPoolFlag.Transient,
            Family = _device.Family,
        };
        nint pool = 0;
        Loader.Check("vkCreateCommandPool", _device.Functions.CreateCommandPool(_device.Handle, &cpInfo, null, &pool));

        var cbInfo = new CommandBufferAllocateInfo
        {
            SType = Vk.StructureType.CommandBufferAllocateInfo,
            Pool = pool,
            Level = 0,
            Count = 1,
        };
        nint cb = 0;
        Loader.Check("vkAllocateCommandBuffers", _device.Functions.AllocateCommandBuffers(_device.Handle, &cbInfo, &cb));

        var fenceInfo = new FenceCreateInfo
        {
            SType = Vk.StructureType.FenceCreateInfo,
            Flags = Vk.FenceCreateSignaled,
        };
        nint fence = 0;
        Loader.Check("vkCreateFence", _device.Functions.CreateFence(_device.Handle, &fenceInfo, null, &fence));

        nint sem = 0;
        if (withImageAvailableSemaphore)
        {
            var semInfo = new SemaphoreCreateInfo { SType = Vk.StructureType.SemaphoreCreateInfo };
            Loader.Check("vkCreateSemaphore", _device.Functions.CreateSemaphore(_device.Handle, &semInfo, null, &sem));
        }

        nint dp = CreateDescriptorPool();
        return new FrameSlot(pool, cb, fence, sem, dp);
    }

    private nint CreateDescriptorPool()
    {
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new DescriptorPoolSize { DescriptorType = Vk.DescriptorType.StorageBuffer, Count = 64 };
        sizes[1] = new DescriptorPoolSize { DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 2048 };
        var dpInfo = new DescriptorPoolCreateInfo
        {
            SType = Vk.StructureType.DescriptorPoolCreateInfo,
            MaxSets = 1024,
            SizeCount = 2,
            Sizes = sizes,
        };
        nint dp = 0;
        Loader.Check("vkCreateDescriptorPool", _device.Functions.CreateDescriptorPool(_device.Handle, &dpInfo, null, &dp));
        return dp;
    }

    /// <summary>Records drawing <paramref name="scene"/> into <paramref name="target"/> onto <paramref name="slot"/>'s command buffer.
    /// When <paramref name="damage"/> is a strict non-empty sub-rect of <paramref name="target"/>, preserves the target outside
    /// <paramref name="damage"/> and only clears &amp; draws primitives intersecting <paramref name="damage"/>.</summary>
    public void RecordScene(FrameSlot slot, GpuImage target, Scene.Scene scene, IntRect? damage = null)
    {
        if (damage is { } dmg)
        {
            ReadOnlySpan<IntRect> single = [dmg];
            RecordScene(slot, target, scene, single);
        }
        else
        {
            RecordScene(slot, target, scene, ReadOnlySpan<IntRect>.Empty);
        }
    }

    /// <summary>
    /// Records drawing <paramref name="scene"/> into <paramref name="target"/> with multi-rectangle incremental damage.
    /// Only primitives intersecting <paramref name="damageRects"/> are packed/uploaded, and only those disjoint regions are cleared &amp; redrawn.
    /// </summary>
    public void RecordScene(FrameSlot slot, GpuImage target, Scene.Scene scene, ReadOnlySpan<IntRect> damageRects)
    {
        EnsureEmptyImageInitialized(slot.CommandBuffer);

        var fullScissor = new Scissor(0, 0, target.Width, target.Height);
        Span<IntRect> normRects = stackalloc IntRect[DamageRects.MaxNormalized];
        int effectiveCount = 0;
        bool partialDamage = false;

        if (!damageRects.IsEmpty)
        {
            int normCount = DamageRects.NormalizeDisjoint(damageRects, target.Width, target.Height, normRects, out bool coversFull);
            if (!coversFull)
            {
                if (normCount == 0)
                {
                    return; // All damage outside target
                }
                effectiveCount = normCount;
                partialDamage = true;
            }
        }

        ReadOnlySpan<IntRect> effectiveDamage = partialDamage ? normRects[..effectiveCount] : default;

        _frameCounter++;
        _activeSlot = slot;
        _pendingUploads.Clear();
        _pendingUploadIds.Clear();
        _frameSet2Cache.Clear();
        Scene.Scene active;
        try
        {
            active = _builder.Build(scene, ResolveImage, effectiveDamage);
        }
        finally
        {
            _activeSlot = null;
        }

        // Upload dirty atlases and image textures before entering the render pass.
        UploadAtlasIfNeeded(slot, active.MaskAtlas, Vk.Format.R8Unorm, bpp: 1, ref _maskAtlas);
        UploadAtlasIfNeeded(slot, active.ColorAtlas, Vk.Format.R8G8B8A8Unorm, bpp: 4, ref _colorAtlas);
        foreach (Image img in _pendingUploads)
        {
            UploadImageTexture(slot, img);
        }
        _pendingUploads.Clear();
        _pendingUploadIds.Clear();
        EvictStaleTextures(slot, partialDamage);

        ReadOnlySpan<GpuInstance> instances = CollectionsMarshal.AsSpan(_builder.Instances);
        ReadOnlySpan<Vector4> stops = CollectionsMarshal.AsSpan(_builder.Stops);
        ReadOnlySpan<Batch> batches = CollectionsMarshal.AsSpan(_builder.Batches);

        ReadOnlySpan<byte> instBytes = MemoryMarshal.AsBytes(instances);
        int instUploadSize = Math.Max(instBytes.Length, GpuInstance.ByteSize);
        Span<byte> instDst = slot.Upload(_allocator, _device.Align, instUploadSize, out nint instBuf, out ulong instOff);
        if (!instBytes.IsEmpty) instBytes.CopyTo(instDst); else instDst.Clear();

        nint stopsBuf = _dummyStops!.Handle;
        ulong stopsOff = 0;
        ulong stopsRange = 256;
        if (!stops.IsEmpty)
        {
            ReadOnlySpan<byte> stopBytes = MemoryMarshal.AsBytes(stops);
            Span<byte> stopDst = slot.Upload(_allocator, _device.Align, stopBytes.Length, out stopsBuf, out stopsOff);
            stopBytes.CopyTo(stopDst);
            stopsRange = (ulong)stopBytes.Length;
        }

        nint set0 = AllocateDescriptorSet(slot, _set0Layout);
        WriteSet0(
            set0,
            instBuf, instOff, (ulong)instUploadSize,
            _maskAtlas.Image?.View ?? _emptyImage!.View,
            _colorAtlas.Image?.View ?? _emptyImage!.View,
            _emptyImage!.View,
            stopsBuf, stopsOff, stopsRange);

        Vector4 clearPremul = active.Clear.Premul(1f);
        var clearVal = new ClearColorValue { R = clearPremul.X, G = clearPremul.Y, B = clearPremul.Z, A = clearPremul.W };

        BeginMainPass(slot.CommandBuffer, target, set0, loadExisting: partialDamage, clearVal);
        if (partialDamage)
        {
            var clearAtt = new ClearAttachment { Aspect = Vk.ImageAspectColor, Attachment = 0, Color = clearVal };
            ClearRect* clearRects = stackalloc ClearRect[effectiveDamage.Length];
            for (int d = 0; d < effectiveDamage.Length; d++)
            {
                IntRect dr = effectiveDamage[d];
                clearRects[d] = new ClearRect
                {
                    Rect = new Rect2D { X = dr.Min.X, Y = dr.Min.Y, Width = (uint)(dr.Max.X - dr.Min.X), Height = (uint)(dr.Max.Y - dr.Min.Y) },
                    BaseLayer = 0,
                    Layers = 1,
                };
            }
            _device.Functions.CmdClearAttachments(slot.CommandBuffer, 1, &clearAtt, (uint)effectiveDamage.Length, clearRects);
        }

        if (!batches.IsEmpty)
        {
            nint boundPipeline = 0;
            nint defaultSet2 = 0;
            for (int i = 0; i < batches.Length; i++)
            {
                ref readonly Batch batch = ref batches[i];
                if (batch.Count <= 0 || batch.Scissor.IsEmpty)
                {
                    continue;
                }

                Scissor batchClipped = batch.Scissor.Intersect(fullScissor);
                if (batchClipped.IsEmpty)
                {
                    continue;
                }

                if (partialDamage)
                {
                    bool anyHit = false;
                    for (int d = 0; d < effectiveDamage.Length; d++)
                    {
                        IntRect dr = effectiveDamage[d];
                        if (!batchClipped.Intersect(new Scissor(dr.Min.X, dr.Min.Y, dr.Max.X, dr.Max.Y)).IsEmpty)
                        {
                            anyHit = true;
                            break;
                        }
                    }
                    if (!anyHit) continue;
                }

                nint imageView = batch.Image;
                if (batch.Class == BatchClass.BackdropBlur)
                {
                    _device.Functions.CmdEndRendering(slot.CommandBuffer);
                    imageView = RunBackdropBlurPasses(slot, target, batch.Backdrop);
                    BeginMainPass(slot.CommandBuffer, target, set0, loadExisting: true, clearVal);
                    boundPipeline = 0;
                }

                bool useDual = batch.Class == BatchClass.Subpixel && _device.Dual && _fragmentDualModule != 0;
                nint pipe = GetOrCreatePipeline(target.Format, batch.Hole, useDual);
                if (pipe != boundPipeline)
                {
                    _device.Functions.CmdBindPipeline(slot.CommandBuffer, Vk.PipelineBindPointGraphics, pipe);
                    boundPipeline = pipe;
                }

                nint set2;
                if (imageView == 0)
                {
                    if (defaultSet2 == 0)
                    {
                        defaultSet2 = AllocateDescriptorSet(slot, _set2Layout);
                        WriteSet2(defaultSet2, _emptyImage!.View);
                    }
                    set2 = defaultSet2;
                }
                else if (!_frameSet2Cache.TryGetValue(imageView, out set2))
                {
                    set2 = AllocateDescriptorSet(slot, _set2Layout);
                    WriteSet2(set2, imageView);
                    _frameSet2Cache[imageView] = set2;
                }

                _device.Functions.CmdBindDescriptorSets(slot.CommandBuffer, Vk.PipelineBindPointGraphics, _pipelineLayout, 2, 1, &set2, 0, null);

                if (!partialDamage)
                {
                    var vkScissor = new Rect2D { X = batchClipped.Left, Y = batchClipped.Top, Width = (uint)batchClipped.Width, Height = (uint)batchClipped.Height };
                    _device.Functions.CmdSetScissor(slot.CommandBuffer, 0, 1, &vkScissor);
                    _device.Functions.CmdDraw(slot.CommandBuffer, 4, (uint)batch.Count, 0, (uint)batch.Start);
                }
                else
                {
                    for (int d = 0; d < effectiveDamage.Length; d++)
                    {
                        IntRect dr = effectiveDamage[d];
                        Scissor sc = batchClipped.Intersect(new Scissor(dr.Min.X, dr.Min.Y, dr.Max.X, dr.Max.Y));
                        if (sc.IsEmpty) continue;
                        var vkScissor = new Rect2D { X = sc.Left, Y = sc.Top, Width = (uint)sc.Width, Height = (uint)sc.Height };
                        _device.Functions.CmdSetScissor(slot.CommandBuffer, 0, 1, &vkScissor);
                        _device.Functions.CmdDraw(slot.CommandBuffer, 4, (uint)batch.Count, 0, (uint)batch.Start);
                    }
                }
            }
        }
        _device.Functions.CmdEndRendering(slot.CommandBuffer);
    }

    private void BeginMainPass(nint cb, GpuImage target, nint set0, bool loadExisting, ClearColorValue clearVal)
    {
        target.Transition(_device.Functions, cb, Vk.ImageLayout.Color);
        var colorAttachment = new RenderingAttachmentInfo
        {
            SType = Vk.StructureType.RenderingAttachmentInfo,
            View = target.View,
            Layout = Vk.ImageLayout.Color,
            LoadOp = loadExisting ? Vk.AttachmentOp.Load : Vk.AttachmentOp.Clear,
            StoreOp = Vk.AttachmentOp.Store,
            Clear = clearVal,
        };
        var renderInfo = new RenderingInfo
        {
            SType = Vk.StructureType.RenderingInfo,
            Area = new Rect2D { X = 0, Y = 0, Width = (uint)target.Width, Height = (uint)target.Height },
            LayerCount = 1,
            ColorCount = 1,
            Colors = &colorAttachment,
        };
        _device.Functions.CmdBeginRendering(cb, &renderInfo);

        var viewport = new Viewport
        {
            X = 0,
            Y = 0,
            Width = target.Width,
            Height = target.Height,
            MinDepth = 0,
            MaxDepth = 1,
        };
        _device.Functions.CmdSetViewport(cb, 0, 1, &viewport);

        var globals = new Vector4(target.Width, target.Height, 0f, 0f);
        _device.Functions.CmdPushConstants(cb, _pipelineLayout, Vk.ShaderStage.Vertex | Vk.ShaderStage.Fragment, 0, 16, &globals);
        _device.Functions.CmdBindDescriptorSets(cb, Vk.PipelineBindPointGraphics, _pipelineLayout, 0, 1, &set0, 0, null);
    }

    private nint RunBackdropBlurPasses(FrameSlot slot, GpuImage target, BackdropSpec spec)
    {
        var key = (spec.TexWidth, spec.TexHeight, target.Format);
        if (!_blurPool.TryGetValue(key, out BlurPair? pair))
        {
            const uint usage = Vk.ImageUsage.Color | Vk.ImageUsage.Sampled;
            GpuImage a = _allocator.CreateImage(spec.TexWidth, spec.TexHeight, target.Format, usage);
            GpuImage b = _allocator.CreateImage(spec.TexWidth, spec.TexHeight, target.Format, usage);
            pair = new BlurPair(a, b, _frameCounter);
            _blurPool[key] = pair;
        }
        else
        {
            pair.LastUsedFrame = _frameCounter;
        }

        // Pass 1: Downsample target -> pair.A
        target.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.ShaderRead);
        var downPc = new PassPushConstants
        {
            OriginX = spec.OriginX,
            OriginY = spec.OriginY,
            LimitX = spec.LimitX,
            LimitY = spec.LimitY,
            Down = spec.Down,
        };
        RunPass(slot, target.View, pair.A, isBlur: false, in downPc);

        // Pass 2: Horizontal blur pair.A -> pair.B
        pair.A.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.ShaderRead);
        var blurH = new PassPushConstants
        {
            LimitX = spec.TexWidth - 1,
            LimitY = spec.TexHeight - 1,
            DirX = 1,
            DirY = 0,
            Radius = spec.Radius,
            Sigma = spec.Sigma,
        };
        RunPass(slot, pair.A.View, pair.B, isBlur: true, in blurH);

        // Pass 3: Vertical blur pair.B -> pair.A
        pair.B.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.ShaderRead);
        var blurV = new PassPushConstants
        {
            LimitX = spec.TexWidth - 1,
            LimitY = spec.TexHeight - 1,
            DirX = 0,
            DirY = 1,
            Radius = spec.Radius,
            Sigma = spec.Sigma,
        };
        RunPass(slot, pair.B.View, pair.A, isBlur: true, in blurV);

        pair.A.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.ShaderRead);
        return pair.A.View;
    }

    private void RunPass(FrameSlot slot, nint srcView, GpuImage dst, bool isBlur, in PassPushConstants pc)
    {
        dst.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.Color);
        var att = new RenderingAttachmentInfo
        {
            SType = Vk.StructureType.RenderingAttachmentInfo,
            View = dst.View,
            Layout = Vk.ImageLayout.Color,
            LoadOp = Vk.AttachmentOp.DontCare,
            StoreOp = Vk.AttachmentOp.Store,
        };
        var ri = new RenderingInfo
        {
            SType = Vk.StructureType.RenderingInfo,
            Area = new Rect2D { X = 0, Y = 0, Width = (uint)dst.Width, Height = (uint)dst.Height },
            LayerCount = 1,
            ColorCount = 1,
            Colors = &att,
        };
        _device.Functions.CmdBeginRendering(slot.CommandBuffer, &ri);

        nint pipe = GetOrCreatePassPipeline(dst.Format, isBlur);
        _device.Functions.CmdBindPipeline(slot.CommandBuffer, Vk.PipelineBindPointGraphics, pipe);

        var vp = new Viewport { X = 0, Y = 0, Width = dst.Width, Height = dst.Height, MinDepth = 0, MaxDepth = 1 };
        var sc = new Rect2D { X = 0, Y = 0, Width = (uint)dst.Width, Height = (uint)dst.Height };
        _device.Functions.CmdSetViewport(slot.CommandBuffer, 0, 1, &vp);
        _device.Functions.CmdSetScissor(slot.CommandBuffer, 0, 1, &sc);

        nint set = AllocateDescriptorSet(slot, _passSetLayout);
        var imgInfo = new DescriptorImageInfo { Sampler = _sampler, View = srcView, Layout = Vk.ImageLayout.ShaderRead };
        var write = new WriteDescriptorSet
        {
            SType = Vk.StructureType.WriteDescriptorSet,
            Set = set,
            Binding = 0,
            Count = 1,
            DescriptorType = Vk.DescriptorType.CombinedImageSampler,
            Image = &imgInfo,
        };
        _device.Functions.UpdateDescriptorSets(_device.Handle, 1, &write, 0, null);
        _device.Functions.CmdBindDescriptorSets(slot.CommandBuffer, Vk.PipelineBindPointGraphics, _passPipelineLayout, 0, 1, &set, 0, null);

        PassPushConstants pcCopy = pc;
        _device.Functions.CmdPushConstants(slot.CommandBuffer, _passPipelineLayout, Vk.ShaderStage.Vertex | Vk.ShaderStage.Fragment, 0, (uint)sizeof(PassPushConstants), &pcCopy);
        _device.Functions.CmdDraw(slot.CommandBuffer, 4, 1, 0, 0);
        _device.Functions.CmdEndRendering(slot.CommandBuffer);
    }

    private nint ResolveImage(Image img)
    {
        ulong id = img.ID();
        if (id == 0 || img.W <= 0 || img.H <= 0)
        {
            return 0;
        }
        if (_textures.TryGetValue(id, out CachedTexture? cached))
        {
            cached.LastUsedFrame = _frameCounter;
            cached.Transient = img.Transient;
            if (cached.Image.Width != img.W || cached.Image.Height != img.H)
            {
                byte[]? resizedPix = img.Pixels();
                if (resizedPix is null || resizedPix.Length < img.W * img.H * 4)
                {
                    return 0;
                }
                // Recreate GPU image immediately so batches built in this frame bind the NEW VkImageView
                // rather than the old one queued for deferred destruction.
                if (_activeSlot is not null) _activeSlot.DeferDestroy(cached.Image);
                else _allocator.DestroyImage(cached.Image);
                cached.Image = _allocator.CreateImage(img.W, img.H, Vk.Format.R8G8B8A8Unorm, Vk.ImageUsage.Sampled | Vk.ImageUsage.TransferDst);
                cached.Version = ulong.MaxValue;
                if (_pendingUploadIds.Add(id))
                {
                    _pendingUploads.Add(img);
                }
            }
            else if (cached.Version != img.Version())
            {
                if (_pendingUploadIds.Add(id))
                {
                    _pendingUploads.Add(img);
                }
            }
            return cached.Image.View;
        }
        byte[]? pix = img.Pixels();
        if (pix is null || pix.Length < img.W * img.H * 4)
        {
            return 0;
        }
        GpuImage gpuImg = _allocator.CreateImage(img.W, img.H, Vk.Format.R8G8B8A8Unorm, Vk.ImageUsage.Sampled | Vk.ImageUsage.TransferDst);
        var entry = new CachedTexture(gpuImg, ulong.MaxValue, _frameCounter, img.Transient);
        _textures[id] = entry;
        if (_pendingUploadIds.Add(id))
        {
            _pendingUploads.Add(img);
        }
        return gpuImg.View;
    }

    private void EvictStaleTextures(FrameSlot slot, bool partialDamage)
    {
        if (_textures.Count > 0)
        {
            _evictScratch.Clear();
            foreach (KeyValuePair<ulong, CachedTexture> kv in _textures)
            {
                CachedTexture tex = kv.Value;
                ulong age = _frameCounter - tex.LastUsedFrame;
                if (tex.Transient ? age > 4 : (!partialDamage && age > 300))
                {
                    _evictScratch.Add(kv.Key);
                }
            }
            for (int i = 0; i < _evictScratch.Count; i++)
            {
                ulong key = _evictScratch[i];
                if (_textures.Remove(key, out CachedTexture? old))
                {
                    slot.DeferDestroy(old.Image);
                }
            }
            _evictScratch.Clear();
        }

        if (_blurPool.Count > 0 && !partialDamage)
        {
            _evictBlurScratch.Clear();
            foreach (KeyValuePair<(int W, int H, uint Format), BlurPair> kv in _blurPool)
            {
                if (_frameCounter - kv.Value.LastUsedFrame > 120)
                {
                    _evictBlurScratch.Add(kv.Key);
                }
            }
            for (int i = 0; i < _evictBlurScratch.Count; i++)
            {
                if (_blurPool.Remove(_evictBlurScratch[i], out BlurPair? oldPair))
                {
                    slot.DeferDestroy(oldPair.A);
                    slot.DeferDestroy(oldPair.B);
                }
            }
            _evictBlurScratch.Clear();
        }
    }

    private void UploadImageTexture(FrameSlot slot, Image img)
    {
        ulong id = img.ID();
        if (!_textures.TryGetValue(id, out CachedTexture? entry))
        {
            return;
        }
        byte[]? pix = img.Pixels();
        if (pix is null || pix.Length < img.W * img.H * 4)
        {
            return;
        }
        if (entry.Image.Width != img.W || entry.Image.Height != img.H)
        {
            slot.DeferDestroy(entry.Image);
            entry.Image = _allocator.CreateImage(img.W, img.H, Vk.Format.R8G8B8A8Unorm, Vk.ImageUsage.Sampled | Vk.ImageUsage.TransferDst);
        }
        UploadPixelsToImage(slot, entry.Image, pix.AsSpan(0, img.W * img.H * 4), img.W, img.H);
        entry.Version = img.Version();
        img.Uploaded();
    }

    private void UploadAtlasIfNeeded(FrameSlot slot, Atlas? atlas, uint format, int bpp, ref CachedAtlas cached)
    {
        if (atlas is null || atlas.W <= 0 || atlas.H <= 0 || atlas.Pix.Length < atlas.W * atlas.H * bpp)
        {
            return;
        }
        bool sizeChanged = cached.Image is null || cached.Image.Width != atlas.W || cached.Image.Height != atlas.H;
        if (!sizeChanged && cached.Generation == atlas.Generation() && cached.Version == atlas.Version())
        {
            return;
        }
        if (sizeChanged)
        {
            if (cached.Image is not null)
            {
                slot.DeferDestroy(cached.Image);
            }
            cached.Image = _allocator.CreateImage(atlas.W, atlas.H, format, Vk.ImageUsage.Sampled | Vk.ImageUsage.TransferDst);
            UploadPixelsToImage(slot, cached.Image, atlas.Pix.AsSpan(0, atlas.W * atlas.H * bpp), atlas.W, atlas.H);
        }
        else
        {
            (List<IntRect>? rects, bool full) = atlas.Changes(cached.Generation, cached.Version);
            if (full || rects is null || rects.Count == 0)
            {
                UploadPixelsToImage(slot, cached.Image!, atlas.Pix.AsSpan(0, atlas.W * atlas.H * bpp), atlas.W, atlas.H);
            }
            else
            {
                UploadAtlasSubRects(slot, cached.Image!, atlas, bpp, rects);
            }
        }
        cached.Generation = atlas.Generation();
        cached.Version = atlas.Version();
    }

    private void UploadAtlasSubRects(FrameSlot slot, GpuImage dstImage, Atlas atlas, int bpp, List<IntRect> rects)
    {
        int w = atlas.W;
        int h = atlas.H;
        int fullBytes = w * h * bpp;
        int subAlign = (int)Math.Max(_device.Align, 16);

        int totalBytes = 0;
        int validCount = 0;
        for (int i = 0; i < rects.Count; i++)
        {
            IntRect r = rects[i];
            int x0 = Math.Clamp(r.Min.X, 0, w);
            int y0 = Math.Clamp(r.Min.Y, 0, h);
            int x1 = Math.Clamp(r.Max.X, 0, w);
            int y1 = Math.Clamp(r.Max.Y, 0, h);
            int rw = x1 - x0;
            int rh = y1 - y0;
            if (rw <= 0 || rh <= 0) continue;

            if (validCount > 0)
            {
                totalBytes = ((totalBytes + subAlign - 1) / subAlign) * subAlign;
            }
            totalBytes += rw * rh * bpp;
            validCount++;
            if (totalBytes >= fullBytes)
            {
                UploadPixelsToImage(slot, dstImage, atlas.Pix.AsSpan(0, fullBytes), w, h);
                return;
            }
        }

        if (validCount == 0)
        {
            return;
        }

        Span<byte> staging = slot.Upload(_allocator, (ulong)subAlign, totalBytes, out nint buf, out ulong baseOff);
        BufferImageCopy* copies = stackalloc BufferImageCopy[validCount];
        int srcStride = w * bpp;
        int curOff = 0;
        int copyIdx = 0;

        for (int i = 0; i < rects.Count; i++)
        {
            IntRect r = rects[i];
            int x0 = Math.Clamp(r.Min.X, 0, w);
            int y0 = Math.Clamp(r.Min.Y, 0, h);
            int x1 = Math.Clamp(r.Max.X, 0, w);
            int y1 = Math.Clamp(r.Max.Y, 0, h);
            int rw = x1 - x0;
            int rh = y1 - y0;
            if (rw <= 0 || rh <= 0) continue;

            if (copyIdx > 0)
            {
                curOff = ((curOff + subAlign - 1) / subAlign) * subAlign;
            }

            int rowBytes = rw * bpp;
            int dstOff = curOff;
            for (int row = 0; row < rh; row++)
            {
                int srcOff = (y0 + row) * srcStride + x0 * bpp;
                atlas.Pix.AsSpan(srcOff, rowBytes).CopyTo(staging.Slice(dstOff, rowBytes));
                dstOff += rowBytes;
            }

            copies[copyIdx++] = new BufferImageCopy
            {
                Offset = baseOff + (ulong)curOff,
                SubresourceLayers = new ImageSubresourceLayers { Aspect = Vk.ImageAspectColor, Layers = 1 },
                ImageOffset = new Offset3D { X = x0, Y = y0, Z = 0 },
                ImageExtent = new Extent3D { Width = (uint)rw, Height = (uint)rh, Depth = 1 },
            };
            curOff += rowBytes * rh;
        }

        dstImage.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.TransferDst);
        _device.Functions.CmdCopyBufferToImage(slot.CommandBuffer, buf, dstImage.Handle, Vk.ImageLayout.TransferDst, (uint)copyIdx, copies);
        dstImage.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.ShaderRead);
    }

    private void UploadPixelsToImage(FrameSlot slot, GpuImage dstImage, ReadOnlySpan<byte> pixels, int width, int height)
    {
        Span<byte> staging = slot.Upload(_allocator, Math.Max(_device.Align, 16), pixels.Length, out nint buf, out ulong off);
        pixels.CopyTo(staging);

        dstImage.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.TransferDst);
        var copy = new BufferImageCopy
        {
            Offset = off,
            SubresourceLayers = new ImageSubresourceLayers { Aspect = Vk.ImageAspectColor, Layers = 1 },
            ImageOffset = default,
            ImageExtent = new Extent3D { Width = (uint)width, Height = (uint)height, Depth = 1 },
        };
        _device.Functions.CmdCopyBufferToImage(slot.CommandBuffer, buf, dstImage.Handle, Vk.ImageLayout.TransferDst, 1, &copy);
        dstImage.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.ShaderRead);
    }

    private void EnsureEmptyImageInitialized(nint commandBuffer)
    {
        if (_emptyImage!.Layout == Vk.ImageLayout.ShaderRead)
        {
            return;
        }
        _emptyImage.Transition(_device.Functions, commandBuffer, Vk.ImageLayout.TransferDst);
        var clearZero = default(ClearColorValue);
        var range = new ImageSubresourceRange { Aspect = Vk.ImageAspectColor, Levels = 1, Layers = 1 };
        _device.Functions.CmdClearColorImage(commandBuffer, _emptyImage.Handle, Vk.ImageLayout.TransferDst, &clearZero, 1, &range);
        _emptyImage.Transition(_device.Functions, commandBuffer, Vk.ImageLayout.ShaderRead);
    }

    private void CreateSharedResources()
    {
        var samplerInfo = new SamplerCreateInfo
        {
            SType = Vk.StructureType.SamplerCreateInfo,
            MagFilter = Vk.Filter.Linear,
            MinFilter = Vk.Filter.Linear,
            AddressU = Vk.SamplerAddress.ClampToEdge,
            AddressV = Vk.SamplerAddress.ClampToEdge,
            AddressW = Vk.SamplerAddress.ClampToEdge,
        };
        nint sampler = 0;
        Loader.Check("vkCreateSampler", _device.Functions.CreateSampler(_device.Handle, &samplerInfo, null, &sampler));
        _sampler = sampler;

        _emptyImage = _allocator.CreateImage(1, 1, Vk.Format.R8G8B8A8Unorm, Vk.ImageUsage.Sampled | Vk.ImageUsage.TransferDst);
        _dummyStops = _allocator.CreateHostBuffer(256);
        new Span<byte>(_dummyStops.Ptr, 256).Clear();

        DescriptorSetLayoutBinding* s0 = stackalloc DescriptorSetLayoutBinding[5];
        s0[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = Vk.DescriptorType.StorageBuffer, Count = 1, Stages = Vk.ShaderStage.Vertex | Vk.ShaderStage.Fragment };
        s0[1] = new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s0[2] = new DescriptorSetLayoutBinding { Binding = 2, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s0[3] = new DescriptorSetLayoutBinding { Binding = 3, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s0[4] = new DescriptorSetLayoutBinding { Binding = 4, DescriptorType = Vk.DescriptorType.StorageBuffer, Count = 1, Stages = Vk.ShaderStage.Fragment };
        _set0Layout = CreateDescriptorSetLayout(s0, 5);

        DescriptorSetLayoutBinding* s1 = stackalloc DescriptorSetLayoutBinding[5];
        s1[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = Vk.DescriptorType.UniformBuffer, Count = 1, Stages = Vk.ShaderStage.Fragment };
        for (uint i = 1; i <= 4; i++)
        {
            s1[i] = new DescriptorSetLayoutBinding { Binding = i, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        }
        _set1Layout = CreateDescriptorSetLayout(s1, 5);

        DescriptorSetLayoutBinding* s2 = stackalloc DescriptorSetLayoutBinding[3];
        s2[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s2[1] = new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s2[2] = new DescriptorSetLayoutBinding { Binding = 2, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        _set2Layout = CreateDescriptorSetLayout(s2, 3);

        nint* layouts = stackalloc nint[3] { _set0Layout, _set1Layout, _set2Layout };
        var pushRange = new PushConstantRange
        {
            Stages = Vk.ShaderStage.Vertex | Vk.ShaderStage.Fragment,
            Offset = 0,
            Size = 16,
        };
        var plInfo = new PipelineLayoutCreateInfo
        {
            SType = Vk.StructureType.PipelineLayoutCreateInfo,
            SetCount = 3,
            Sets = layouts,
            RangeCount = 1,
            Ranges = &pushRange,
        };
        nint pl = 0;
        Loader.Check("vkCreatePipelineLayout", _device.Functions.CreatePipelineLayout(_device.Handle, &plInfo, null, &pl));
        _pipelineLayout = pl;

        _vertexModule = CreateShaderModule(BuiltinShaders.Vertex);
        _fragmentModule = CreateShaderModule(BuiltinShaders.Fragment);
        if (_device.Dual)
        {
            _fragmentDualModule = CreateShaderModule(BuiltinShaders.FragmentDual);
        }
        _passVertexModule = CreateShaderModule(BuiltinShaders.PassVertex);
        _downModule = CreateShaderModule(BuiltinShaders.Down);
        _blurModule = CreateShaderModule(BuiltinShaders.Blur);

        DescriptorSetLayoutBinding passBind = new()
        {
            Binding = 0,
            DescriptorType = Vk.DescriptorType.CombinedImageSampler,
            Count = 1,
            Stages = Vk.ShaderStage.Fragment,
        };
        _passSetLayout = CreateDescriptorSetLayout(&passBind, 1);

        var passPush = new PushConstantRange
        {
            Stages = Vk.ShaderStage.Vertex | Vk.ShaderStage.Fragment,
            Offset = 0,
            Size = (uint)sizeof(PassPushConstants),
        };
        nint passSet = _passSetLayout;
        var passPlInfo = new PipelineLayoutCreateInfo
        {
            SType = Vk.StructureType.PipelineLayoutCreateInfo,
            SetCount = 1,
            Sets = &passSet,
            RangeCount = 1,
            Ranges = &passPush,
        };
        nint passPl = 0;
        Loader.Check("vkCreatePipelineLayout(pass)", _device.Functions.CreatePipelineLayout(_device.Handle, &passPlInfo, null, &passPl));
        _passPipelineLayout = passPl;
    }

    private nint CreateDescriptorSetLayout(DescriptorSetLayoutBinding* bindings, uint count)
    {
        var ci = new DescriptorSetLayoutCreateInfo
        {
            SType = Vk.StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = count,
            Bindings = bindings,
        };
        nint layout = 0;
        Loader.Check("vkCreateDescriptorSetLayout", _device.Functions.CreateDescriptorSetLayout(_device.Handle, &ci, null, &layout));
        return layout;
    }

    private nint CreateShaderModule(ReadOnlySpan<byte> spirv)
    {
        fixed (byte* bytes = spirv)
        {
            var ci = new ShaderModuleCreateInfo
            {
                SType = Vk.StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)spirv.Length,
                Code = (uint*)bytes,
            };
            nint module = 0;
            Loader.Check("vkCreateShaderModule", _device.Functions.CreateShaderModule(_device.Handle, &ci, null, &module));
            return module;
        }
    }

    private nint GetOrCreatePipeline(uint format, bool hole, bool dual)
    {
        var key = (format, hole, dual);
        if (_pipelines.TryGetValue(key, out nint existing))
        {
            return existing;
        }

        ReadOnlySpan<byte> entryName = "main\0"u8;
        fixed (byte* mainPtr = entryName)
        {
            PipelineShaderStageCreateInfo* stages = stackalloc PipelineShaderStageCreateInfo[2];
            stages[0] = new PipelineShaderStageCreateInfo
            {
                SType = Vk.StructureType.PipelineShaderStageCreateInfo,
                Stage = Vk.ShaderStage.Vertex,
                Module = _vertexModule,
                Name = mainPtr,
            };
            stages[1] = new PipelineShaderStageCreateInfo
            {
                SType = Vk.StructureType.PipelineShaderStageCreateInfo,
                Stage = Vk.ShaderStage.Fragment,
                Module = dual && _fragmentDualModule != 0 ? _fragmentDualModule : _fragmentModule,
                Name = mainPtr,
            };

            var vertexInput = new PipelineVertexInputStateCreateInfo { SType = Vk.StructureType.PipelineVertexInputStateCreateInfo };
            var inputAssembly = new PipelineInputAssemblyStateCreateInfo
            {
                SType = Vk.StructureType.PipelineInputAssemblyStateCreateInfo,
                Topology = Vk.Topology.TriangleStrip,
            };
            var viewportState = new PipelineViewportStateCreateInfo
            {
                SType = Vk.StructureType.PipelineViewportStateCreateInfo,
                ViewportCount = 1,
                ScissorCount = 1,
            };
            var rasterizer = new PipelineRasterizationStateCreateInfo
            {
                SType = Vk.StructureType.PipelineRasterizationStateCreateInfo,
                LineWidth = 1f,
            };
            var multisample = new PipelineMultisampleStateCreateInfo
            {
                SType = Vk.StructureType.PipelineMultisampleStateCreateInfo,
                Samples = Vk.SampleCount1,
            };
            var blendAttachment = new PipelineColorBlendAttachmentState
            {
                Enable = 1,
                SrcColor = hole ? Vk.Blend.Zero : Vk.Blend.One,
                DstColor = dual ? Vk.Blend.OneMinusSrc1Color : Vk.Blend.OneMinusSrcAlpha,
                SrcAlpha = hole ? Vk.Blend.Zero : Vk.Blend.One,
                DstAlpha = dual ? Vk.Blend.OneMinusSrc1Alpha : Vk.Blend.OneMinusSrcAlpha,
                WriteMask = Vk.ColorComponentAll,
            };
            var colorBlend = new PipelineColorBlendStateCreateInfo
            {
                SType = Vk.StructureType.PipelineColorBlendStateCreateInfo,
                AttachmentCount = 1,
                Attachments = &blendAttachment,
            };
            uint* dynStates = stackalloc uint[2] { Vk.DynamicState.Viewport, Vk.DynamicState.Scissor };
            var dynamicState = new PipelineDynamicStateCreateInfo
            {
                SType = Vk.StructureType.PipelineDynamicStateCreateInfo,
                Count = 2,
                States = dynStates,
            };
            var rendering = new PipelineRenderingCreateInfo
            {
                SType = Vk.StructureType.PipelineRenderingCreateInfo,
                ColorCount = 1,
                ColorFormats = &format,
            };
            var gpInfo = new GraphicsPipelineCreateInfo
            {
                SType = Vk.StructureType.GraphicsPipelineCreateInfo,
                Next = &rendering,
                StageCount = 2,
                Stages = stages,
                VertexInput = &vertexInput,
                InputAssembly = &inputAssembly,
                Viewport = &viewportState,
                Rasterization = &rasterizer,
                Multisample = &multisample,
                ColorBlend = &colorBlend,
                Dynamic = &dynamicState,
                Layout = _pipelineLayout,
            };
            nint pipe = 0;
            Loader.Check("vkCreateGraphicsPipelines", _device.Functions.CreateGraphicsPipelines(_device.Handle, 0, 1, &gpInfo, null, &pipe));
            _pipelines[key] = pipe;
            return pipe;
        }
    }

    private nint GetOrCreatePassPipeline(uint format, bool isBlur)
    {
        var key = (format, isBlur);
        if (_passPipelines.TryGetValue(key, out nint existing))
        {
            return existing;
        }
        ReadOnlySpan<byte> entryName = "main\0"u8;
        fixed (byte* mainPtr = entryName)
        {
            PipelineShaderStageCreateInfo* stages = stackalloc PipelineShaderStageCreateInfo[2];
            stages[0] = new PipelineShaderStageCreateInfo
            {
                SType = Vk.StructureType.PipelineShaderStageCreateInfo,
                Stage = Vk.ShaderStage.Vertex,
                Module = _passVertexModule,
                Name = mainPtr,
            };
            stages[1] = new PipelineShaderStageCreateInfo
            {
                SType = Vk.StructureType.PipelineShaderStageCreateInfo,
                Stage = Vk.ShaderStage.Fragment,
                Module = isBlur ? _blurModule : _downModule,
                Name = mainPtr,
            };
            var vertexInput = new PipelineVertexInputStateCreateInfo { SType = Vk.StructureType.PipelineVertexInputStateCreateInfo };
            var inputAssembly = new PipelineInputAssemblyStateCreateInfo
            {
                SType = Vk.StructureType.PipelineInputAssemblyStateCreateInfo,
                Topology = Vk.Topology.TriangleStrip,
            };
            var viewportState = new PipelineViewportStateCreateInfo
            {
                SType = Vk.StructureType.PipelineViewportStateCreateInfo,
                ViewportCount = 1,
                ScissorCount = 1,
            };
            var rasterizer = new PipelineRasterizationStateCreateInfo
            {
                SType = Vk.StructureType.PipelineRasterizationStateCreateInfo,
                LineWidth = 1f,
            };
            var multisample = new PipelineMultisampleStateCreateInfo
            {
                SType = Vk.StructureType.PipelineMultisampleStateCreateInfo,
                Samples = Vk.SampleCount1,
            };
            var blendAttachment = new PipelineColorBlendAttachmentState
            {
                Enable = 0,
                WriteMask = Vk.ColorComponentAll,
            };
            var colorBlend = new PipelineColorBlendStateCreateInfo
            {
                SType = Vk.StructureType.PipelineColorBlendStateCreateInfo,
                AttachmentCount = 1,
                Attachments = &blendAttachment,
            };
            uint* dynStates = stackalloc uint[2] { Vk.DynamicState.Viewport, Vk.DynamicState.Scissor };
            var dynamicState = new PipelineDynamicStateCreateInfo
            {
                SType = Vk.StructureType.PipelineDynamicStateCreateInfo,
                Count = 2,
                States = dynStates,
            };
            var rendering = new PipelineRenderingCreateInfo
            {
                SType = Vk.StructureType.PipelineRenderingCreateInfo,
                ColorCount = 1,
                ColorFormats = &format,
            };
            var gpInfo = new GraphicsPipelineCreateInfo
            {
                SType = Vk.StructureType.GraphicsPipelineCreateInfo,
                Next = &rendering,
                StageCount = 2,
                Stages = stages,
                VertexInput = &vertexInput,
                InputAssembly = &inputAssembly,
                Viewport = &viewportState,
                Rasterization = &rasterizer,
                Multisample = &multisample,
                ColorBlend = &colorBlend,
                Dynamic = &dynamicState,
                Layout = _passPipelineLayout,
            };
            nint pipe = 0;
            Loader.Check("vkCreateGraphicsPipelines(pass)", _device.Functions.CreateGraphicsPipelines(_device.Handle, 0, 1, &gpInfo, null, &pipe));
            _passPipelines[key] = pipe;
            return pipe;
        }
    }

    private nint AllocateDescriptorSet(FrameSlot slot, nint layout)
    {
        var ai = new DescriptorSetAllocateInfo
        {
            SType = Vk.StructureType.DescriptorSetAllocateInfo,
            Pool = slot.ActiveDescriptorPool,
            Count = 1,
            Layouts = &layout,
        };
        nint set = 0;
        int res = _device.Functions.AllocateDescriptorSets(_device.Handle, &ai, &set);
        if (res is Vk.Result.ErrorOutOfPoolMemory or Vk.Result.ErrorFragmented)
        {
            ai.Pool = slot.AdvanceDescriptorPool(CreateDescriptorPool);
            res = _device.Functions.AllocateDescriptorSets(_device.Handle, &ai, &set);
        }
        Loader.Check("vkAllocateDescriptorSets", res);
        return set;
    }

    private void WriteSet0(
        nint set0,
        nint instBuf, ulong instOffset, ulong instRange,
        nint maskView, nint colorView, nint backdropView,
        nint stopsBuf, ulong stopsOffset, ulong stopsRange)
    {
        var instInfo = new DescriptorBufferInfo { Buffer = instBuf, Offset = instOffset, Range = instRange };
        var stopsInfo = new DescriptorBufferInfo { Buffer = stopsBuf, Offset = stopsOffset, Range = stopsRange };
        var maskImg = new DescriptorImageInfo { Sampler = _sampler, View = maskView, Layout = Vk.ImageLayout.ShaderRead };
        var colorImg = new DescriptorImageInfo { Sampler = _sampler, View = colorView, Layout = Vk.ImageLayout.ShaderRead };
        var backdropImg = new DescriptorImageInfo { Sampler = _sampler, View = backdropView, Layout = Vk.ImageLayout.ShaderRead };

        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[5];
        writes[0] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 0, Count = 1, DescriptorType = Vk.DescriptorType.StorageBuffer, Buffer = &instInfo };
        writes[1] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 1, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &maskImg };
        writes[2] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 2, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &colorImg };
        writes[3] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 3, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &backdropImg };
        writes[4] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 4, Count = 1, DescriptorType = Vk.DescriptorType.StorageBuffer, Buffer = &stopsInfo };

        _device.Functions.UpdateDescriptorSets(_device.Handle, 5, writes, 0, null);
    }

    private void WriteSet2(nint set2, nint imageView)
    {
        var imgInfo = new DescriptorImageInfo { Sampler = _sampler, View = imageView, Layout = Vk.ImageLayout.ShaderRead };
        var emptyInfo = new DescriptorImageInfo { Sampler = _sampler, View = _emptyImage!.View, Layout = Vk.ImageLayout.ShaderRead };

        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[3];
        writes[0] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set2, Binding = 0, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &imgInfo };
        writes[1] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set2, Binding = 1, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &emptyInfo };
        writes[2] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set2, Binding = 2, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &emptyInfo };

        _device.Functions.UpdateDescriptorSets(_device.Handle, 3, writes, 0, null);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (nint pipe in _pipelines.Values)
        {
            if (pipe != 0) _device.Functions.DestroyPipeline(_device.Handle, pipe, null);
        }
        _pipelines.Clear();

        foreach (nint pipe in _passPipelines.Values)
        {
            if (pipe != 0) _device.Functions.DestroyPipeline(_device.Handle, pipe, null);
        }
        _passPipelines.Clear();

        foreach (CachedTexture tex in _textures.Values)
        {
            _allocator.DestroyImage(tex.Image);
        }
        _textures.Clear();

        _allocator.DestroyImage(_maskAtlas.Image);
        _allocator.DestroyImage(_colorAtlas.Image);
        foreach (BlurPair pair in _blurPool.Values)
        {
            _allocator.DestroyImage(pair.A);
            _allocator.DestroyImage(pair.B);
        }
        _blurPool.Clear();
        _maskAtlas = default;
        _colorAtlas = default;

        if (_vertexModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _vertexModule, null);
        if (_fragmentModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _fragmentModule, null);
        if (_fragmentDualModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _fragmentDualModule, null);
        if (_passVertexModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _passVertexModule, null);
        if (_downModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _downModule, null);
        if (_blurModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _blurModule, null);
        if (_passPipelineLayout != 0) _device.Functions.DestroyPipelineLayout(_device.Handle, _passPipelineLayout, null);
        if (_passSetLayout != 0) _device.Functions.DestroyDescriptorSetLayout(_device.Handle, _passSetLayout, null);
        if (_pipelineLayout != 0) _device.Functions.DestroyPipelineLayout(_device.Handle, _pipelineLayout, null);
        if (_set0Layout != 0) _device.Functions.DestroyDescriptorSetLayout(_device.Handle, _set0Layout, null);
        if (_set1Layout != 0) _device.Functions.DestroyDescriptorSetLayout(_device.Handle, _set1Layout, null);
        if (_set2Layout != 0) _device.Functions.DestroyDescriptorSetLayout(_device.Handle, _set2Layout, null);
        if (_sampler != 0) _device.Functions.DestroySampler(_device.Handle, _sampler, null);

        _allocator.DestroyHostBuffer(_dummyStops);
        _allocator.DestroyImage(_emptyImage);
    }

    private sealed class CachedTexture(GpuImage image, ulong version, ulong lastUsedFrame, bool transient)
    {
        public GpuImage Image = image;
        public ulong Version = version;
        public ulong LastUsedFrame = lastUsedFrame;
        public bool Transient = transient;
    }

    private sealed class BlurPair(GpuImage a, GpuImage b, ulong lastUsedFrame)
    {
        public readonly GpuImage A = a;
        public readonly GpuImage B = b;
        public ulong LastUsedFrame = lastUsedFrame;
    }

    private struct CachedAtlas
    {
        public GpuImage? Image;
        public ulong Generation;
        public ulong Version;
    }
}
