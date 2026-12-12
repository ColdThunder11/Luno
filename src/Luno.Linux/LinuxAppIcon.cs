// The app's icon as the task bar and the window list show it: every window of
// the app carries _NET_WM_ICON. X11 has no standard for a badge or a progress
// on a window's button, so none shows. A window asks for the user's attention
// with _NET_WM_STATE_DEMANDS_ATTENTION, which the window manager shows as its
// button flashing, as the task bar does on Windows.

using System;
using System.Collections.Generic;
using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>The app's icon on its windows, and their requests for attention.</summary>
internal sealed unsafe class LinuxAppIcon : IAppIcon
{
    private readonly LinuxBackend _backend;
    private byte[] _argb = [];
    private int _width, _height;

    internal LinuxAppIcon(LinuxBackend backend)
    {
        _backend = backend;
    }

    /// <summary>Whether an icon was set: windows made after it are given it as they are made.</summary>
    internal bool HasIcon => _width > 0;

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height)
    {
        if (rgbaPixels.IsEmpty || width <= 0 || height <= 0 || rgbaPixels.Length < width * height * 4)
        {
            // The default: what the desktop makes of the app without an icon of its own.
            _argb = [];
            _width = _height = 0;
            foreach (LinuxWindow window in _backend.Windows())
            {
                Xlib.XDeleteProperty(_backend.Display, window.Handle, _backend.Atoms.NetWmIcon);
            }
            return;
        }
        // _NET_WM_ICON takes 0xAARRGGBB pixels, each color as much of itself as its alpha leaves.
        var argb = new byte[width * height * 4];
        for (int i = 0; i < argb.Length; i += 4)
        {
            byte a = rgbaPixels[i + 3];
            argb[i] = (byte)((rgbaPixels[i] * a + 127) / 255);
            argb[i + 1] = (byte)((rgbaPixels[i + 1] * a + 127) / 255);
            argb[i + 2] = (byte)((rgbaPixels[i + 2] * a + 127) / 255);
            argb[i + 3] = a;
        }
        (_argb, _width, _height) = (argb, width, height);
        foreach (LinuxWindow window in _backend.Windows())
        {
            window.SetIcon(argb, width, height);
        }
    }

    /// <summary>Gives a window the icon, as it is made.</summary>
    internal void ApplyTo(LinuxWindow window)
    {
        if (_width > 0)
        {
            window.SetIcon(_argb, _width, _height);
        }
    }

    /// <summary>Sets a short badge text on the window's button. X11 has no
    /// standard for one, so nothing shows.</summary>
    public void SetBadge(string? label)
    {
    }

    /// <summary>Displays a progress bar on the window's button. X11 has no
    /// standard for one, so nothing shows.</summary>
    public void SetProgress(AppIconProgressState state, double value = 0.0)
    {
    }

    public void RequestAttention(AttentionKind kind = AttentionKind.Informational)
    {
        foreach (LinuxWindow window in _backend.Windows())
        {
            window.DemandAttention(true);
        }
    }

    public void CancelAttention()
    {
        foreach (LinuxWindow window in _backend.Windows())
        {
            window.DemandAttention(false);
        }
    }
}
