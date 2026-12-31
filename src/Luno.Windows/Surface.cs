// The surface of a window that shows content Luno draws itself is a child
// window filling its client area. A GPU renderer presents into it with a swap
// chain, or the backend copies frames drawn in memory onto it with GDI.

using System;
using System.Diagnostics;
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
    private const nuint TimerFrame = 4;
    private const uint UncloakAfterMs = 1000;

    private readonly Window _window;
    private readonly SurfaceEvent _event = new();
    private long _lastFrameTicks;
    private long _refreshRateCheckedTicks;
    private double _cachedRefreshHz = 60.0;
    private bool _frameTimerActive;
    private bool _vsyncPending;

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

    // Mouse tracking & capture state.
    private bool _trackingLeave;
    private uint _buttonsHeld;
    private long _lastClickMs;
    private double _lastClickX, _lastClickY;
    private int _lastClickButton = -1;
    private int _clickCount;

    // Keyboard, IME & cursor state.
    private char _highSurrogate;
    private bool _imeActive;
    private Rect _imeCaret;
    private uint _openCandidates;
    private Cursor _cursor = Cursor.Default;
    private nint _hCursor;
    private Win32UiaBridge? _uia;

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
        // Disable IME until a text input focuses (SetTextInput).
        Win32.ImmAssociateContextEx(Hwnd, 0, 0);
        _hCursor = Win32.LoadCursorW(0, Resource.CursorArrow);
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

    public bool BeginFileDrag(IReadOnlyList<string> paths) => Win32FileDrag.BeginFileDrag(paths);

    public void SetAccessibility(IAccessibilityTree? tree)
    {
        if (tree is null)
        {
            _uia?.SetTree(null);
            return;
        }
        _uia ??= new Win32UiaBridge(Hwnd, () => Dpi.Of(_window.Hwnd));
        _uia.SetTree(tree);
    }

    public void SetTextInput(in TextInputState state)
    {
        bool enable = state.Active && !state.Secure;
        if (enable != _imeActive)
        {
            _imeActive = enable;
            if (enable)
            {
                Win32.ImmAssociateContextEx(Hwnd, 0, ImeConst.IaceDefault);
            }
            else
            {
                nint himc = Win32.ImmGetContext(Hwnd);
                if (himc != 0)
                {
                    Win32.ImmNotifyIME(himc, ImeConst.NiCompositionStr, ImeConst.CpsComplete, 0);
                    Win32.ImmReleaseContext(Hwnd, himc);
                }
                Win32.ImmAssociateContextEx(Hwnd, 0, 0);
                _openCandidates = 0;
            }
        }
        _imeCaret = state.Caret;
        if (enable)
        {
            PlaceIme();
        }
    }

    public void SetCursor(Cursor cursor)
    {
        if (_cursor == cursor) return;
        _cursor = cursor;
        int res = cursor switch
        {
            Cursor.Pointer => Resource.CursorHand,
            Cursor.Text or Cursor.VerticalText => Resource.CursorIBeam,
            Cursor.Wait => Resource.CursorWait,
            Cursor.Progress => Resource.CursorAppStarting,
            Cursor.Crosshair => Resource.CursorCross,
            Cursor.ResizeEW or Cursor.ResizeE or Cursor.ResizeW or Cursor.ResizeColumn => Resource.CursorSizeWe,
            Cursor.ResizeNS or Cursor.ResizeN or Cursor.ResizeS or Cursor.ResizeRow => Resource.CursorSizeNs,
            Cursor.ResizeNWSE => Resource.CursorSizeNwse,
            Cursor.ResizeNESW => Resource.CursorSizeNesw,
            Cursor.Move or Cursor.AllScroll => Resource.CursorSizeAll,
            Cursor.NotAllowed or Cursor.NoDrop => Resource.CursorNo,
            Cursor.Help => Resource.CursorHelp,
            _ => Resource.CursorArrow,
        };
        _hCursor = cursor == Cursor.None ? 0 : Win32.LoadCursorW(0, res);
        Win32.SetCursor(_hCursor);
    }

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

    /// <summary>Asks for a frame: Windows sends a WM_PAINT, paced to the
    /// display's refresh rate so rapid requests (e.g. animations with zero-damage
    /// frames or high-rate input) coalesce instead of spinning WM_PAINT.</summary>
    public void RequestFrame()
    {
        if (Unpainted())
        {
            Win32.InvalidateRect(Hwnd, null, 0);
            if (!_hiddenFrame)
            {
                _hiddenFrame = true;
                _window.Backend.Post(DrawHidden);
            }
            return;
        }
        if (_frameTimerActive || _vsyncPending)
        {
            return;
        }
        if (_lastFrameTicks != 0)
        {
            uint delayMs = ComputeFrameDelayMs(GetCachedRefreshHz(), Stopwatch.GetElapsedTime(_lastFrameTicks).TotalSeconds);
            if (delayMs > 0)
            {
                if (_window.Backend.RequestVSync(this))
                {
                    _vsyncPending = true;
                    return;
                }
                _frameTimerActive = true;
                Win32.SetTimer(Hwnd, TimerFrame, delayMs, null);
                return;
            }
        }
        Win32.InvalidateRect(Hwnd, null, 0);
    }

    internal void OnVSyncSignal(bool dwmAvailable)
    {
        if (!_vsyncPending)
        {
            return;
        }
        _vsyncPending = false;
        if (_window.Closed)
        {
            return;
        }
        if (!dwmAvailable && _lastFrameTicks != 0)
        {
            uint delayMs = ComputeFrameDelayMs(GetCachedRefreshHz(), Stopwatch.GetElapsedTime(_lastFrameTicks).TotalSeconds);
            if (delayMs > 0)
            {
                _frameTimerActive = true;
                Win32.SetTimer(Hwnd, TimerFrame, delayMs, null);
                return;
            }
        }
        Win32.InvalidateRect(Hwnd, null, 0);
    }

    private double GetCachedRefreshHz()
    {
        long now = Stopwatch.GetTimestamp();
        if (_refreshRateCheckedTicks == 0 || Stopwatch.GetElapsedTime(_refreshRateCheckedTicks, now).TotalSeconds >= 2.0)
        {
            _refreshRateCheckedTicks = now;
            double hz = RefreshRate();
            _cachedRefreshHz = hz >= 30.0 && hz <= 360.0 ? hz : 60.0;
        }
        return _cachedRefreshHz;
    }

    internal static uint ComputeFrameDelayMs(double refreshHz, double elapsedSeconds)
    {
        double hz = refreshHz >= 30.0 && refreshHz <= 360.0 ? refreshHz : 60.0;
        double remaining = 1.0 / hz - elapsedSeconds;
        if (remaining <= 0.0005)
        {
            return 0;
        }
        return (uint)Math.Clamp((int)Math.Ceiling(remaining * 1000.0), 1, 100);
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
            case Win32UiaBridge.WmGetObject:
                if (_uia is not null && (int)lParam == Win32UiaBridge.UiaRootObjectId)
                {
                    result = _uia.HandleWmGetObject(wParam, lParam);
                    if (result != 0) return true;
                }
                break;
            case Msg.Paint:
                {
                    if (_vsyncPending)
                    {
                        _vsyncPending = false;
                        _window.Backend.CancelVSync(this);
                    }
                    if (_frameTimerActive)
                    {
                        _frameTimerActive = false;
                        Win32.KillTimer(Hwnd, TimerFrame);
                    }
                    _lastFrameTicks = Stopwatch.GetTimestamp();
                    // A WM_PAINT within one, as of a modal loop, paints with a PAINTSTRUCT of its own.
                    PAINTSTRUCT paint = default;
                    bool nested = _painting;
                    nint prevPaintDC = _paintDC;
                    _painting = true;
                    _paintDC = Win32.BeginPaint(Hwnd, &paint);
                    try
                    {
                        // Frames that follow each other as the content asks for
                        // them may wait until the display's next refresh (Paced).
                        Send(SurfaceEventKind.Frame, paced: !_now);
                    }
                    finally
                    {
                        _paintDC = prevPaintDC;
                        Win32.EndPaint(Hwnd, &paint);
                        _painting = nested;
                    }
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
            case Msg.NcHitTest:
                if (_window.IsFrameless && _window.IsResizable && !_window.IsMaximized &&
                    _window.HitTestFramelessBorder(lParam) != Ht.Client)
                {
                    result = Ht.Transparent;
                    return true;
                }
                break;
            case Msg.Size:
                Send(SurfaceEventKind.Resize);
                // Draw at once, so the content follows the window while it is resized.
                DrawNow();
                result = 0;
                return true;
            case Msg.Timer:
                if (wParam == TimerFrame)
                {
                    _frameTimerActive = false;
                    Win32.KillTimer(Hwnd, TimerFrame);
                    Win32.InvalidateRect(Hwnd, null, 0);
                    result = 0;
                    return true;
                }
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
            case Msg.MouseMove:
                HandleMouseMove(lParam);
                result = 0;
                return true;
            case Msg.MouseLeave:
                _trackingLeave = false;
                Send(SurfaceEventKind.PointerLeave);
                result = 0;
                return true;
            case Msg.LButtonDown:
                HandleButtonDown(0, lParam);
                result = 0;
                return true;
            case Msg.LButtonUp:
                HandleButtonUp(0, lParam);
                result = 0;
                return true;
            case Msg.RButtonDown:
                HandleButtonDown(1, lParam);
                result = 0;
                return true;
            case Msg.RButtonUp:
                HandleButtonUp(1, lParam);
                result = 0;
                return true;
            case Msg.MButtonDown:
                HandleButtonDown(2, lParam);
                result = 0;
                return true;
            case Msg.MButtonUp:
                HandleButtonUp(2, lParam);
                result = 0;
                return true;
            case Msg.CaptureChanged:
                if (_buttonsHeld != 0)
                {
                    _buttonsHeld = 0;
                    Send(SurfaceEventKind.PointerCancel);
                }
                result = 0;
                return true;
            case Msg.MouseWheel:
                HandleMouseWheel(wParam, lParam, horizontal: false);
                result = 0;
                return true;
            case Msg.MouseHWheel:
                HandleMouseWheel(wParam, lParam, horizontal: true);
                result = 0;
                return true;
            case Msg.SetCursor:
                if ((short)(lParam & 0xFFFF) == ImeConst.HtClient)
                {
                    Win32.SetCursor(_hCursor);
                    result = 1;
                    return true;
                }
                break;
            case Msg.KeyDown:
            case Msg.SysKeyDown:
                {
                    bool taken = HandleKey(SurfaceEventKind.KeyPressed, wParam, lParam);
                    result = 0;
                    // Keep Alt+F4 / Alt+Space working when content does not consume SysKeyDown.
                    return message == Msg.KeyDown || taken;
                }
            case Msg.KeyUp:
            case Msg.SysKeyUp:
                {
                    bool taken = HandleKey(SurfaceEventKind.KeyReleased, wParam, lParam);
                    result = 0;
                    return message == Msg.KeyUp || taken;
                }
            case Msg.Char:
                HandleChar((char)(wParam & 0xFFFF));
                result = 0;
                return true;
            case Msg.ImeSetContext:
                // Hide the OS floating composition window so our inline composition draws cleanly.
                result = Win32.DefWindowProcW(Hwnd, message, wParam, lParam & ~unchecked((nint)ImeConst.IscShowUiCompositionWindow));
                return true;
            case Msg.ImeStartComposition:
                PlaceIme();
                result = 0;
                return true;
            case Msg.ImeComposition:
                HandleImeComposition(lParam);
                result = 0;
                return true;
            case Msg.ImeEndComposition:
                _openCandidates = 0;
                SendComposition(string.Empty, 0);
                result = 0;
                return true;
            case Msg.ImeChar:
                result = 0;
                return true;
            case Msg.ImeNotify:
                if (wParam == ImeConst.ImnOpenCandidate && _imeActive)
                {
                    _openCandidates |= (uint)lParam;
                    PlaceIme();
                }
                else if (wParam == ImeConst.ImnCloseCandidate)
                {
                    _openCandidates &= ~(uint)lParam;
                }
                break;
            case Msg.ImeRequest:
                if (wParam == ImeConst.ImrQueryCharPosition && HandleImeQueryCharPosition(lParam))
                {
                    result = 1;
                    return true;
                }
                break;
        }
        result = 0;
        return false;
    }

    private bool HandleKey(SurfaceEventKind kind, nuint wParam, nint lParam)
    {
        Modifiers mods = ReadModifiers();
        uint vk = (uint)(wParam & 0xFFFF);
        if (KeyMap.IsModifierVk(vk))
        {
            if (!_window.Closed)
            {
                _event.Reset();
                _event.Kind = SurfaceEventKind.ModifiersChanged;
                _event.Mods = mods;
                _window.Handler.SurfaceEvent(_event);
            }
            return false;
        }

        (Key key, Key physical) = KeyMap.Translate(wParam, lParam);
        if (key == Key.Unknown && physical == Key.Unknown)
        {
            return false;
        }
        if (_window.Closed) return false;
        _event.Reset();
        _event.Kind = kind;
        _event.Key = key;
        _event.PhysicalKey = physical;
        _event.Mods = mods;
        _event.Repeat = kind == SurfaceEventKind.KeyPressed && (lParam & (1 << 30)) != 0;
        return _window.Handler.SurfaceEvent(_event);
    }

    private void HandleChar(char c)
    {
        if (char.IsHighSurrogate(c))
        {
            _highSurrogate = c;
            return;
        }
        if (char.IsLowSurrogate(c))
        {
            if (_highSurrogate != 0)
            {
                string pair = new([_highSurrogate, c]);
                _highSurrogate = '\0';
                SendTextInput(pair);
            }
            return;
        }
        _highSurrogate = '\0';
        if (c < 0x20 || c == 0x7F)
        {
            return; // control keys are delivered as KeyPressed
        }
        SendTextInput(c.ToString());
    }

    private void HandleImeComposition(nint lParam)
    {
        nint himc = Win32.ImmGetContext(Hwnd);
        if (himc == 0) return;
        try
        {
            uint flags = (uint)lParam;
            if ((flags & ImeConst.GcsResultStr) != 0)
            {
                string committed = ReadImeString(himc, ImeConst.GcsResultStr);
                if (committed.Length > 0)
                {
                    SendTextInput(committed);
                }
            }
            const uint preeditMask = ImeConst.GcsCompStr | ImeConst.GcsCursorPos;
            if ((flags & preeditMask) != 0)
            {
                string comp = ReadImeString(himc, ImeConst.GcsCompStr);
                int rawCursor = Win32.ImmGetCompositionStringW(himc, ImeConst.GcsCursorPos, null, 0);
                int caret = Math.Clamp(rawCursor, 0, comp.Length);
                SendComposition(comp, caret);
            }
            else if ((flags & ImeConst.GcsResultStr) == 0)
            {
                string comp = ReadImeString(himc, ImeConst.GcsCompStr);
                if (comp.Length == 0)
                {
                    SendComposition(string.Empty, 0);
                }
            }
        }
        finally
        {
            Win32.ImmReleaseContext(Hwnd, himc);
        }
        PlaceIme();
    }

    private static string ReadImeString(nint himc, uint index)
    {
        int bytes = Win32.ImmGetCompositionStringW(himc, index, null, 0);
        if (bytes <= 0) return string.Empty;
        int chars = bytes / 2;
        char[] buf = new char[chars];
        fixed (char* p = buf)
        {
            Win32.ImmGetCompositionStringW(himc, index, p, (uint)bytes);
        }
        return new string(buf);
    }

    private void PlaceIme()
    {
        nint himc = Win32.ImmGetContext(Hwnd);
        if (himc == 0) return;
        try
        {
            int dpi = Dpi.Of(_window.Hwnd);
            int x = Dpi.ToPx((int)MathF.Round(_imeCaret.X), dpi);
            int y = Dpi.ToPx((int)MathF.Round(_imeCaret.Y), dpi);
            int h = Math.Max(1, Dpi.ToPx((int)MathF.Round(_imeCaret.H), dpi));

            var cf = new COMPOSITIONFORM
            {
                Style = ImeConst.CfsPoint,
                CurrentPos = new POINT { X = x, Y = y },
            };
            Win32.ImmSetCompositionWindow(himc, &cf);

            var cand = new CANDIDATEFORM
            {
                Style = ImeConst.CfsExclude,
                CurrentPos = new POINT { X = x, Y = y + h },
                Area = new RECT(x, y, x + 1, y + h),
            };
            uint mask = (_openCandidates & 0xFu) | 1u;
            for (uint idx = 0; mask != 0; idx++, mask >>= 1)
            {
                if ((mask & 1) != 0)
                {
                    cand.Index = idx;
                    Win32.ImmSetCandidateWindow(himc, &cand);
                }
            }
        }
        finally
        {
            Win32.ImmReleaseContext(Hwnd, himc);
        }
    }

    private bool HandleImeQueryCharPosition(nint lParam)
    {
        if (!_imeActive || lParam == 0) return false;
        var pos = (IMECHARPOSITION*)lParam;
        if (pos->Size < (uint)sizeof(IMECHARPOSITION)) return false;

        POINT origin = default;
        if (Win32.ClientToScreen(Hwnd, &origin) == 0) return false;
        RECT client = Win32.ClientRect(Hwnd);
        int dpi = Dpi.Of(_window.Hwnd);
        int x = Dpi.ToPx((int)MathF.Round(_imeCaret.X), dpi);
        int y = Dpi.ToPx((int)MathF.Round(_imeCaret.Y), dpi);
        int h = Math.Max(1, Dpi.ToPx((int)MathF.Round(_imeCaret.H), dpi));

        pos->Point = new POINT { X = origin.X + x, Y = origin.Y + y };
        pos->LineHeight = (uint)h;
        pos->Document = new RECT(origin.X + client.Left, origin.Y + client.Top, origin.X + client.Right, origin.Y + client.Bottom);
        return true;
    }

    private void SendTextInput(string text)
    {
        if (_window.Closed) return;
        _event.Reset();
        _event.Kind = SurfaceEventKind.TextInput;
        _event.Text = text;
        _window.Handler.SurfaceEvent(_event);
    }

    private void SendComposition(string text, int caret)
    {
        if (_window.Closed) return;
        _event.Reset();
        _event.Kind = SurfaceEventKind.TextComposition;
        _event.Text = text;
        _event.Caret = caret;
        _window.Handler.SurfaceEvent(_event);
    }

    private void HandleMouseMove(nint lParam)
    {
        if (!_trackingLeave)
        {
            TRACKMOUSEEVENT tme = new()
            {
                Size = (uint)sizeof(TRACKMOUSEEVENT),
                Flags = Tme.Leave,
                HwndTrack = Hwnd,
            };
            _trackingLeave = Win32.TrackMouseEvent(&tme) != 0;
        }
        (double x, double y) = ClientPointDip(lParam);
        SendPointer(SurfaceEventKind.PointerMove, x, y, button: 0, clicks: 0);
    }

    private void HandleButtonDown(int button, nint lParam)
    {
        Win32.SetFocus(Hwnd);
        if (_buttonsHeld == 0)
        {
            Win32.SetCapture(Hwnd);
        }
        _buttonsHeld |= 1u << button;

        (double x, double y) = ClientPointDip(lParam);
        long now = Environment.TickCount64;
        uint dblMs = Win32.GetDoubleClickTime();
        if (dblMs == 0) dblMs = 500;
        if (button == _lastClickButton
            && now - _lastClickMs <= dblMs
            && Math.Abs(x - _lastClickX) <= 4.0
            && Math.Abs(y - _lastClickY) <= 4.0)
        {
            _clickCount++;
        }
        else
        {
            _clickCount = 1;
        }
        _lastClickMs = now;
        _lastClickX = x;
        _lastClickY = y;
        _lastClickButton = button;

        SendPointer(SurfaceEventKind.PointerDown, x, y, button, _clickCount);
    }

    private void HandleButtonUp(int button, nint lParam)
    {
        _buttonsHeld &= ~(1u << button);
        if (_buttonsHeld == 0)
        {
            Win32.ReleaseCapture();
        }
        (double x, double y) = ClientPointDip(lParam);
        SendPointer(SurfaceEventKind.PointerUp, x, y, button, _clickCount);
    }

    private void HandleMouseWheel(nuint wParam, nint lParam, bool horizontal)
    {
        POINT pt = new()
        {
            X = (short)(lParam & 0xFFFF),
            Y = (short)((lParam >> 16) & 0xFFFF),
        };
        Win32.ScreenToClient(Hwnd, &pt);
        int dpi = Dpi.Of(_window.Hwnd);
        double x = Dpi.ToDipF(pt.X, dpi);
        double y = Dpi.ToDipF(pt.Y, dpi);
        short delta = (short)((wParam >> 16) & 0xFFFF);
        double step = -(delta / 120.0) * 48.0; // positive DY scrolls down

        if (_window.Closed) return;
        _event.Reset();
        _event.Kind = SurfaceEventKind.PointerScroll;
        _event.X = x;
        _event.Y = y;
        _event.DX = horizontal ? -step : 0.0;
        _event.DY = horizontal ? 0.0 : step;
        _event.Pointer = PointerKind.Mouse;
        _event.Mods = ReadModifiers();
        _window.Handler.SurfaceEvent(_event);
    }

    private void SendPointer(SurfaceEventKind kind, double x, double y, int button, int clicks)
    {
        if (_window.Closed) return;
        _event.Reset();
        _event.Kind = kind;
        _event.X = x;
        _event.Y = y;
        _event.Button = button;
        _event.Clicks = clicks;
        _event.Pointer = PointerKind.Mouse;
        _event.Mods = ReadModifiers();
        _window.Handler.SurfaceEvent(_event);
    }

    private (double X, double Y) ClientPointDip(nint lParam)
    {
        int px = (short)(lParam & 0xFFFF);
        int py = (short)((lParam >> 16) & 0xFFFF);
        int dpi = Dpi.Of(_window.Hwnd);
        return (Dpi.ToDipF(px, dpi), Dpi.ToDipF(py, dpi));
    }

    private static Modifiers ReadModifiers()
    {
        Modifiers m = Modifiers.None;
        if ((Win32.GetKeyState(Vk.Shift) & 0x8000) != 0) m |= Modifiers.Shift;
        if ((Win32.GetKeyState(Vk.Control) & 0x8000) != 0) m |= Modifiers.Ctrl;
        if ((Win32.GetKeyState(Vk.Menu) & 0x8000) != 0) m |= Modifiers.Alt;
        if (((Win32.GetKeyState(Vk.LWin) | Win32.GetKeyState(Vk.RWin)) & 0x8000) != 0) m |= Modifiers.Super;
        return m;
    }

    /// <summary>Releases the GDI background brush if created. The child HWND
    /// itself is destroyed by Windows with its parent window.</summary>
    public void Dispose()
    {
        if (_vsyncPending)
        {
            _vsyncPending = false;
            _window.Backend.CancelVSync(this);
        }
        if (_frameTimerActive)
        {
            _frameTimerActive = false;
            Win32.KillTimer(Hwnd, TimerFrame);
        }
        _uia?.Dispose();
        _uia = null;
        if (_bgBrush != 0)
        {
            Win32.DeleteObject(_bgBrush);
            _bgBrush = 0;
        }
    }
}
