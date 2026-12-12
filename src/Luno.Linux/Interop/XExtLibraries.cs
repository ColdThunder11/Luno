// libXcursor and libXrandr, which every desktop has but a bare X server may
// not: their calls go through guards that tell when the library did not load,
// and the backend does without.

using System;
using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

internal static unsafe partial class Xcursor
{
    [LibraryImport("libXcursor.so.1", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint XcursorLibraryLoadCursor(nint display, string name);

    private static readonly bool Loaded = NativeProbe.HasExports("libXcursor.so.1", nameof(XcursorLibraryLoadCursor));

    internal static nint Load(nint display, string name) =>
        Loaded ? XcursorLibraryLoadCursor(display, name) : 0;
}

/// <summary>A screen's size, as RandR lists its sizes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XRRScreenSize
{
    public int Width, Height;
    public int WidthMM, HeightMM;
}

internal static unsafe partial class XRandR
{
    [LibraryImport("libXrandr.so.2")]
    private static partial int XRRQueryExtension(nint display, out int eventBase, out int errorBase);

    [LibraryImport("libXrandr.so.2")]
    private static partial nint XRRGetScreenInfo(nint display, nint drawable);

    [LibraryImport("libXrandr.so.2")]
    private static partial void XRRFreeScreenConfigInfo(nint config);

    [LibraryImport("libXrandr.so.2")]
    private static partial short XRRConfigCurrentRate(nint config);

    /// <summary>The mask of RRScreenChangeNotifyMask, for XRRSelectInput.</summary>
    private const int ScreenChangeMask = 1;

    [LibraryImport("libXrandr.so.2")]
    private static partial void XRRSelectInput(nint display, nint window, int mask);

    private static readonly bool Loaded = NativeProbe.HasExports("libXrandr.so.2",
        nameof(XRRQueryExtension), nameof(XRRGetScreenInfo), nameof(XRRFreeScreenConfigInfo),
        nameof(XRRConfigCurrentRate), nameof(XRRSelectInput));

    internal static int RefreshRate(nint display, nint root)
    {
        if (!Loaded || XRRQueryExtension(display, out _, out _) == 0) return 0;
        nint config = XRRGetScreenInfo(display, root);
        if (config == 0) return 0;
        short rate = XRRConfigCurrentRate(config);
        XRRFreeScreenConfigInfo(config);
        return rate > 1 ? rate : 0;
    }

    /// <summary>Selects screen change events and returns their type, or zero without RandR.</summary>
    internal static int Watch(nint display, nint window)
    {
        if (!Loaded || XRRQueryExtension(display, out int eventBase, out _) == 0) return 0;
        XRRSelectInput(display, window, ScreenChangeMask);
        return eventBase;
    }
}
