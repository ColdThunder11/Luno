// The renderers of a
// process share one Vulkan instance, physical device, logical device and
// queue: a device costs the driver tens of megabytes. So does what never
// changes once made; each renderer keeps its command buffers, its memory and
// its images. Submitting to the queue takes the device's lock, as renderers
// of other threads submit too. The device goes with its last renderer; the
// instance stays.
//
// Vulkan draws on the GPU only: a device Vulkan says is a CPU is refused, as
// it draws slower than Luno's own CPU renderer and costs as much memory as a
// driver, unless LUNO_GPU=1 asks for a device whatever it draws on.
// LUNO_GPU_DEVICE picks a device among several, by its index in Vulkan's
// order or by a part of its name; otherwise the first GPU in Vulkan's order.

using System.Text;
using Luno.Vulkan.Interop;

namespace Luno.Vulkan;

/// <summary>The error of renderers made where Vulkan has no device on a GPU:
/// surfaces draw in memory then, on the CPU.</summary>
public sealed class NoGpuException(string message) : VkException(message);

/// <summary>The device the renderers of a process share, with what never
/// changes once made.</summary>
internal sealed unsafe class SharedDevice
{
    internal int Refs;

    internal nint Instance;
    internal InstanceFuncs Inst = null!;
    internal nint Physical; // the physical device
    internal nint Handle;   // the logical device
    internal readonly DeviceFuncs Functions = new();
    internal nint Queue;
    internal uint Family;
    internal readonly object QueueLock = new(); // serializes the submissions to the queue

    internal string Name = "";
    internal bool Software; // a CPU, as lavapipe
    internal bool Dual;     // dual-source blending
    internal bool Demote;   // shaders may demote invocations to helpers
    internal bool Core13;
    internal PhysicalDeviceMemoryProperties Memory;
    internal ulong Align;   // of the offsets into buffers the shaders read
    internal ulong Atom;    // nonCoherentAtomSize
    internal int MaxImage;
    internal Guid Uuid;     // the pipeline cache's: of the device and its driver

    /// <summary>The API version the device was made for.</summary>
    internal uint Api;

    /// <summary>Makes the device, on the process's instance.</summary>
    internal static SharedDevice Create(bool software)
    {
        VulkanInstance instance = VulkanInstance.Get;
        var device = new SharedDevice
        {
            Instance = instance.Handle,
            Inst = instance.Funcs,
        };
        Candidate chosen = device.Choose(software, instance.Api);
        device.Create(chosen);
        return device;
    }

    /// <summary>Picks the physical device to draw with.</summary>
    private Candidate Choose(bool software, uint api)
    {
        uint count = 0;
        Inst.EnumeratePhysicalDevices(Instance, &count, null);
        if (count == 0)
        {
            throw new NoGpuException("vulkan: no GPU");
        }
        var physical = new nint[count];
        fixed (nint* p = physical)
        {
            Loader.Check("vkEnumeratePhysicalDevices", Inst.EnumeratePhysicalDevices(Instance, &count, p));
        }
        var candidates = new List<Candidate>((int)count);
        for (int i = 0; i < count; i++)
        {
            candidates.Add(Examine(i, physical[i], api));
        }
        return PickDevice.Pick(candidates, Environment.GetEnvironmentVariable("LUNO_GPU_DEVICE") ?? string.Empty, software);
    }

    /// <summary>Finds what a physical device has, and whether it can draw.</summary>
    private Candidate Examine(int index, nint physical, uint api)
    {
        var c = new Candidate { Physical = physical, Index = index };
        fixed (PhysicalDeviceProperties* props = &c.Props)
        {
            Inst.GetPhysicalDeviceProperties(physical, props);
        }
        c.Api = Math.Min(Properties.U32(ref c.Props, Properties.ApiVersion) & ~0xFFFu, api);
        c.Kind = Properties.U32(ref c.Props, Properties.DeviceType);
        c.Name = Properties.String(ref c.Props, Properties.DeviceName, 256);
        if (c.Api < Vk.ApiVersion11)
        {
            c.Unusable = "Vulkan 1.0 alone";
            return c;
        }
        c.Core13 = c.Api >= Vk.ApiVersion13;

        uint count = 0;
        Inst.EnumerateDeviceExtensionProperties(physical, null, &count, null);
        if (count > 0)
        {
            var extensions = new ExtensionProperties[count];
            fixed (ExtensionProperties* p = extensions)
            {
                Inst.EnumerateDeviceExtensionProperties(physical, null, &count, p);
            }
            for (int i = 0; i < count; i++)
            {
                c.Exts.Add(extensions[i].GetName());
            }
        }
        DynamicRenderingFeatures dynamic = new() { SType = Vk.StructureType.PhysicalDeviceDynamicRenderingFeatures };
        DemoteFeatures demote = new() { SType = Vk.StructureType.PhysicalDeviceShaderDemoteToHelperInvocationFeatures };
        PhysicalDeviceFeatures2 features = new() { SType = Vk.StructureType.PhysicalDeviceFeatures2 };
        if (c.Core13 || c.Has("VK_KHR_dynamic_rendering"))
        {
            features.Next = &dynamic;
            if (c.Core13 || c.Has("VK_EXT_shader_demote_to_helper_invocation"))
            {
                dynamic.Next = &demote;
            }
        }
        Inst.GetPhysicalDeviceFeatures2(physical, &features);
        const int dualSrcBlend = 7;
        c.Dual = features.Features[dualSrcBlend] != 0;
        c.Dynamic = dynamic.DynamicRendering != 0;
        c.Demote = demote.Demote != 0;
        if (!c.Dynamic)
        {
            c.Unusable = "no dynamic rendering";
            return c;
        }

        Inst.GetPhysicalDeviceQueueFamilyProperties(physical, &count, null);
        var families = new QueueFamilyProperties[count];
        if (count > 0)
        {
            fixed (QueueFamilyProperties* p = families)
            {
                Inst.GetPhysicalDeviceQueueFamilyProperties(physical, &count, p);
            }
        }
        c.Unusable = "no graphics queue";
        for (int i = 0; i < count; i++)
        {
            if ((families[i].Flags & Vk.QueueFlag.Graphics) != 0 && families[i].Count > 0)
            {
                c.Family = (uint)i;
                c.Unusable = "";
                break;
            }
        }
        // Without VK_KHR_swapchain, a device cannot present to a window.
        if (c.Unusable.Length == 0 && !c.Has("VK_KHR_swapchain"))
        {
            c.Unusable = "no swap chain";
        }
        return c;
    }

    /// <summary>Makes the logical device of c.</summary>
    private void Create(Candidate c)
    {
        Physical = c.Physical;
        Family = c.Family;
        Name = c.Name;
        Api = c.Api;
        Core13 = c.Core13;
        Software = c.Kind == Vk.DeviceType.Cpu;
        Dual = c.Dual && Environment.GetEnvironmentVariable("LUNO_VULKAN_DUAL") != "0";
        Uuid = Properties.Guid(ref c.Props);
        Align = Math.Max(Math.Max(Properties.U64(ref c.Props, Properties.MinStorageAlign), Properties.U64(ref c.Props, Properties.MinUniformAlign)), 256);
        Atom = Math.Max(Properties.U64(ref c.Props, Properties.NonCoherentAtomSize), 1);
        MaxImage = (int)Properties.U32(ref c.Props, Properties.MaxImageDimension2D);
        fixed (PhysicalDeviceMemoryProperties* memory = &Memory)
        {
            Inst.GetPhysicalDeviceMemoryProperties(c.Physical, memory);
        }

        List<string> exts = [];
        if (!c.Core13)
        {
            exts.Add("VK_KHR_dynamic_rendering");
            if (c.Api < Vk.ApiVersion12)
            {
                exts.Add("VK_KHR_depth_stencil_resolve");
                exts.Add("VK_KHR_create_renderpass2");
                exts.Add("VK_KHR_maintenance2");
                exts.Add("VK_KHR_multiview");
            }
        }
        exts.Add("VK_KHR_swapchain");
        if (c.Demote && !c.Core13)
        {
            exts.Add("VK_EXT_shader_demote_to_helper_invocation");
        }
        // The names, zero-ended, back to back, and the pointers to them.
        Span<byte> names = stackalloc byte[64 * exts.Count];
        void** pointers = stackalloc void*[exts.Count];
        int at = 0;
        fixed (byte* start = names)
        {
            for (int i = 0; i < exts.Count; i++)
            {
                pointers[i] = start + at;
                at += Encoding.ASCII.GetBytes(exts[i], names[at..]) + 1; // the zero stays after the bytes
            }
        }

        float priority = 1;
        DeviceQueueCreateInfo queue = new()
        {
            SType = Vk.StructureType.DeviceQueueCreateInfo,
            Family = c.Family,
            Count = 1,
            Priorities = &priority,
        };
        DynamicRenderingFeatures dynamic = new() { SType = Vk.StructureType.PhysicalDeviceDynamicRenderingFeatures, DynamicRendering = 1 };
        DemoteFeatures demote = new() { SType = Vk.StructureType.PhysicalDeviceShaderDemoteToHelperInvocationFeatures, Demote = 1 };
        if (c.Demote)
        {
            dynamic.Next = &demote;
            Demote = true;
        }
        PhysicalDeviceFeatures2 features = new() { SType = Vk.StructureType.PhysicalDeviceFeatures2, Next = &dynamic };
        if (Dual)
        {
            features.Features[7] = 1;
        }
        DeviceCreateInfo ci = new()
        {
            SType = Vk.StructureType.DeviceCreateInfo,
            Next = &features,
            QueueCount = 1,
            Queues = &queue,
            ExtCount = (uint)exts.Count,
            Exts = pointers,
        };
        nint handle = 0;
        Loader.Check("vkCreateDevice", Inst.CreateDevice(c.Physical, &ci, null, &handle));
        Handle = handle;
        try
        {
            Functions.Load(Handle, Inst.GetDeviceProcAddr, c.Core13);
            nint q = 0;
            Functions.GetDeviceQueue(Handle, Family, 0, &q);
            Queue = q;
        }
        catch
        {
            Destroy();
            throw;
        }
    }

    /// <summary>Frees the device. The process's instance stays.</summary>
    internal void Destroy()
    {
        if (Handle != 0)
        {
            Functions.DeviceWaitIdle(Handle);
            Functions.DestroyDevice(Handle, null);
            Handle = 0;
        }
    }

    /// <summary>Submits command buffer cb to the queue, signaling fence once
    /// the GPU finished it; unless 0, cb waits on the semaphore wait before
    /// it starts, and the semaphore signal is signaled with fence.</summary>
    internal void Submit(nint commandBuffer, nint fence, nint wait, nint signal)
    {
        SubmitInfo info = new() { SType = Vk.StructureType.SubmitInfo, CommandBufferCount = 1, CommandBuffers = &commandBuffer };
        uint stage = Vk.PipelineStage.AllCommands;
        if (wait != 0)
        {
            info.WaitCount = 1;
            info.WaitSemaphores = &wait;
            info.WaitStages = &stage;
        }
        if (signal != 0)
        {
            info.SignalCount = 1;
            info.SignalSemaphores = &signal;
        }
        lock (QueueLock)
        {
            Loader.Check("vkQueueSubmit", Functions.QueueSubmit(Queue, 1, &info, fence));
        }
    }

    /// <summary>Waits for the queue to finish all it was given.</summary>
    internal void WaitIdle()
    {
        lock (QueueLock)
        {
            Functions.QueueWaitIdle(Queue);
        }
    }

    /// <summary>The index of a memory type among the bits of memory types
    /// that has the properties want, preferring one with prefer too, or -1.</summary>
    internal int MemoryType(uint bits, uint want, uint prefer)
    {
        int found = -1;
        for (int i = 0; i < Memory.TypeCount; i++)
        {
            uint flags = Memory.Type(i).Flags;
            if ((bits & (1u << i)) == 0 || (flags & want) != want)
            {
                continue;
            }
            if ((flags & prefer) == prefer)
            {
                return i;
            }
            if (found < 0)
            {
                found = i;
            }
        }
        return found;
    }
}

/// <summary>Picks the physical device the renderers draw with.</summary>
internal static class PickDevice
{
    /// <summary>Picks the device to draw with among candidates, in Vulkan's
    /// order, with pick the device LUNO_GPU_DEVICE asks for: its index or a
    /// part of its name. It takes the first GPU that can draw. A device
    /// drawing on a CPU is taken only with software, and only where there is
    /// no GPU.</summary>
    internal static Candidate Pick(List<Candidate> candidates, string pick, bool software)
    {
        Candidate? best = null;
        List<string> why = [];
        foreach (var c in candidates)
        {
            if (pick.Length > 0)
            {
                if (int.TryParse(pick, out int index))
                {
                    if (index != c.Index)
                    {
                        continue;
                    }
                }
                else if (!c.Name.Contains(pick, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }
            if (c.Unusable.Length == 0 && c.Kind == Vk.DeviceType.Cpu && !software)
            {
                c.Unusable = "draws on the CPU";
            }
            if (c.Unusable.Length > 0)
            {
                why.Add(c.Name + ": " + c.Unusable);
                continue;
            }
            if (best is null || (best.Kind == Vk.DeviceType.Cpu && c.Kind != Vk.DeviceType.Cpu))
            {
                best = c;
            }
        }
        if (best is null)
        {
            if (why.Count == 0 && pick.Length > 0)
            {
                // Not NoGpu: the app asked for a device, and must hear that there is none so named.
                throw new VkException("vulkan: no device \"" + pick + "\" (LUNO_GPU_DEVICE)");
            }
            throw new NoGpuException("vulkan: no GPU (" + string.Join("; ", why) + ")");
        }
        return best;
    }
}

/// <summary>A physical device a renderer could draw with.</summary>
internal sealed unsafe class Candidate
{
    internal nint Physical;
    internal int Index;
    internal string Name = string.Empty;
    internal uint Kind;
    internal uint Api;
    internal uint Family;
    internal HashSet<string> Exts = [];
    internal bool Dual;
    internal bool Dynamic; // dynamic rendering, in Vulkan 1.3 or by extension
    internal bool Demote;  // demoting to helper invocations
    internal PhysicalDeviceProperties Props;
    internal string Unusable = string.Empty; // why not, when not empty
    internal bool Core13;

    internal bool Has(string extension) => Exts.Contains(extension);
}

/// <summary>Holds the device the renderers share, which goes with its last one.</summary>
internal static class Devices
{
    private static readonly object Gate = new();
    private static SharedDevice? _current;

    // A reference to _current that Keep kept, which the next renderer takes over.
    private static SharedDevice? _kept;

    /// <summary>Returns the device new renderers share, which the caller
    /// releases with Release. With software, a device drawing on the CPU will
    /// do, where there is none on a GPU.</summary>
    internal static SharedDevice Acquire(bool software)
    {
        lock (Gate)
        {
            software |= Environment.GetEnvironmentVariable("LUNO_GPU") == "1";
            if (_current is { } current)
            {
                if (current.Software && !software)
                {
                    // The current device draws on the CPU, which this renderer
                    // may not: Vulkan has none on a GPU, as the current one's
                    // choice found.
                    throw new NoGpuException("vulkan: no GPU");
                }
                if (ReferenceEquals(_kept, current))
                {
                    _kept = null; // its reference is the caller's now
                }
                else
                {
                    current.Refs++;
                }
                return current;
            }
            SharedDevice device = SharedDevice.Create(software);
            device.Refs = 1;
            _current = device;
            return device;
        }
    }

    /// <summary>Lets go of the device as Release does, but keeps the device
    /// made for a while, as a renderer is likely to take it soon after.</summary>
    internal static void Keep(SharedDevice device)
    {
        lock (Gate)
        {
            if (device.Refs <= 1 && _kept is null)
            {
                _kept = device; // the reference stays, dropped by the next Acquire
                return;
            }
        }
        Release(device);
    }

    /// <summary>Discards a lost device so the next <see cref="Acquire"/> creates a fresh logical device.</summary>
    internal static void DiscardLost(SharedDevice device)
    {
        lock (Gate)
        {
            if (ReferenceEquals(_kept, device))
            {
                _kept = null;
            }
            if (ReferenceEquals(_current, device))
            {
                _current = null;
            }
            if (--device.Refs > 0)
            {
                return;
            }
            try { device.Destroy(); }
            catch { /* Best-effort cleanup after VK_ERROR_DEVICE_LOST. */ }
        }
    }

    /// <summary>Lets go of the device, freeing it with its last renderer.</summary>
    internal static void Release(SharedDevice device)
    {
        lock (Gate)
        {
            if (--device.Refs > 0)
            {
                return;
            }
            if (ReferenceEquals(_kept, device))
            {
                _kept = null;
            }
            if (ReferenceEquals(_current, device))
            {
                _current = null;
            }
            device.Destroy();
        }
    }
}

/// <summary>The process's Vulkan instance, made with its first device and
/// kept until it exits: devices come and go, the instance stays. It costs the
/// driver little; the device is what is heavy.</summary>
internal sealed unsafe class VulkanInstance
{
    private VulkanInstance(nint handle, uint api)
    {
        Handle = handle;
        Api = api;
        Funcs.Load(handle);
    }

    internal readonly nint Handle;
    internal readonly InstanceFuncs Funcs = new();

    /// <summary>The API version devices are made for.</summary>
    internal readonly uint Api;

    internal static readonly Lazy<VulkanInstance> Made = new(Create);

    /// <summary>Makes the process's Vulkan instance, the first time, on the
    /// calling thread; the loader's thread rules want it on the main thread.</summary>
    internal static VulkanInstance Get => Made.Value;

    private static VulkanInstance Create()
    {
        if (Loader.Error is { } error)
        {
            throw new NoGpuException(error);
        }
        void* enumerateVersion = Loader.Global("vkEnumerateInstanceVersion\0"u8);
        if (enumerateVersion == null)
        {
            throw new NoGpuException("vulkan: the loader has Vulkan 1.0 alone");
        }
        uint version = 0;
        ((delegate* unmanaged<uint*, int>)enumerateVersion)(&version);
        if (version < Vk.ApiVersion11)
        {
            throw new NoGpuException("vulkan: the loader has Vulkan 1.0 alone");
        }
        uint api = Math.Min(version & ~0xFFFu, Vk.ApiVersion13);

        // The extensions of the surface, for swap chains: the loader has them
        // whenever it can present to windows. Which make windows depends on
        // the platform: HWNDs or X11 windows.
        string? windows = OperatingSystem.IsWindows() ? "VK_KHR_win32_surface"
            : OperatingSystem.IsLinux() ? "VK_KHR_xlib_surface" : null;
        void* enumerateExtensions = Loader.Global("vkEnumerateInstanceExtensionProperties\0"u8);
        var extensions = new List<string>();
        if (windows is not null && enumerateExtensions != null && Has(enumerateExtensions, "VK_KHR_surface") && Has(enumerateExtensions, windows))
        {
            extensions.Add("VK_KHR_surface");
            extensions.Add(windows);
        }
        Span<byte> names = stackalloc byte[64 * extensions.Count];
        void** pointers = stackalloc void*[extensions.Count];
        fixed (byte* start = names)
        {
            for (int i = 0; i < extensions.Count; i++)
            {
                pointers[i] = start + i * 64;
                Encoding.ASCII.GetBytes(extensions[i], names[(i * 64)..]);
            }
        }

        Span<byte> engine = stackalloc byte[16];
        Encoding.ASCII.GetBytes("Luno", engine); // the zero after the bytes stays
        nint handle = 0;
        fixed (byte* engineName = engine)
        {
            ApplicationInfo app = new()
            {
                SType = Vk.StructureType.ApplicationInfo,
                EngineName = engineName,
                EngineVersion = 1,
                ApiVersion = api,
            };
            InstanceCreateInfo ci = new()
            {
                SType = Vk.StructureType.InstanceCreateInfo,
                App = &app,
                ExtCount = (uint)extensions.Count,
                Exts = pointers,
            };
            void* create = Loader.Global("vkCreateInstance\0"u8);
            int result = ((delegate* unmanaged<InstanceCreateInfo*, void*, nint*, int>)create)(&ci, null, &handle);
            if (result == -9) // VK_ERROR_INCOMPATIBLE_DRIVER: loader installed without a usable driver
                throw new NoGpuException("vulkan: no compatible driver");
            Loader.Check("vkCreateInstance", result);
        }
        return new VulkanInstance(handle, api);
    }

    /// <summary>Tells whether the loader has an instance extension.</summary>
    private static bool Has(void* enumerateExtensions, string name)
    {
        uint count = 0;
        var enumerate = (delegate* unmanaged<byte*, uint*, ExtensionProperties*, int>)enumerateExtensions;
        enumerate(null, &count, null);
        if (count == 0)
        {
            return false;
        }
        var extensions = new ExtensionProperties[count];
        fixed (ExtensionProperties* p = extensions)
        {
            enumerate(null, &count, p);
        }
        for (int i = 0; i < count; i++)
        {
            if (extensions[i].GetName() == name)
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>What Vulkan offers, for diagnostics.</summary>
public static unsafe class VulkanStatus
{
    /// <summary>Tests device selection with the same policy as the window renderer.</summary>
    public static bool IsAvailable()
    {
        try
        {
            var device = Devices.Acquire(false);
            Devices.Release(device);
            return true;
        }
        catch (VkException)
        {
            return false;
        }
    }

    /// <summary>The loader's version, or null when there is no Vulkan.</summary>
    public static Version? LoaderVersion
    {
        get
        {
            if (Loader.Error is { } error)
            {
                return null;
            }
            void* enumerateVersion = Loader.Global("vkEnumerateInstanceVersion\0"u8);
            if (enumerateVersion == null)
            {
                return new Version(1, 0);
            }
            uint version = 0;
            ((delegate* unmanaged<uint*, int>)enumerateVersion)(&version);
            return new Version((int)(version >> 22), (int)(version >> 12) & 0x3FF, (int)version & 0xFFF);
        }
    }

    /// <summary>Why Vulkan cannot be used, or null when it can.</summary>
    public static string? Error => Loader.Error;

    /// <summary>Describes what Vulkan offers: the loader, then each physical
    /// device with what it can do, a device a line.</summary>
    public static string Describe()
    {
        if (Loader.Error is { } error)
        {
            return error;
        }
        var text = new StringBuilder();
        Version? version = LoaderVersion;
        text.Append("loader ").Append(version).AppendLine();
        try
        {
            VulkanInstance instance = VulkanInstance.Get;
            text.Append("instance API ").Append(instance.Api >> 22).Append('.').Append((instance.Api >> 12) & 0x3FF).AppendLine();
            uint count = 0;
            instance.Funcs.EnumeratePhysicalDevices(instance.Handle, &count, null);
            var physical = new nint[count];
            fixed (nint* p = physical)
            {
                instance.Funcs.EnumeratePhysicalDevices(instance.Handle, &count, p);
            }
            for (int i = 0; i < count; i++)
            {
                PhysicalDeviceProperties props = default;
                instance.Funcs.GetPhysicalDeviceProperties(physical[i], &props);
                uint api = Properties.U32(ref props, Properties.ApiVersion) & ~0xFFFu;
                text.Append("device ").Append(i).Append(": ").Append(Properties.String(ref props, Properties.DeviceName, 256))
                    .Append(", Vulkan ").Append(api >> 22).Append('.').Append((api >> 12) & 0x3FF)
                    .Append(", type ").Append(Properties.U32(ref props, Properties.DeviceType))
                    .Append(", max image ").Append(Properties.U32(ref props, Properties.MaxImageDimension2D)).AppendLine();
            }
        }
        catch (VkException e)
        {
            text.AppendLine(e.Message);
        }
        return text.ToString();
    }
}
