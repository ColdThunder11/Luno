// Ported from MyGo (MIT), internal/windows/win32.go: conversions between
// DIPs, the unit of the public API, and pixels.

using Luno.Windows.Interop;

namespace Luno.Windows;

/// <summary>Dots per inch of windows and displays, and the conversions that
/// go with them.</summary>
internal static unsafe class Dpi
{
    /// <summary>The DPI of a window's display, else the system's: 96 when
    /// neither tells.</summary>
    public static int Of(nint hwnd)
    {
        if (hwnd != 0)
        {
            uint window = Win32.GetDpiForWindow(hwnd);
            if (window != 0)
            {
                return (int)window;
            }
        }
        uint system = Win32.GetDpiForSystem();
        return system != 0 ? (int)system : 96;
    }

    /// <summary>The DPI of a display, which the process must be aware of DPI
    /// for; else Of(0).</summary>
    public static int OfMonitor(nint monitor)
    {
        if (monitor != 0)
        {
            uint x, y;
            if (Win32.GetDpiForMonitor(monitor, MonitorDpi.Effective, &x, &y) == 0 && x != 0)
            {
                return (int)x;
            }
        }
        return Of(0);
    }

    /// <summary>v DIPs in pixels at dpi, rounded to the nearest.</summary>
    public static int ToPx(int v, int dpi) => (v * dpi + 48) / 96;

    /// <summary>v pixels in DIPs at dpi, rounded to the nearest.</summary>
    public static int ToDip(int v, int dpi) => (v * 96 + dpi / 2) / dpi;

    /// <summary>v pixels in DIPs at dpi.</summary>
    public static double ToDipF(int v, int dpi) => (double)v * 96 / dpi;
}
