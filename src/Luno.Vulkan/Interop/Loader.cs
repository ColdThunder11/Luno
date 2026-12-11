// Ported from MyGo (MIT), internal/gpu/vulkan/vk.go. Vulkan is called without
// a binding library: vulkan-1.dll exports vkGetInstanceProcAddr alone; the
// other functions are found by name and called through typed function
// pointers. The structs Vulkan takes are declared in Structs.cs, with the
// layout of vulkan_core.h on 64-bit systems.

using System.Runtime.InteropServices;
using System.Text;
using Luno.Core;

namespace Luno.Vulkan.Interop;

/// <summary>A Vulkan function's failure.</summary>
public class VkException(string message) : Exception(message)
{
    internal VkException(string what, int result)
        : this(what + " failed (" + Loader.ResultName(result) + ")") { }
}

internal static unsafe partial class Native
{
    static Native() => SystemDlls.Pin(typeof(Native).Assembly);

    [LibraryImport("vulkan-1.dll")]
    internal static partial void* vkGetInstanceProcAddr(nint instance, byte* name);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetModuleHandleW(char* moduleName);
}

/// <summary>Holds vulkan-1.dll and its global functions.</summary>
internal static unsafe class Loader
{
    /// <summary>Opens the loader once: null when Vulkan can be used, else why
    /// it cannot.</summary>
    private static readonly Lazy<string?> Probed = new(Probe);

    /// <summary>Null when Vulkan can be used, and why it cannot otherwise.</summary>
    public static string? Error => Probed.Value;

    private static string? Probe()
    {
        try
        {
            // A function is asked for by name: pName must be a zero-ended
            // string, which the loader reads without checking it.
            if (Global("vkCreateInstance\0"u8) == null
                || Global("vkEnumerateInstanceExtensionProperties\0"u8) == null)
            {
                return "vulkan: the loader has no vkCreateInstance";
            }
            return null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return "vulkan: no vulkan-1.dll";
        }
    }

    /// <summary>Finds a global function of the loader, or null.</summary>
    public static void* Global(ReadOnlySpan<byte> name)
    {
        fixed (byte* n = name)
        {
            return Native.vkGetInstanceProcAddr(0, n);
        }
    }

    /// <summary>Finds a function of an instance, or null.</summary>
    public static void* Proc(nint instance, ReadOnlySpan<byte> name)
    {
        fixed (byte* n = name)
        {
            return Native.vkGetInstanceProcAddr(instance, n);
        }
    }

    /// <summary>Finds a function of a device, or null.</summary>
    public static void* DeviceProc(nint device, delegate* unmanaged<nint, byte*, void*> getDeviceProcAddr, ReadOnlySpan<byte> name)
    {
        if (getDeviceProcAddr == null)
        {
            return null;
        }
        fixed (byte* n = name)
        {
            return getDeviceProcAddr(device, n);
        }
    }

    /// <summary>Returns the pointer of a function Vulkan was asked for; it
    /// fails when there is none: owner is "the instance", "the device"...,
    /// and name ends with a zero.</summary>
    public static void* Need(void* pointer, string owner, ReadOnlySpan<byte> name)
    {
        if (pointer == null)
        {
            throw new VkException("vulkan: " + owner + " has no " + Encoding.UTF8.GetString(name[..^1]));
        }
        return pointer;
    }

    /// <summary>Throws for a VkResult below VK_SUCCESS.</summary>
    public static void Check(string what, int result)
    {
        if (result < 0)
        {
            throw new VkException(what, result);
        }
    }

    /// <summary>The name of a VkResult, for errors.</summary>
    public static string ResultName(int result)
    {
        return result switch
        {
            -1 => "out of host memory",
            -2 => "out of device memory",
            -3 => "initialization failed",
            -4 => "device lost",
            -5 => "memory map failed",
            -6 => "layer not present",
            -7 => "extension not present",
            -8 => "feature not present",
            -9 => "incompatible driver",
            -11 => "format not supported",
            -1000069000 => "out of pool memory",
            -1000072003 => "invalid external handle",
            -1000158000 => "invalid DRM format modifier plane layout",
            _ => "VkResult " + result,
        };
    }
}
