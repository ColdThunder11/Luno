// Unit and Linux platform tests for Luno.Linux: the X11 backend, its FreeType
// text engine and Luno's PNG decoder. The layout, key-map, filter, dialog and
// decoder tests run on every OS; the live X11 tests run on a Linux host with
// a display, as WSLg has.

using System;
using Luno.Testing;
using Luno.Linux.Interop;

namespace Luno.Linux.Tests;

internal static unsafe class Program
{
    private static int Main()
    {
        Test.Run("Native probes reject missing libraries and incomplete symbol sets", () =>
        {
            Assert.False(NativeProbe.HasExports("libLunoMissing.so.0", "missing"));
            string library = OperatingSystem.IsWindows() ? "kernel32.dll" :
                OperatingSystem.IsMacOS() ? "/usr/lib/libSystem.B.dylib" : "libc.so.6";
            string symbol = OperatingSystem.IsWindows() ? "GetCurrentProcessId" : "getpid";
            Assert.True(NativeProbe.HasExports(library, symbol));
            Assert.False(NativeProbe.HasExports(library, symbol, "LunoMissingExport"));
            Assert.False(XShm.Available(0));
        });
        LayoutTests.Run();
        TextLayoutTests.Run();
        FribidiLayoutTests.Run();
        TextTests.Run();
        KeyMapTests.Run();
        PngTests.Run();
        DesktopTests.Run();
        if (OperatingSystem.IsLinux())
        {
            LiveTextTests.Run();
            LiveImageTests.Run();
            LiveX11Tests.Run();
            LiveVulkanTests.Run();
            LiveDesktopTests.Run();
            LiveInputTests.Run();
        }
        else
        {
            Console.WriteLine("skip [linux] live X11 and text tests (they need a Linux host)");
        }
        return Test.Exit();
    }
}
