// A window of the app.

using System;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

/// <summary>A top-level window. Unless a method says otherwise it runs on the
/// main thread.</summary>
internal sealed unsafe class Window : IWindow
{
    private readonly WindowsBackend _backend;
    private readonly WindowHandler _handler;
    private readonly WindowOptions _options;
    private Surface? _surface;

    // The rectangle being placed: WM_DPICHANGED keeps it, rather than the
    // rectangle it suggests, which scales its size by the change of DPI twice.
    private RECT* _placing;
    private double _minW, _minH, _maxW, _maxH;
    private bool _closable, _movable;
    private bool _showMaximized;
    private bool _closed, _destroying;
    private bool _active;
    private bool _hidden = true;
    private int _state = WindowState.Restored;
    private nint _bgBrush;

    internal Window(WindowsBackend backend, WindowOptions options, WindowHandler handler)
    {
        _backend = backend;
        _handler = handler;
        _options = options;
        _closable = options.Closable;
        _movable = options.Movable;
        _minW = options.MinSize.Width;
        _minH = options.MinSize.Height;
        _maxW = options.MaxSize.Width;
        _maxH = options.MaxSize.Height;

        (uint style, uint exStyle) = Styles();
        RECT initial = InitialBounds();
        fixed (char* name = WindowsBackend.WindowClass)
        fixed (char* title = options.Title)
        {
            Hwnd = Win32.CreateWindow(exStyle, name, title, style, initial.Left, initial.Top, initial.Width, initial.Height, 0);
        }
        if (Hwnd == 0)
        {
            throw new InvalidOperationException("luno: cannot create a window");
        }
        backend.Windows.Add(Hwnd, this);
        Win32.DragAcceptFiles(Hwnd, 1);
        backend.ActiveAppIcon?.ApplyToWindow(Hwnd);
        if (Captionless)
        {
            ApplyFramelessDwm();
        }
        PlaceInitially();
        if (!options.Closable)
        {
            SetClosable(false);
        }
        if (options.AlwaysOnTop)
        {
            Win32.SetWindowPos(Hwnd, HwndOrder.Topmost, 0, 0, 0, 0, Swp.NoMove | Swp.NoSize | Swp.NoActivate);
        }
        if (options.Surface)
        {
            _surface = new Surface(this);
        }
        if (options.Maximized)
        {
            _showMaximized = true;
        }
    }

    internal nint Hwnd { get; }

    internal WindowsBackend Backend => _backend;

    internal WindowHandler Handler => _handler;

    internal Surface? ContentSurface => _surface;

    /// <summary>Tells that Windows destroyed the window.</summary>
    internal bool Closed => _closed;

    /// <summary>The window shows nothing of the system's around what it draws.</summary>
    private bool Captionless => _options.Frameless;

    internal bool IsFrameless => Captionless;

    public nint Handle => Hwnd;

    public ISurface? Surface => _surface;

    public string Title
    {
        get => Win32.WindowText(Hwnd);
        set => Win32.SetWindowText(Hwnd, value);
    }

    public bool IsVisible => Win32.IsWindowVisible(Hwnd) != 0;

    public bool IsResizable => HasStyle(Style.ThickFrame);

    public bool IsMinimized => Win32.IsIconic(Hwnd) != 0;

    public bool IsMaximized => _showMaximized || Win32.IsZoomed(Hwnd) != 0;

    /// <summary>The styles the window is created with.</summary>
    private (uint Style, uint ExStyle) Styles()
    {
        var o = _options;
        uint style = Style.OverlappedWindow | Style.ClipChildren;
        if (!o.Resizable)
        {
            style &= ~(Style.ThickFrame | Style.MaximizeBox);
        }
        if (!o.Minimizable)
        {
            style &= ~Style.MinimizeBox;
        }
        if (!o.Maximizable)
        {
            style &= ~Style.MaximizeBox;
        }
        uint ex = 0;
        if (!o.Focusable)
        {
            ex |= Style.ExNoActivate;
        }
        if (o.AlwaysOnTop)
        {
            ex |= Style.ExTopmost;
        }
        if (Captionless)
        {
            // Windows gives every overlapped window a caption, even one whose
            // style has none: a popup it does not.
            style = (style & ~Style.Caption) | Style.Popup;
        }
        return (style, ex);
    }

    /// <summary>Where Windows creates the window: a centered one on the
    /// primary display, at 0, 0, where it stays, and another on its display,
    /// at its rectangle, so that moving it there sends no WM_DPICHANGED.</summary>
    private RECT InitialBounds()
    {
        var o = _options;
        if (o.Center)
        {
            return default;
        }
        int system = Dpi.Of(0);
        var at = new POINT { X = Dpi.ToPx(o.X, system), Y = Dpi.ToPx(o.Y, system) };
        return PixelBounds(Win32.MonitorFromPoint(at, MonitorDefault.ToNearest));
    }

    /// <summary>The window's rectangle in pixels, in the DPI of a display.</summary>
    private RECT PixelBounds(nint monitor)
    {
        var o = _options;
        int dpi = Dpi.OfMonitor(monitor);
        int x = Dpi.ToPx(o.X, dpi), y = Dpi.ToPx(o.Y, dpi);
        return new RECT(x, y, x + Dpi.ToPx(o.Width, dpi), y + Dpi.ToPx(o.Height, dpi));
    }

    /// <summary>Sizes and positions the new window, in the DPI of the monitor
    /// it appears on: the primary one for a centered window.
    ///
    /// It has Windows compute the frame again (SWP_FRAMECHANGED): during
    /// CreateWindowEx the window is not in the backend's table yet, so its
    /// messages go to the default window procedure alone.</summary>
    private void PlaceInitially()
    {
        var o = _options;
        RECT work = default;
        RECT rect;
        if (o.Center)
        {
            nint monitor = Win32.MonitorFromPoint(default, MonitorDefault.ToPrimary);
            work = Win32.MonitorInfo(monitor).Work;
            rect = PixelBounds(monitor);
        }
        else
        {
            rect = PixelBounds(Win32.MonitorFromWindow(Hwnd, MonitorDefault.ToNearest));
        }
        int width = rect.Width, height = rect.Height;
        if (o.UseContentSize)
        {
            (width, height) = OuterSize(width, height);
        }
        int x = rect.Left, y = rect.Top;
        if (o.Center)
        {
            x = work.Left + (work.Width - width) / 2;
            y = work.Top + (work.Height - height) / 2;
        }
        Place(new RECT(x, y, x + width, y + height), Swp.FrameChanged);
        if (o.UseContentSize && !Captionless)
        {
            FitContent(width, height, rect.Width, rect.Height);
        }
    }

    /// <summary>The window size for a content size, in pixels.</summary>
    private (int Width, int Height) OuterSize(int width, int height)
    {
        var r = new RECT(0, 0, width, height);
        uint style = (uint)Win32.GetWindowLongPtrW(Hwnd, Style.Index);
        uint ex = (uint)Win32.GetWindowLongPtrW(Hwnd, Style.ExIndex);
        // A window without a caption returns 0 from WM_NCCALCSIZE, keeping its entire rectangle as client area.
        if (Captionless)
        {
            return (width, height);
        }
        Win32.AdjustWindowRectExForDpi(&r, style, 0, ex, (uint)Dpi.Of(Hwnd));
        return (r.Width, r.Height);
    }

    /// <summary>Grows the window, outerW by outerH, whose content was to be
    /// wantW by wantH pixels, by what its content lacks.</summary>
    private void FitContent(int outerWidth, int outerHeight, int wantWidth, int wantHeight)
    {
        RECT client = Win32.ClientRect(Hwnd);
        RECT window = Win32.WindowRect(Hwnd);
        int dw = wantWidth - client.Right, dh = wantHeight - client.Bottom;
        if (dw == 0 && dh == 0)
        {
            return;
        }
        Place(new RECT(window.Left, window.Top, window.Left + outerWidth + dw, window.Top + outerHeight + dh), 0);
    }

    /// <summary>Moves the window to r, in pixels, with SetWindowPos's flags
    /// besides.</summary>
    private void Place(RECT r, uint flags)
    {
        if (Win32.IsZoomed(Hwnd) != 0)
        {
            // SetWindowPos moves a maximized window without taking it out of
            // maximized: clear the state itself, as SW_RESTORE would show a
            // hidden window.
            Win32.SetWindowLongPtrW(Hwnd, Style.Index, Win32.GetWindowLongPtrW(Hwnd, Style.Index) & ~(nint)Style.Maximize);
            flags |= Swp.FrameChanged;
        }
        RECT* previous = _placing;
        // r is this frame's, on the stack for the call that reads the pointer.
        _placing = &r;
        Win32.SetWindowPos(Hwnd, 0, r.Left, r.Top, r.Width, r.Height, Swp.NoZOrder | Swp.NoActivate | flags);
        _placing = previous;
    }

    private bool HasStyle(uint bits) => (Win32.GetWindowLongPtrW(Hwnd, Style.Index) & bits) != 0;

    private void SetClosable(bool closable)
    {
        _closable = closable;
        Win32.EnableClose(Hwnd, closable);
    }

    /// <summary>Draws the window's title bar in the system's appearance.</summary>
    internal void ApplyTheme(bool dark)
    {
        int on = dark ? 1 : 0;
        Win32.DwmSetWindowAttribute(Hwnd, Dwm.AttributeUseImmersiveDarkMode, &on, 4);
    }

    private void ApplyFramelessDwm()
    {
        // Enable Windows 11 rounded corners and native DWM drop shadow on captionless windows.
        int round = Dwm.CornerRound;
        Win32.DwmSetWindowAttribute(Hwnd, Dwm.AttributeWindowCornerPreference, &round, 4);
        var margins = new MARGINS { Top = 1 };
        Win32.DwmExtendFrameIntoClientArea(Hwnd, &margins);
    }

    public void Show()
    {
        if (!_options.Focusable)
        {
            ShowInactive();
            return;
        }
        // A window cloaked until a frame shows in it, whose first frame is drawn.
        Action? shown = _surface is { Cloaked: true, Drawn: true } && !IsVisible ? _surface.ShowDrawn() : null;
        if (_showMaximized)
        {
            _showMaximized = false;
            Win32.ShowWindow(Hwnd, ShowCmd.ShowMaximized);
        }
        else
        {
            Win32.ShowWindow(Hwnd, ShowCmd.Show);
        }
        Win32.SetForegroundWindow(Hwnd);
        shown?.Invoke();
    }

    public void ShowInactive()
    {
        Action? shown = _surface is { Cloaked: true, Drawn: true } && !IsVisible ? _surface.ShowDrawn() : null;
        if (_showMaximized)
        {
            _showMaximized = false;
            Win32.ShowWindow(Hwnd, ShowCmd.ShowMaximized);
        }
        else
        {
            Win32.ShowWindow(Hwnd, ShowCmd.ShowNoActivate);
        }
        shown?.Invoke();
    }

    public void Hide() => Win32.ShowWindow(Hwnd, ShowCmd.Hide);

    public void Close() => Destroy();

    /// <summary>Brings the window to the front and gives it the keyboard.</summary>
    public void Activate()
    {
        if (IsMinimized)
        {
            Win32.ShowWindow(Hwnd, ShowCmd.Restore);
        }
        Win32.SetForegroundWindow(Hwnd);
    }

    public void BeginDragMove()
    {
        if (!_movable || _closed)
        {
            return;
        }
        Win32.ReleaseCapture();
        Win32.SendMessageW(Hwnd, Msg.NcLButtonDown, (nuint)Ht.Caption, 0);
    }

    public void Minimize()
    {
        if (_closed)
        {
            return;
        }
        Win32.ShowWindow(Hwnd, ShowCmd.Minimize);
    }

    public void ToggleMaximize()
    {
        if (_closed)
        {
            return;
        }
        Win32.ShowWindow(Hwnd, IsMaximized ? ShowCmd.Restore : ShowCmd.ShowMaximized);
    }

    public DipRect Bounds
    {
        get
        {
            RECT r = Win32.WindowRect(Hwnd);
            int dpi = Dpi.Of(Hwnd);
            return new DipRect(Dpi.ToDip(r.Left, dpi), Dpi.ToDip(r.Top, dpi), Dpi.ToDip(r.Width, dpi), Dpi.ToDip(r.Height, dpi));
        }
        set
        {
            _showMaximized = false; // given bounds, it is no longer to show maximized
            int dpi = Dpi.Of(Hwnd);
            int x = Dpi.ToPx((int)Math.Round(value.X), dpi), y = Dpi.ToPx((int)Math.Round(value.Y), dpi);
            Place(new RECT(x, y, x + Dpi.ToPx((int)Math.Round(value.Width), dpi), y + Dpi.ToPx((int)Math.Round(value.Height), dpi)), 0);
        }
    }

    public DipSize ContentSize
    {
        get
        {
            RECT c = Win32.ClientRect(Hwnd);
            int dpi = Dpi.Of(Hwnd);
            return new DipSize(Dpi.ToDip(c.Right, dpi), Dpi.ToDip(c.Bottom, dpi));
        }
        set
        {
            if (_showMaximized || Win32.IsZoomed(Hwnd) != 0)
            {
                return;
            }
            if (!double.IsFinite(value.Width) || !double.IsFinite(value.Height))
            {
                return;
            }
            int dpi = Dpi.Of(Hwnd);
            (int width, int height) = OuterSize(Dpi.ToPx((int)Math.Round(value.Width), dpi), Dpi.ToPx((int)Math.Round(value.Height), dpi));
            Win32.SetWindowPos(Hwnd, 0, 0, 0, width, height, Swp.NoMove | Swp.NoZOrder | Swp.NoActivate);
        }
    }

    public DipSize MinSize
    {
        get => new(_minW, _minH);
        set
        {
            double w = double.IsFinite(value.Width) ? Math.Max(0, value.Width) : 0;
            double h = double.IsFinite(value.Height) ? Math.Max(0, value.Height) : 0;
            if (Math.Abs(w - _minW) < 0.5 && Math.Abs(h - _minH) < 0.5)
            {
                return;
            }
            _minW = w;
            _minH = h;
            if (_closed || IsMinimized || IsMaximized)
            {
                return;
            }
            DipSize cur = ContentSize;
            double nextW = w > 0 ? Math.Max(cur.Width, w) : cur.Width;
            double nextH = h > 0 ? Math.Max(cur.Height, h) : cur.Height;
            if (nextW > cur.Width + 0.5 || nextH > cur.Height + 0.5)
            {
                ContentSize = new DipSize(nextW, nextH);
            }
        }
    }

    /// <summary>Destroys the window, as its close box does; Closed runs, and
    /// DestroyWindow sends its messages before it returns.</summary>
    private void Destroy()
    {
        if (_closed || _destroying)
        {
            return;
        }
        _destroying = true;
        Win32.DestroyWindow(Hwnd);
    }

    private void Cleanup()
    {
        if (_closed)
        {
            return;
        }
        // Also while Windows destroys the window with another of the app's.
        _destroying = true;
        _closed = true;
        if (_surface != null)
        {
            _backend.Surfaces.Remove(_surface.Hwnd);
            _surface.Dispose();
            _surface = null;
        }
        if (_bgBrush != 0)
        {
            Win32.DeleteObject(_bgBrush);
            _bgBrush = 0;
        }
        _backend.Windows.Remove(Hwnd);
    }

    public void Dispose() => Destroy();

    /// <summary>Handles a window message; false lets the default procedure
    /// run, with result as what the app returns when it is true.</summary>
    internal bool Message(uint message, nuint wParam, nint lParam, out nint result)
    {
        if (message != 0 && message == _backend.TaskbarButtonCreatedMsg)
        {
            _backend.ActiveAppIcon?.ApplyToWindow(Hwnd);
            _backend.ReapplyTrayIcons();
            result = 0;
            return true;
        }
        switch (message)
        {
            case Msg.Close:
                if (_handler.ShouldClose())
                {
                    Destroy();
                }
                result = 0;
                return true;
            case Msg.Destroy:
                Cleanup();
                _handler.Closed();
                result = 0;
                return true;
            case Msg.Size:
                Sized((int)(wParam & 0xFFFF));
                result = 0;
                return true;
            case Msg.ShowWindow:
                _hidden = wParam == 0;
                result = 0;
                return false;
            case Msg.Move:
                _handler.Moved();
                result = 0;
                return true;
            case Msg.Activate:
                {
                    _active = (int)(wParam & 0xFFFF) != Activation.Inactive;
                    if (_active)
                    {
                        _handler.Focused();
                    }
                    else
                    {
                        _handler.Blurred();
                    }
                    result = 0;
                    return false;
                }
            case Msg.SetFocus:
                // The surface takes the keyboard.
                if (_surface != null)
                {
                    Win32.SetFocus(_surface.Hwnd);
                }
                result = 0;
                return true;
            case Msg.GetMinMaxInfo:
                {
                    var info = (MINMAXINFO*)lParam;
                    if (Captionless)
                    {
                        nint monitor = Win32.MonitorFromWindow(Hwnd, MonitorDefault.ToNearest);
                        if (monitor != 0)
                        {
                            var mi = Win32.MonitorInfo(monitor);
                            info->MaxPosition.X = mi.Work.Left - mi.Monitor.Left;
                            info->MaxPosition.Y = mi.Work.Top - mi.Monitor.Top;
                            info->MaxSize.X = mi.Work.Width;
                            info->MaxSize.Y = mi.Work.Height;
                        }
                    }
                    int dpi = Dpi.Of(Hwnd);
                    if (_minW > 0 || _minH > 0)
                    {
                        int cw = _minW > 0 && double.IsFinite(_minW) ? Dpi.ToPx((int)Math.Ceiling(_minW), dpi) : 0;
                        int ch = _minH > 0 && double.IsFinite(_minH) ? Dpi.ToPx((int)Math.Ceiling(_minH), dpi) : 0;
                        (int ow, int oh) = OuterSize(cw, ch);
                        if (_minW > 0) info->MinTrackSize.X = ow;
                        if (_minH > 0) info->MinTrackSize.Y = oh;
                    }
                    if (_maxW > 0 || _maxH > 0)
                    {
                        int cw = _maxW > 0 && double.IsFinite(_maxW) ? Dpi.ToPx((int)Math.Ceiling(_maxW), dpi) : 0;
                        int ch = _maxH > 0 && double.IsFinite(_maxH) ? Dpi.ToPx((int)Math.Ceiling(_maxH), dpi) : 0;
                        (int ow, int oh) = OuterSize(cw, ch);
                        if (_maxW > 0) info->MaxTrackSize.X = ow;
                        if (_maxH > 0) info->MaxTrackSize.Y = oh;
                    }
                    result = 0;
                    return true;
                }
            case Msg.DpiChanged:
                {
                    var r = (RECT*)lParam;
                    if (_placing != null)
                    {
                        r = _placing;
                    }
                    Win32.SetWindowPos(Hwnd, 0, r->Left, r->Top, r->Width, r->Height, Swp.NoZOrder | Swp.NoActivate);
                    _surface?.Send(SurfaceEventKind.Resize);
                    result = 0;
                    return true;
                }
            case Msg.NCCalcSize:
                // A window without a caption keeps its whole rectangle as its client area.
                if (Captionless && wParam != 0)
                {
                    result = 0;
                    return true;
                }
                break;
            case Msg.NcHitTest:
                if (Captionless && IsResizable && !IsMaximized)
                {
                    nint ht = HitTestFramelessBorder(lParam);
                    if (ht != Ht.Client)
                    {
                        result = ht;
                        return true;
                    }
                }
                break;
            case Msg.DropFiles:
                HandleDropFiles((nint)wParam);
                result = 0;
                return true;
            case Msg.EraseBkgnd:
                {
                    // The surface's own background, around it while it does not fill the window yet.
                    nint brush = _surface?.BackgroundBrush ?? 0;
                    if (brush != 0)
                    {
                        RECT client = Win32.ClientRect(Hwnd);
                        Win32.FillRect((nint)wParam, &client, brush);
                    }
                    result = 1;
                    return true;
                }
            case Msg.WindowPosChanging:
                {
                    var pos = (WINDOWPOS*)lParam;
                    if ((pos->Flags & Swp.ShowWindow) != 0)
                    {
                        _surface?.Showing();
                    }
                    if (!_movable)
                    {
                        pos->Flags |= Swp.NoMove;
                    }
                    result = 0;
                    return false;
                }
        }
        result = 0;
        return false;
    }

    /// <summary>Lays the window out after it changed size or state (a WM_SIZE
    /// kind), and tells the app.</summary>
    private void Sized(int kind)
    {
        if (_surface != null)
        {
            // What the window grew by shows the content's background, not
            // black, until the surface presents the frame of its new size,
            // which fitting it draws at once.
            _surface.FillUncovered();
            _surface.Fit();
            _surface.FillUnder();
        }
        int was = _state;
        switch (kind)
        {
            case WindowState.Minimized:
                if (_state != WindowState.Minimized)
                {
                    _state = kind;
                    _handler.Minimized();
                }
                break;
            case WindowState.Maximized:
                if (_state != WindowState.Maximized)
                {
                    if (_state == WindowState.Minimized)
                    {
                        _handler.Restored();
                    }
                    _state = kind;
                    _handler.Maximized();
                }
                break;
            default:
                if (_state == WindowState.Minimized)
                {
                    _handler.Restored();
                }
                else if (_state == WindowState.Maximized)
                {
                    _handler.Unmaximized();
                }
                _state = WindowState.Restored;
                break;
        }
        // Nothing of a minimized window shows.
        if (_surface != null && (was == WindowState.Minimized) != (_state == WindowState.Minimized))
        {
            _surface.Send(_state == WindowState.Minimized ? SurfaceEventKind.Hidden : SurfaceEventKind.Shown);
        }
        _handler.Resized();
    }

    internal nint HitTestFramelessBorder(nint lParam)
    {
        int x = (short)(lParam & 0xFFFF);
        int y = (short)((lParam >> 16) & 0xFFFF);
        RECT wr = Win32.WindowRect(Hwnd);
        int border = Math.Max(4, Dpi.ToPx(6, Dpi.Of(Hwnd)));
        bool left = x >= wr.Left && x < wr.Left + border;
        bool right = x <= wr.Right && x >= wr.Right - border;
        bool top = y >= wr.Top && y < wr.Top + border;
        bool bottom = y <= wr.Bottom && y >= wr.Bottom - border;
        if (top && left) return Ht.TopLeft;
        if (top && right) return Ht.TopRight;
        if (bottom && left) return Ht.BottomLeft;
        if (bottom && right) return Ht.BottomRight;
        if (left) return Ht.Left;
        if (right) return Ht.Right;
        if (top) return Ht.Top;
        if (bottom) return Ht.Bottom;
        return Ht.Client;
    }

    private void HandleDropFiles(nint hDrop)
    {
        if (hDrop == 0) return;
        try
        {
            uint count = Win32.DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0);
            if (count == 0) return;
            var paths = new string[count];
            for (uint i = 0; i < count; i++)
            {
                uint chars = Win32.DragQueryFileW(hDrop, i, null, 0);
                if (chars == 0)
                {
                    paths[i] = string.Empty;
                    continue;
                }
                char[] buf = new char[chars + 1];
                fixed (char* p = buf)
                {
                    uint copied = Win32.DragQueryFileW(hDrop, i, p, (uint)buf.Length);
                    paths[i] = new string(p, 0, (int)copied);
                }
            }
            if (Win32.DragQueryPoint(hDrop, out var point) != 0)
            {
                int dpi = Dpi.Of(Hwnd);
                _handler.FilesDropped(paths, Dpi.ToDipF(point.X, dpi), Dpi.ToDipF(point.Y, dpi));
            }
            else _handler.FilesDropped(paths);
        }
        finally
        {
            Win32.DragFinish(hDrop);
        }
    }
}
