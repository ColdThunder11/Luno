// Ported from MyGo (MIT), internal/gpu/vulkan/vk.go, with the structures of
// VK_KHR_win32_surface, VK_KHR_xlib_surface and VK_KHR_swapchain that MyGo did
// not need. Each is
// declared with the layout of vulkan_core.h on 64-bit systems, which is why
// the renderer builds for x64 and arm64 alone. Pointers in them do not keep
// what they point to alive: callers fix managed memory for the call, or
// give the renderer memory it allocated itself.

using System;
using System.Runtime.InteropServices;

namespace Luno.Vulkan.Interop;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Extent3D
{
    public uint Width, Height, Depth;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Offset3D
{
    public int X, Y, Z;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Rect2D
{
    public int X, Y;
    public uint Width, Height;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Viewport
{
    public float X, Y, Width, Height, MinDepth, MaxDepth;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ApplicationInfo
{
    public uint SType;
    public void* Next;
    public byte* AppName;
    public uint AppVersion;
    public byte* EngineName;
    public uint EngineVersion;
    public uint ApiVersion;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct InstanceCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public ApplicationInfo* App;
    public uint LayerCount;
    public void* Layers;
    public uint ExtCount;
    public void* Exts;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DeviceQueueCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint Family;
    public uint Count;
    public float* Priorities;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DeviceCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint QueueCount;
    public DeviceQueueCreateInfo* Queues;
    public uint LayerCount;
    public void* Layers;
    public uint ExtCount;
    public void* Exts;
    public void* Features;
}

/// <summary>VkPhysicalDeviceFeatures2, whose features are VkPhysicalDeviceFeatures'
/// 55 booleans: dualSrcBlend is the eighth.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PhysicalDeviceFeatures2
{
    public uint SType;
    public void* Next;
    public fixed uint Features[55];
}

/// <summary>VkPhysicalDeviceDynamicRenderingFeatures.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DynamicRenderingFeatures
{
    public uint SType;
    public void* Next;
    public uint DynamicRendering;
}

/// <summary>VkPhysicalDeviceShaderDemoteToHelperInvocationFeatures.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DemoteFeatures
{
    public uint SType;
    public void* Next;
    public uint Demote;
}

/// <summary>VkPhysicalDeviceProperties, read at offsets (see Properties).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PhysicalDeviceProperties
{
    public fixed ulong Words[824 / 8];
}

/// <summary>Offsets in <see cref="PhysicalDeviceProperties"/>.</summary>
internal static unsafe class Properties
{
    public const int ApiVersion = 0;
    public const int DeviceType = 16;
    public const int DeviceName = 20;
    public const int PipelineCacheUuid = 276;
    public const int Limits = 296;
    public const int MaxImageDimension2D = Limits + 4;
    public const int MaxPushConstants = Limits + 32;
    public const int MinUniformAlign = Limits + 320;
    public const int MinStorageAlign = Limits + 328;
    public const int NonCoherentAtomSize = Limits + 496;
    public const int Size = 824;

    public static uint U32(ref PhysicalDeviceProperties p, int offset)
    {
        return MemoryMarshal.Read<uint>(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref p, 1))[offset..]);
    }

    public static ulong U64(ref PhysicalDeviceProperties p, int offset)
    {
        return MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref p, 1))[offset..]);
    }

    /// <summary>The pipeline cache's UUID, of the device and its driver.</summary>
    public static Guid Guid(ref PhysicalDeviceProperties p)
    {
        return new Guid(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref p, 1)).Slice(PipelineCacheUuid, 16));
    }

    /// <summary>Returns the zero-ended string at offset, as ASCII.</summary>
    public static string String(ref PhysicalDeviceProperties p, int offset, int max)
    {
        string text = System.Text.Encoding.ASCII.GetString(
            MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref p, 1)).Slice(offset, max));
        int end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct QueueFamilyProperties
{
    public uint Flags, Count, TimestampBits;
    public Extent3D Granularity;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MemoryType
{
    public uint Flags, Heap;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MemoryHeap
{
    public ulong Size;
    public uint Flags;
}

/// <summary>VkPhysicalDeviceMemoryProperties: 32 memory types, then 16 heaps.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PhysicalDeviceMemoryProperties
{
    public uint TypeCount;
    public fixed uint Types[32 * 2];
    public uint HeapCount;
    public MemoryHeap Heap0, Heap1, Heap2, Heap3, Heap4, Heap5, Heap6, Heap7;
    public MemoryHeap Heap8, Heap9, Heap10, Heap11, Heap12, Heap13, Heap14, Heap15;

    public MemoryType Type(int i) => new() { Flags = Types[i * 2], Heap = Types[i * 2 + 1] };

    public MemoryHeap Heap(int i)
    {
        fixed (PhysicalDeviceMemoryProperties* p = &this)
        {
            return (&p->Heap0)[i];
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ExtensionProperties
{
    public fixed byte Name[256];
    public uint Version;

    /// <summary>The extension's name, as ASCII: zero-ended, or the whole field.</summary>
    public string GetName()
    {
        ExtensionProperties copy = this;
        string text = System.Text.Encoding.ASCII.GetString(MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref copy, 1))[..256]);
        int end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MemoryAllocateInfo
{
    public uint SType;
    public void* Next;
    public ulong Size;
    public uint TypeIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MemoryRequirements
{
    public ulong Size, Alignment;
    public uint TypeBits;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MappedMemoryRange
{
    public uint SType;
    public void* Next;
    public nint Memory;
    public ulong Offset, Size;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BufferCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public ulong Size;
    public uint Usage;
    public uint Sharing;
    public uint FamilyCount;
    public void* Families;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint ImageType;
    public uint Format;
    public Extent3D Extent;
    public uint MipLevels;
    public uint ArrayLayers;
    public uint Samples;
    public uint Tiling;
    public uint Usage;
    public uint Sharing;
    public uint FamilyCount;
    public void* Families;
    public uint InitialLayout;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageSubresourceRange
{
    public uint Aspect, BaseMip, Levels, BaseLayer, Layers;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageSubresourceLayers
{
    public uint Aspect, Mip, BaseLayer, Layers;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageSubresource
{
    public uint Aspect, Mip, Layer;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageViewCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public nint Image;
    public uint ViewType;
    public uint Format;
    public fixed uint Components[4];
    public ImageSubresourceRange SubresourceRange;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SamplerCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint MagFilter, MinFilter;
    public uint MipmapMode;
    public uint AddressU, AddressV, AddressW;
    public float MipLodBias;
    public uint Anisotropy;
    public float MaxAnisotropy;
    public uint Compare, CompareOp;
    public float MinLod, MaxLod;
    public uint BorderColor;
    public uint Unnormalized;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ShaderModuleCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public nuint CodeSize;
    public uint* Code;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineCacheCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public nuint DataSize;
    public void* Data;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DescriptorSetLayoutBinding
{
    public uint Binding, DescriptorType, Count, Stages;
    public void* ImmutableSamplers;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DescriptorSetLayoutCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint BindingCount;
    public DescriptorSetLayoutBinding* Bindings;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PushConstantRange
{
    public uint Stages, Offset, Size;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineLayoutCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint SetCount;
    public nint* Sets;
    public uint RangeCount;
    public PushConstantRange* Ranges;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DescriptorPoolSize
{
    public uint DescriptorType, Count;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DescriptorPoolCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint MaxSets;
    public uint SizeCount;
    public DescriptorPoolSize* Sizes;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DescriptorSetAllocateInfo
{
    public uint SType;
    public void* Next;
    public nint Pool;
    public uint Count;
    public nint* Layouts;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DescriptorImageInfo
{
    public nint Sampler, View;
    public uint Layout;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DescriptorBufferInfo
{
    public nint Buffer;
    public ulong Offset, Range;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WriteDescriptorSet
{
    public uint SType;
    public void* Next;
    public nint Set;
    public uint Binding;
    public uint ArrayElement;
    public uint Count;
    public uint DescriptorType;
    public DescriptorImageInfo* Image;
    public DescriptorBufferInfo* Buffer;
    public void* TexelView;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SpecializationMapEntry
{
    public uint Id, Offset;
    public nuint Size;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SpecializationInfo
{
    public uint EntryCount;
    public SpecializationMapEntry* Entries;
    public nuint DataSize;
    public uint* Data;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineShaderStageCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint Stage;
    public nint Module;
    public byte* Name;
    public SpecializationInfo* Spec;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineVertexInputStateCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint BindingCount;
    public void* Bindings;
    public uint AttributeCount;
    public void* Attributes;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineInputAssemblyStateCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint Topology;
    public uint PrimitiveRestart;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineViewportStateCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint ViewportCount;
    public void* Viewports;
    public uint ScissorCount;
    public void* Scissors;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineRasterizationStateCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint DepthClamp, RasterizerDiscard;
    public uint PolygonMode, CullMode, FrontFace;
    public uint DepthBias;
    public float DepthBiasConstant, DepthBiasClamp, Slope;
    public float LineWidth;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineMultisampleStateCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint Samples;
    public uint SampleShading;
    public float MinSampleShading;
    public void* SampleMask;
    public uint AlphaToCoverage, AlphaToOne;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineColorBlendAttachmentState
{
    public uint Enable;
    public uint SrcColor, DstColor, ColorOp;
    public uint SrcAlpha, DstAlpha, AlphaOp, WriteMask;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineColorBlendStateCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint LogicOpEnable;
    public uint LogicOp;
    public uint AttachmentCount;
    public PipelineColorBlendAttachmentState* Attachments;
    public fixed float Constants[4];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineDynamicStateCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint Count;
    public uint* States;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PipelineRenderingCreateInfo
{
    public uint SType;
    public void* Next;
    public uint ViewMask;
    public uint ColorCount;
    public uint* ColorFormats;
    public uint DepthFormat;
    public uint StencilFormat;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GraphicsPipelineCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint StageCount;
    public PipelineShaderStageCreateInfo* Stages;
    public void* VertexInput;
    public void* InputAssembly;
    public void* Tessellation;
    public void* Viewport;
    public void* Rasterization;
    public void* Multisample;
    public void* DepthStencil;
    public void* ColorBlend;
    public void* Dynamic;
    public nint Layout;
    public nint RenderPass;
    public uint Subpass;
    public nint BasePipeline;
    public int BasePipelineIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CommandPoolCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public uint Family;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CommandBufferAllocateInfo
{
    public uint SType;
    public void* Next;
    public nint Pool;
    public uint Level;
    public uint Count;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CommandBufferBeginInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public void* Inheritance;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SubmitInfo
{
    public uint SType;
    public void* Next;
    public uint WaitCount;
    public nint* WaitSemaphores;
    public uint* WaitStages;
    public uint CommandBufferCount;
    public nint* CommandBuffers;
    public uint SignalCount;
    public nint* SignalSemaphores;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SemaphoreCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct FenceCreateInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MemoryBarrier
{
    public uint SType;
    public void* Next;
    public uint Src, Dst;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BufferMemoryBarrier
{
    public uint SType;
    public void* Next;
    public uint Src, Dst;
    public uint SrcFamily, DstFamily;
    public nint Buffer;
    public ulong Offset, Size;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageMemoryBarrier
{
    public uint SType;
    public void* Next;
    public uint Src, Dst;
    public uint OldLayout, NewLayout;
    public uint SrcFamily, DstFamily;
    public nint Image;
    public ImageSubresourceRange SubresourceRange;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BufferImageCopy
{
    public ulong Offset;
    public uint RowLength;
    public uint ImageHeight;
    public ImageSubresourceLayers SubresourceLayers;
    public Offset3D ImageOffset;
    public Extent3D ImageExtent;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageCopy
{
    public ImageSubresourceLayers Src;
    public Offset3D SrcOffset;
    public ImageSubresourceLayers Dst;
    public Offset3D DstOffset;
    public Extent3D Extent;
}

/// <summary>The float32 view of VkClearColorValue.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ClearColorValue
{
    public float R, G, B, A;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ClearAttachment
{
    public uint Aspect;
    public uint Attachment;
    public ClearColorValue Color;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ClearRect
{
    public Rect2D Rect;
    public uint BaseLayer, Layers;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RenderingAttachmentInfo
{
    public uint SType;
    public void* Next;
    public nint View;
    public uint Layout;
    public uint ResolveMode;
    public nint ResolveView;
    public uint ResolveLayout;
    public uint LoadOp, StoreOp;
    public ClearColorValue Clear;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RenderingInfo
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public Rect2D Area;
    public uint LayerCount;
    public uint ViewMask;
    public uint ColorCount;
    public RenderingAttachmentInfo* Colors;
    public void* Depth;
    public void* Stencil;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SubresourceLayout
{
    public ulong Offset, Size, RowPitch, ArrayPitch, DepthPitch;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct FormatProperties
{
    public uint Linear, Optimal, Buffer;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct FormatProperties2
{
    public uint SType;
    public void* Next;
    public FormatProperties FormatProperties;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PhysicalDeviceImageFormatInfo2
{
    public uint SType;
    public void* Next;
    public uint Format, ImageType, Tiling, Usage;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ImageFormatProperties2
{
    public uint SType;
    public void* Next;
    public Extent3D MaxExtent;
    public uint MaxMipLevels;
    public uint MaxArrayLayers;
    public uint SampleCounts;
    public ulong MaxResourceSize;
}

// VK_KHR_win32_surface.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Win32SurfaceCreateInfoKHR
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public nint Instance;
    public nint Window;
}

// VK_KHR_xlib_surface.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XlibSurfaceCreateInfoKHR
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public nint Dpy;
    public nint Window;
}

// VK_KHR_surface.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SurfaceCapabilitiesKHR
{
    public uint MinImageCount;
    public uint MaxImageCount;
    public Extent2D CurrentExtent;
    public Extent2D MinImageExtent;
    public Extent2D MaxImageExtent;
    public uint MaxImageArrayLayers;
    public uint SupportedTransforms;
    public uint CurrentTransform;
    public uint SupportedCompositeAlpha;
    public uint SupportedUsageFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Extent2D
{
    public uint Width, Height;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SurfaceFormatKHR
{
    public uint Format;
    public uint ColorSpace;
}

// VK_KHR_swapchain.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SwapchainCreateInfoKHR
{
    public uint SType;
    public void* Next;
    public uint Flags;
    public nint Surface;
    public uint MinImageCount;
    public uint ImageFormat;
    public uint ImageColorSpace;
    public Extent2D ImageExtent;
    public uint ImageArrayLayers;
    public uint ImageUsage;
    public uint ImageSharingMode;
    public uint QueueFamilyIndexCount;
    public uint* QueueFamilyIndices;
    public uint PreTransform;
    public uint CompositeAlpha;
    public uint PresentMode;
    public uint Clipped;
    public nint OldSwapchain;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PresentInfoKHR
{
    public uint SType;
    public void* Next;
    public uint WaitSemaphoreCount;
    public nint* WaitSemaphores;
    public uint SwapchainCount;
    public nint* Swapchains;
    public uint* ImageIndices;
    public int* Results;
}
