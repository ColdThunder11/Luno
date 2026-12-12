// Unit and Linux platform tests for Luno.Linux: the X11 backend, its FreeType
// text engine and Luno's PNG decoder. The layout, key-map, filter, dialog and
// decoder tests run on every OS; the live X11 tests run on a Linux host with
// a display, as WSLg has.

using System;
using Luno.Testing;

namespace Luno.Linux.Tests;

internal static unsafe class Program
{
    private static int Main()
    {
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
