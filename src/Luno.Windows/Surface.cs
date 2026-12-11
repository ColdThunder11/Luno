// Ported from MyGo (MIT), internal/windows/surface.go. The surface of a
// window that shows content Luno draws itself is a child window filling its
// client area. A GPU renderer presents into it with a swap chain, or the
// backend copies frames drawn in memory onto it with GDI.

using System;
using Luno.Core;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

/// <summary>The surface of a window. Unless a method says otherwise it runs on
/// the main thread.</summary>
internal sealed unsafe class Surface : ISurface
{
    /// <summary>The surface's timer that shows a window still cloaked when no
    /// frame showed in it.</summary>
    private const nuint TimerUncloak = 3;
    private const uint UncloakAfterMs = 1000;

    private readonly Window _window;
    private readonly SurfaceEvent _event = new();

    // painting tells that a frame is being drawn in WM_PAINT, whose DC
    // PresentPixels uses.
    private bool _painting;
    private nint _paintDC;
    // now tells that a frame draws at once: one a resize draws.
    private bool _now;
    // pixels tells that the frames are drawn in memory and copied onto the
    // window's own pixels with GDI, rather than presented by a swap chain.
    private bool _pixels;
    private bool _gdiFailed;
    // drawn tells that the content's first frame reached the surface, and
    // cloaked that DWM keeps the window out of sight until a frame shows in
    // it. hiddenFrame tells that the first frame of a window hidden, which no
    // WM_PAINT asks for, is posted.
    private bool _drawn, _cloaked, _hiddenFrame;
    // The last frame drawn in memory while the window was hidden, to paint
    // into the window as it shows.
    private HeldFrame? _hiddenPix;

    private Color _bg;
    private nint _bgBrush;

    private sealed class HeldFrame
    {
        public byte[] Pixels = [];
        public int Stride, Width, Height;
    }

    internal Surface(Window window)
    {
        _window = window;
        fixed (char* name = WindowsBackend.SurfaceClass)
        {
            Hwnd = Win32.CreateWindow(0, name, null, Style.Child | Style.Visible | Style.ClipSiblings, 0, 0, 0, 0, window.Hwnd);
        }
        if (Hwnd == 0)
        {
            throw new InvalidOperationException("luno: cannot create the window's surface");
        }
        window.Backend.Surfaces.Add(Hwnd, this);
        Cloak();
        Fit();
    }

    internal nint Hwnd { get; }

    /// <summary>Tells that the content's first frame reached the surface.</summary>
    internal bool Drawn => _drawn;

    /// <summary>Tells that DWM keeps the window out of sight until a frame
    /// shows in it.</summary>
    internal bool Cloaked => _cloaked;

    /// <summary>The brush of the content's background, for the window to show
    /// where the surface does not cover it; 0 while the background lets the
    /// window's own pixels through.</summary>
    internal nint BackgroundBrush => _bgBrush;

    /// <summary>Tells that the content's first frame reached the surface.</summary>
    public void MarkPresented() => _drawn = true;

    /// <summary>Makes the surface fill the client area of its window.</summary>
    internal void Fit()
    {
        RECT r = Win32.ClientRect(_window.Hwnd);
        Win32.SetWindowPos(Hwnd, 0, 0, 0, r.Width, r.Height, Swp.NoZOrder | Swp.NoActivate);
    }


    public SurfaceNative Native
    {
        get
        {
            // A GPU renderer draws from now on: the frames drawn in memory let go of the window.
            _pixels = false;
            _hiddenPix = null;
            return new SurfaceNative { Hwnd = Hwnd, Composed = false };
        }
    }

    public SurfaceSize Size()
    {
        RECT r = Win32.ClientRect(Hwnd);
        int dpi = Dpi.Of(_window.Hwnd);
        return new SurfaceSize(Dpi.ToDipF(r.Right, dpi), Dpi.ToDipF(r.Bottom, dpi), dpi / 96.0);
    }

    /// <summary>Asks for a frame: Windows sends a WM_PAINT, at the display's
    /// next refresh at the soonest.</summary>
    public void RequestFrame()
    {
        Win32.InvalidateRect(Hwnd, null, 0);
        if (!_hiddenFrame && Unpainted())
        {
            _hiddenFrame = true;
            _window.Backend.Post(DrawHidden);
        }
    }

    /// <summary>Tells whether no WM_PAINT draws the window's next frame: a
    /// window minimized gets none, nor does one hidden before its first frame.</summary>
    private bool Unpainted() => _window.IsMinimized || (!_drawn && !_window.IsVisible);

    /// <summary>Draws a frame no WM_PAINT asks for. The content's first frame
    /// in a window hidden makes it ready to show; a frame in a window
    /// minimized builds the content as it hides.</summary>
    private void DrawHidden()
    {
        _hiddenFrame = false;
        if (!_window.Closed && Unpainted())
        {
            Send(SurfaceEventKind.Frame);
        }
    }

    public double RefreshRate()
    {
        // 0 for the hardware's default rate, which is unknown.
        uint hertz = Win32.RefreshRate(Win32.MonitorFromWindow(_window.Hwnd, MonitorDefault.ToNearest));
        return hertz > 1 ? hertz : 0;
    }

    /// <summary>Copies a frame drawn in memory onto the window: pixels are
    /// BGRA, stride bytes to a line, width by height pixels of them.</summary>
    public void PresentPixels(ReadOnlySpan<byte> pixels, int stride, int width, int height)
    {
        if (pixels.Length < stride * height || width == 0 || height == 0)
        {
            return;
        }
        _pixels = true;
        _drawn = true;
        if (!_window.IsVisible)
        {
            // GDI draws nothing in a hidden window: the frame is painted as it shows (ShowDrawn).
            var frame = _hiddenPix ??= new HeldFrame();
            frame.Pixels = pixels.ToArray();
            frame.Stride = stride;
            frame.Width = width;
            frame.Height = height;
            return;
        }
        _hiddenPix = null;
        nint dc = _paintDC;
        if (dc == 0)
        {
            dc = Win32.GetDC(Hwnd);
            SetDIBits(dc, pixels, stride, width, height);
            Win32.ReleaseDC(Hwnd, dc);
        }
        else
        {
            SetDIBits(dc, pixels, stride, width, height);
        }
    }

    /// <summary>Copies a frame drawn in memory into the surface's DC.</summary>
    private void SetDIBits(nint dc, ReadOnlySpan<byte> pixels, int stride, int width, int height)
    {
        var header = new BITMAPINFOHEADER
        {
            Width = stride / 4,
            Height = -height, // negative: the first line is the top one
            Planes = 1,
            BitCount = 32,
            Size = (uint)sizeof(BITMAPINFOHEADER),
        };
        fixed (byte* p = pixels)
        {
            int lines = Win32.SetDIBitsToDevice(dc, 0, 0, (uint)width, (uint)height, 0, 0, 0, (uint)height, p, &header, 0);
            if (lines == 0 && !_gdiFailed)
            {
                _gdiFailed = true;
                Console.Error.WriteLine($"luno: native UI shows nothing: SetDIBitsToDevice drew no lines of a {width}x{height} frame");
            }
        }
    }

    /// <summary>Keeps a brush of the content's background, for the window to
    /// show where it grew before the surface's frame of its new size shows.</summary>
    internal void SetBackground(Color c)
    {
        if (c == _bg)
        {
            return;
        }
        _bg = c;
        if (_bgBrush != 0)
        {
            Win32.DeleteObject(_bgBrush);
            _bgBrush = 0;
        }
        if (c.A == 255)
        {
            _bgBrush = Win32.CreateSolidBrush(c.R | (uint)c.G << 8 | (uint)c.B << 16);
            FillUnder();
        }
    }

    /// <summary>Paints the part of the window's client area that the surface
    /// does not cover yet, as the window has just grown, with the content's
    /// background: until the surface presents a frame of the new size, DWM
    /// would show what the window's pixels hold there, black.</summary>
    internal void FillUncovered()
    {
        if (_bgBrush == 0)
        {
            return;
        }
        RECT client = Win32.ClientRect(_window.Hwnd);
        RECT surface = Win32.ClientRect(Hwnd); // the surface is at the client area's origin
        if (surface.Right >= client.Right && surface.Bottom >= client.Bottom)
        {
            return; // the window did not grow
        }
        nint dc = Win32.GetDC(_window.Hwnd);
        if (dc == 0)
        {
            return;
        }
        Win32.ExcludeClipRect(dc, 0, 0, surface.Right, surface.Bottom);
        Win32.FillRect(dc, &client, _bgBrush);
        Win32.ReleaseDC(_window.Hwnd, dc);
        Win32.GdiFlush();
    }

    /// <summary>Paints the window's whole client area with the content's
    /// background, under the surface too: for a refresh after the window
    /// shrinks, DWM shows the window at its last size around the smaller
    /// surface, and there what the window's pixels hold where the surface
    /// was, which nothing painted, showed black.</summary>
    internal void FillUnder()
    {
        if (_bgBrush == 0 || _pixels)
        {
            return;
        }
        RECT client = Win32.ClientRect(_window.Hwnd);
        nint dc = Win32.GetDCEx(_window.Hwnd, 0, 0x2); // DCX_CACHE: no clipping of the child windows
        if (dc == 0)
        {
            return;
        }
        Win32.FillRect(dc, &client, _bgBrush);
        Win32.ReleaseDC(_window.Hwnd, dc);
        Win32.GdiFlush();
    }

    // The window of native UI is cloaked, which keeps it out of sight though
    // it is visible to Windows, from its creation until a frame of its
    // content shows in it: shown before, it would show white for as long as
    // the GPU renderer takes to start and the first frame to draw. Windows
    // sends a cloaked window WM_PAINT as any visible one, whose frame then
    // shows it (Reveal). Should no frame show in a window shown, it shows
    // once TimerUncloak fires.

    /// <summary>Keeps the window out of sight until Uncloak.</summary>
    private void Cloak()
    {
        int on = 1;
        _cloaked = Win32.DwmSetWindowAttribute(_window.Hwnd, Dwm.AttributeCloak, &on, 4) == 0;
    }

    /// <summary>Shows the window, as Windows shows it.</summary>
    private void Uncloak()
    {
        if (!_cloaked)
        {
            return;
        }
        int off = 0;
        if (Win32.DwmSetWindowAttribute(_window.Hwnd, Dwm.AttributeCloak, &off, 4) >= 0)
        {
            _cloaked = false;
            Win32.KillTimer(Hwnd, TimerUncloak);
        }
    }

    /// <summary>Tells that Windows is about to show the window: while it is
    /// cloaked, the timer that shows it should no frame show in it starts.</summary>
    internal void Showing()
    {
        if (_cloaked)
        {
            Win32.SetTimer(Hwnd, TimerUncloak, UncloakAfterMs, null);
        }
    }

    /// <summary>Shows the window, cloaked until a frame of the content showed
    /// in it: after the WM_PAINT that drew one.</summary>
    private void Reveal()
    {
        FillUnder();
        Win32.GdiFlush();
        Uncloak();
    }

    /// <summary>Readies the window, cloaked and hidden though its first frame
    /// was drawn, to show that frame as Windows shows it, and returns what to
    /// run once it is shown. A frame in the swap chain shows as the window
    /// does. A frame drawn in memory went nowhere, as GDI draws nothing in a
    /// hidden window: the window stays cloaked as it shows, and the frame is
    /// painted into it.</summary>
    internal Action ShowDrawn()
    {
        if (!_pixels)
        {
            Uncloak();
            return FillUnder;
        }
        return () =>
        {
            HeldFrame? frame = _hiddenPix;
            // A frame drew into the window as it showed, or WM_PAINT draws
            // one: both reveal it.
            if (frame == null)
            {
                return;
            }
            _hiddenPix = null;
            nint dc = Win32.GetDC(Hwnd);
            if (dc == 0)
            {
                return;
            }
            SetDIBits(dc, frame.Pixels, frame.Stride, frame.Width, frame.Height);
            Win32.ReleaseDC(Hwnd, dc);
            Win32.GdiFlush();
            Uncloak();
        };
    }

    /// <summary>Draws a frame at once, in WM_PAINT.</summary>
    private void DrawNow()
    {
        bool now = _now;
        _now = true;
        Win32.RedrawWindow(Hwnd, null, 0, Redraw.Invalidate | Redraw.UpdateNow);
        _now = now;
    }

    /// <summary>Hands an event to the content. The event object is reused: it
    /// is valid only during the call.</summary>
    internal bool Send(SurfaceEventKind kind, bool paced = false)
    {
        if (_window.Closed)
        {
            return false;
        }
        _event.Reset();
        _event.Kind = kind;
        _event.Paced = paced;
        return _window.Handler.SurfaceEvent(_event);
    }

    /// <summary>Handles a message of the surface's window; false lets the
    /// default procedure run.</summary>
    internal bool Message(uint message, nuint wParam, nint lParam, out nint result)
    {
        switch (message)
        {
            case Msg.Paint:
                {
                    // A WM_PAINT within one, as of a modal loop, paints with a PAINTSTRUCT of its own.
                    PAINTSTRUCT paint = default;
                    bool nested = _painting;
                    _painting = true;
                    _paintDC = Win32.BeginPaint(Hwnd, &paint);
                    // Frames that follow each other as the content asks for
                    // them may wait until the display's next refresh (Paced).
                    Send(SurfaceEventKind.Frame, paced: !_now);
                    _paintDC = 0;
                    Win32.EndPaint(Hwnd, &paint);
                    _painting = nested;
                    if (_cloaked && _drawn)
                    {
                        Reveal();
                    }
                    result = 0;
                    return true;
                }
            case Msg.EraseBkgnd:
                // The surface paints itself whole: erasing would flash.
                result = 1;
                return true;
            case Msg.Size:
                Send(SurfaceEventKind.Resize);
                // Draw at once, so the content follows the window while it is resized.
                DrawNow();
                result = 0;
                return true;
            case Msg.Timer:
                if (wParam == TimerUncloak)
                {
                    Win32.KillTimer(Hwnd, TimerUncloak);
                    Uncloak();
                    result = 0;
                    return true;
                }
                break;
            case Msg.SetFocus:
                Send(SurfaceEventKind.Focus);
                result = 0;
                return true;
            case Msg.KillFocus:
                Send(SurfaceEventKind.Blur);
                result = 0;
                return true;
        }
        result = 0;
        return false;
    }

    /// <summary>Releases the GDI background brush if created. The child HWND
    /// itself is destroyed by Windows with its parent window.</summary>
    public void Dispose()
    {
        if (_bgBrush != 0)
        {
            Win32.DeleteObject(_bgBrush);
            _bgBrush = 0;
        }
    }
}
