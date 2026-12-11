// M1 Vulkan surface renderer: owns a Win32 swapchain with a single persistent
// offscreen backing image, a 2-slot frame ring, and the real shader.glsl
// graphics pipeline (Dynamic Rendering, instanced SDF quads).

using System.Numerics;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.Platform;
using Luno.Vulkan.Interop;
using Luno.Vulkan.Memory;
using Luno.Vulkan.Shaders;
using Luno.Vulkan.Swapchain;

namespace Luno.Vulkan;

/// <summary>Draws instanced UI primitives onto a platform surface with Vulkan.</summary>
public sealed unsafe class VulkanSurfaceRenderer : IDisposable
{
    private const int RingSize = 2;

    private readonly SharedDevice _device;
    private readonly DeviceAllocator _allocator;
    private readonly Win32Swapchain _swapchain;
    private readonly FrameSlot[] _slots = new FrameSlot[RingSize];
    private int _slotIndex;

    private nint _sampler;
    private GpuImage? _emptyImage;
    private HostBuffer? _dummyStops;
    private nint _set0Layout;
    private nint _set1Layout;
    private nint _set2Layout;
    private nint _pipelineLayout;
    private nint _vertexModule;
    private nint _fragmentModule;
    private nint _pipeline;
    private uint _pipelineFormat;
    private bool _disposed;

    public string DeviceName => _device.Name;
    public int Width => _swapchain.Width;
    public int Height => _swapchain.Height;

    private VulkanSurfaceRenderer(SharedDevice device, nint hwnd)
    {
        _device = device;
        _allocator = new DeviceAllocator(device);
        try
        {
            _swapchain = new Win32Swapchain(device, _allocator, hwnd);
            CreateSharedResources();
            CreateFrameSlots();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Creates a Vulkan renderer bound to <paramref name="surface"/>.
    /// Throws <see cref="NoGpuException"/> when no hardware GPU is available.</summary>
    public static VulkanSurfaceRenderer Create(ISurface surface, bool allowSoftware = false)
    {
        SurfaceNative native = surface.Native;
        if (native.Hwnd == 0)
        {
            throw new VkException("vulkan: surface has no Win32 HWND");
        }
        SharedDevice device = Devices.Acquire(allowSoftware);
        try
        {
            return new VulkanSurfaceRenderer(device, native.Hwnd);
        }
        catch
        {
            Devices.Release(device);
            throw;
        }
    }

    /// <summary>Marks the swapchain as needing resize/recreation on the next frame.</summary>
    public void InvalidateSize() => _swapchain.NeedsRecreate = true;

    /// <summary>Renders <paramref name="instances"/> over <paramref name="clearColor"/> into the
    /// single persistent backing image and presents it via the swapchain.
    /// Returns false if the surface is currently minimized (0x0) or skipped for recreation.</summary>
    public bool Render(int width, int height, Color clearColor, ReadOnlySpan<GpuInstance> instances)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_swapchain.EnsureReady(width, height))
        {
            return false;
        }
        EnsurePipeline(_swapchain.Format);

        FrameSlot slot = _slots[_slotIndex];
        nint fence = slot.Fence;
        Loader.Check("vkWaitForFences", _device.Functions.WaitForFences(_device.Handle, 1, &fence, 1, ulong.MaxValue));

        if (!_swapchain.TryAcquireNextImage(slot.ImageAvailable, out uint imageIndex, out nint renderFinished))
        {
            // Swapchain was out of date; recreate once and retry immediately for responsive resize.
            if (!_swapchain.EnsureReady(width, height))
            {
                return false;
            }
            EnsurePipeline(_swapchain.Format);
            if (!_swapchain.TryAcquireNextImage(slot.ImageAvailable, out imageIndex, out renderFinished))
            {
                return false;
            }
        }

        Loader.Check("vkResetFences", _device.Functions.ResetFences(_device.Handle, 1, &fence));
        Loader.Check("vkResetCommandPool", _device.Functions.ResetCommandPool(_device.Handle, slot.CommandPool, 0));
        Loader.Check("vkResetDescriptorPool", _device.Functions.ResetDescriptorPool(_device.Handle, slot.DescriptorPool, 0));
        slot.ResetUploads();

        // Upload instance buffer into this slot's host-visible ring buffer.
        ReadOnlySpan<byte> instanceBytes = MemoryMarshal.AsBytes(instances);
        int uploadBytes = Math.Max(instanceBytes.Length, Marshal.SizeOf<GpuInstance>());
        Span<byte> instDst = slot.Upload(_allocator, _device.Align, uploadBytes, out nint instBuf, out ulong instOffset);
        if (!instanceBytes.IsEmpty)
        {
            instanceBytes.CopyTo(instDst);
        }
        else
        {
            instDst.Clear();
        }

        nint set0 = AllocateDescriptorSet(slot.DescriptorPool, _set0Layout);
        nint set2 = AllocateDescriptorSet(slot.DescriptorPool, _set2Layout);
        WriteDescriptors(set0, set2, instBuf, instOffset, (ulong)uploadBytes);

        var beginInfo = new CommandBufferBeginInfo
        {
            SType = Vk.StructureType.CommandBufferBeginInfo,
            Flags = Vk.CommandBufferUsageOneTimeSubmit,
        };
        Loader.Check("vkBeginCommandBuffer", _device.Functions.BeginCommandBuffer(slot.CommandBuffer, &beginInfo));

        // Ensure the 1x1 dummy texture is in SHADER_READ_ONLY_OPTIMAL once.
        if (_emptyImage!.Layout != Vk.ImageLayout.ShaderRead)
        {
            _emptyImage.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.TransferDst);
            var clearZero = default(ClearColorValue);
            var range = new ImageSubresourceRange { Aspect = Vk.ImageAspectColor, Levels = 1, Layers = 1 };
            _device.Functions.CmdClearColorImage(slot.CommandBuffer, _emptyImage.Handle, Vk.ImageLayout.TransferDst, &clearZero, 1, &range);
            _emptyImage.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.ShaderRead);
        }

        GpuImage backing = _swapchain.Backing;
        backing.Transition(_device.Functions, slot.CommandBuffer, Vk.ImageLayout.Color);

        Vector4 clearPremul = clearColor.Premul(1f);
        var colorAttachment = new RenderingAttachmentInfo
        {
            SType = Vk.StructureType.RenderingAttachmentInfo,
            View = backing.View,
            Layout = Vk.ImageLayout.Color,
            LoadOp = Vk.AttachmentOp.Clear,
            StoreOp = Vk.AttachmentOp.Store,
            Clear = new ClearColorValue { R = clearPremul.X, G = clearPremul.Y, B = clearPremul.Z, A = clearPremul.W },
        };
        var renderInfo = new RenderingInfo
        {
            SType = Vk.StructureType.RenderingInfo,
            Area = new Rect2D { X = 0, Y = 0, Width = (uint)_swapchain.Width, Height = (uint)_swapchain.Height },
            LayerCount = 1,
            ColorCount = 1,
            Colors = &colorAttachment,
        };

        _device.Functions.CmdBeginRendering(slot.CommandBuffer, &renderInfo);
        if (!instances.IsEmpty)
        {
            var viewport = new Viewport
            {
                X = 0,
                Y = 0,
                Width = _swapchain.Width,
                Height = _swapchain.Height,
                MinDepth = 0,
                MaxDepth = 1,
            };
            var scissor = new Rect2D { X = 0, Y = 0, Width = (uint)_swapchain.Width, Height = (uint)_swapchain.Height };
            _device.Functions.CmdSetViewport(slot.CommandBuffer, 0, 1, &viewport);
            _device.Functions.CmdSetScissor(slot.CommandBuffer, 0, 1, &scissor);
            _device.Functions.CmdBindPipeline(slot.CommandBuffer, Vk.PipelineBindPointGraphics, _pipeline);

            var globals = new Vector4(_swapchain.Width, _swapchain.Height, 0f, 0f);
            _device.Functions.CmdPushConstants(
                slot.CommandBuffer,
                _pipelineLayout,
                Vk.ShaderStage.Vertex | Vk.ShaderStage.Fragment,
                0,
                16,
                &globals);

            _device.Functions.CmdBindDescriptorSets(slot.CommandBuffer, Vk.PipelineBindPointGraphics, _pipelineLayout, 0, 1, &set0, 0, null);
            _device.Functions.CmdBindDescriptorSets(slot.CommandBuffer, Vk.PipelineBindPointGraphics, _pipelineLayout, 2, 1, &set2, 0, null);
            _device.Functions.CmdDraw(slot.CommandBuffer, 4, (uint)instances.Length, 0, 0);
        }
        _device.Functions.CmdEndRendering(slot.CommandBuffer);

        _swapchain.BackingValid = true;
        _swapchain.RecordCopyBackingToSwapchain(slot.CommandBuffer, imageIndex);

        Loader.Check("vkEndCommandBuffer", _device.Functions.EndCommandBuffer(slot.CommandBuffer));

        _device.Submit(slot.CommandBuffer, slot.Fence, slot.ImageAvailable, renderFinished);
        _swapchain.Present(imageIndex, renderFinished);

        _slotIndex = (_slotIndex + 1) % RingSize;
        return true;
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

        // Set 0: binding 0 Insts (SSBO), 1 uMask, 2 uColor, 3 uBackdrop, 4 Stops (SSBO).
        DescriptorSetLayoutBinding* s0 = stackalloc DescriptorSetLayoutBinding[5];
        s0[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = Vk.DescriptorType.StorageBuffer, Count = 1, Stages = Vk.ShaderStage.Vertex | Vk.ShaderStage.Fragment };
        s0[1] = new DescriptorSetLayoutBinding { Binding = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s0[2] = new DescriptorSetLayoutBinding { Binding = 2, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s0[3] = new DescriptorSetLayoutBinding { Binding = 3, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        s0[4] = new DescriptorSetLayoutBinding { Binding = 4, DescriptorType = Vk.DescriptorType.StorageBuffer, Count = 1, Stages = Vk.ShaderStage.Fragment };
        _set0Layout = CreateDescriptorSetLayout(s0, 5);

        // Set 1: reserved for custom shader effects (uniform buffer + 4 textures).
        DescriptorSetLayoutBinding* s1 = stackalloc DescriptorSetLayoutBinding[5];
        s1[0] = new DescriptorSetLayoutBinding { Binding = 0, DescriptorType = Vk.DescriptorType.UniformBuffer, Count = 1, Stages = Vk.ShaderStage.Fragment };
        for (uint i = 1; i <= 4; i++)
        {
            s1[i] = new DescriptorSetLayoutBinding { Binding = i, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 1, Stages = Vk.ShaderStage.Fragment };
        }
        _set1Layout = CreateDescriptorSetLayout(s1, 5);

        // Set 2: binding 0 uImage, 1 uChroma, 2 uClipMask.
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

    private void EnsurePipeline(uint format)
    {
        if (_pipeline != 0 && _pipelineFormat == format)
        {
            return;
        }
        if (_pipeline != 0)
        {
            _device.WaitIdle();
            _device.Functions.DestroyPipeline(_device.Handle, _pipeline, null);
            _pipeline = 0;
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
                Module = _fragmentModule,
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
                SrcColor = Vk.Blend.One,
                DstColor = Vk.Blend.OneMinusSrcAlpha,
                SrcAlpha = Vk.Blend.One,
                DstAlpha = Vk.Blend.OneMinusSrcAlpha,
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
            _pipeline = pipe;
            _pipelineFormat = format;
        }
    }

    private void CreateFrameSlots()
    {
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[2];
        sizes[0] = new DescriptorPoolSize { DescriptorType = Vk.DescriptorType.StorageBuffer, Count = 16 };
        sizes[1] = new DescriptorPoolSize { DescriptorType = Vk.DescriptorType.CombinedImageSampler, Count = 64 };

        for (int i = 0; i < RingSize; i++)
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

            var semInfo = new SemaphoreCreateInfo { SType = Vk.StructureType.SemaphoreCreateInfo };
            nint sem = 0;
            Loader.Check("vkCreateSemaphore", _device.Functions.CreateSemaphore(_device.Handle, &semInfo, null, &sem));

            var dpInfo = new DescriptorPoolCreateInfo
            {
                SType = Vk.StructureType.DescriptorPoolCreateInfo,
                MaxSets = 16,
                SizeCount = 2,
                Sizes = sizes,
            };
            nint dp = 0;
            Loader.Check("vkCreateDescriptorPool", _device.Functions.CreateDescriptorPool(_device.Handle, &dpInfo, null, &dp));

            _slots[i] = new FrameSlot(pool, cb, fence, sem, dp);
        }
    }

    private nint AllocateDescriptorSet(nint pool, nint layout)
    {
        var ai = new DescriptorSetAllocateInfo
        {
            SType = Vk.StructureType.DescriptorSetAllocateInfo,
            Pool = pool,
            Count = 1,
            Layouts = &layout,
        };
        nint set = 0;
        Loader.Check("vkAllocateDescriptorSets", _device.Functions.AllocateDescriptorSets(_device.Handle, &ai, &set));
        return set;
    }

    private void WriteDescriptors(nint set0, nint set2, nint instBuf, ulong instOffset, ulong instRange)
    {
        var instInfo = new DescriptorBufferInfo { Buffer = instBuf, Offset = instOffset, Range = instRange };
        var stopsInfo = new DescriptorBufferInfo { Buffer = _dummyStops!.Handle, Offset = 0, Range = 256 };
        var imgInfo = new DescriptorImageInfo { Sampler = _sampler, View = _emptyImage!.View, Layout = Vk.ImageLayout.ShaderRead };

        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[8];
        writes[0] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 0, Count = 1, DescriptorType = Vk.DescriptorType.StorageBuffer, Buffer = &instInfo };
        writes[1] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 1, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &imgInfo };
        writes[2] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 2, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &imgInfo };
        writes[3] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 3, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &imgInfo };
        writes[4] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set0, Binding = 4, Count = 1, DescriptorType = Vk.DescriptorType.StorageBuffer, Buffer = &stopsInfo };
        writes[5] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set2, Binding = 0, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &imgInfo };
        writes[6] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set2, Binding = 1, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &imgInfo };
        writes[7] = new WriteDescriptorSet { SType = Vk.StructureType.WriteDescriptorSet, Set = set2, Binding = 2, Count = 1, DescriptorType = Vk.DescriptorType.CombinedImageSampler, Image = &imgInfo };

        _device.Functions.UpdateDescriptorSets(_device.Handle, 8, writes, 0, null);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        _device.WaitIdle();

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is { } slot)
            {
                slot.Dispose(_device, _allocator);
                _slots[i] = null!;
            }
        }

        _swapchain?.Dispose();

        if (_pipeline != 0) _device.Functions.DestroyPipeline(_device.Handle, _pipeline, null);
        if (_vertexModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _vertexModule, null);
        if (_fragmentModule != 0) _device.Functions.DestroyShaderModule(_device.Handle, _fragmentModule, null);
        if (_pipelineLayout != 0) _device.Functions.DestroyPipelineLayout(_device.Handle, _pipelineLayout, null);
        if (_set0Layout != 0) _device.Functions.DestroyDescriptorSetLayout(_device.Handle, _set0Layout, null);
        if (_set1Layout != 0) _device.Functions.DestroyDescriptorSetLayout(_device.Handle, _set1Layout, null);
        if (_set2Layout != 0) _device.Functions.DestroyDescriptorSetLayout(_device.Handle, _set2Layout, null);
        if (_sampler != 0) _device.Functions.DestroySampler(_device.Handle, _sampler, null);

        _allocator.DestroyHostBuffer(_dummyStops);
        _allocator.DestroyImage(_emptyImage);
        _allocator.Dispose();

        Devices.Keep(_device);
    }

    private sealed class FrameSlot(nint commandPool, nint commandBuffer, nint fence, nint imageAvailable, nint descriptorPool)
    {
        public nint CommandPool { get; } = commandPool;
        public nint CommandBuffer { get; } = commandBuffer;
        public nint Fence { get; } = fence;
        public nint ImageAvailable { get; } = imageAvailable;
        public nint DescriptorPool { get; } = descriptorPool;

        private readonly List<HostBuffer> _uploads = [];

        public void ResetUploads()
        {
            foreach (HostBuffer buf in _uploads)
            {
                buf.Reset();
            }
        }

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
            foreach (HostBuffer buf in _uploads)
            {
                allocator.DestroyHostBuffer(buf);
            }
            _uploads.Clear();
            if (DescriptorPool != 0) device.Functions.DestroyDescriptorPool(device.Handle, DescriptorPool, null);
            if (ImageAvailable != 0) device.Functions.DestroySemaphore(device.Handle, ImageAvailable, null);
            if (Fence != 0) device.Functions.DestroyFence(device.Handle, Fence, null);
            if (CommandPool != 0) device.Functions.DestroyCommandPool(device.Handle, CommandPool, null);
        }
    }
}
