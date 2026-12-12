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

    private static bool _missing;

    /// <summary>The cursor a theme names, as "left_ptr" or "xterm" do: 0 when
    /// the library is missing, or the theme has no such cursor.</summary>
    internal static nint Load(nint display, string name)
    {
        if (_missing)
        {
            return 0;
        }
        try
        {
            return XcursorLibraryLoadCursor(display, name);
        }
        catch (DllNotFoundException)
        {
            _missing = true;
            return 0;
        }
    }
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
    private const int ScreenChangeMask = 1 << 16;

    [LibraryImport("libXrandr.so.2")]
    private static partial int XRRSelectInput(nint display, nint window, int mask);

    private static bool _missing;

    /// <summary>How many times a second the screen refreshes, or 0 when
    /// unknown: where there is no RandR, or its library.</summary>
    internal static int RefreshRate(nint display, nint root)
    {
        if (_missing)
        {
            return 0;
        }
        try
        {
            nint config = XRRGetScreenInfo(display, root);
            if (config == 0)
            {
                return 0;
            }
            short rate = XRRConfigCurrentRate(config);
            XRRFreeScreenConfigInfo(config);
            return rate > 1 ? rate : 0;
        }
        catch (DllNotFoundException)
        {
            _missing = true;
            return 0;
        }
    }

    /// <summary>Asks for an event as the screen changes size or refresh rate,
    /// which AppHandler.DisplaysChanged handles. Returns the type of RandR's
    /// events, or 0 where there is none.</summary>
    internal static int Watch(nint display, nint window)
    {
        if (_missing)
        {
            return 0;
        }
        try
        {
            return XRRQueryExtension(display, out int eventBase, out _) != 0 && XRRSelectInput(display, window, ScreenChangeMask) != 0
                ? eventBase
                : 0;
        }
        catch (DllNotFoundException)
        {
            _missing = true;
            return 0;
        }
    }
}
