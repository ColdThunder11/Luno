// A window of the app: an X11 top-level window that follows the window
// manager protocols for its title, its size limits, its state and its closing
// (ICCCM, and the freedesktop ones, EWMH). The window shows nothing of the
// system's around what it draws: its client area is all there is.
//
// The window stays unmapped until its content's first frame is in it, where
// the app asked for a surface: shown before, it would show nothing for as long
// as the renderer takes to start and the first frame to draw.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>A top-level window. Unless a method says otherwise it runs on the
/// main thread.</summary>
internal sealed unsafe class LinuxWindow : IWindow, IXEventSink
{
    /// <summary>How long a window that is to show waits for its content's
    /// first frame, before it shows without one.</summary>
    private const int UncloakAfterMs = 1000;

    private const int PropertyNewValue = 0;

    private const nint StateAdd = 1;
    private const nint StateToggle = 2;
    private const nint SourceApplication = 1;

    /// <summary>_NET_WM_MOVERESIZE's move; its resizes are the edges, 0 to 7.</summary>
    private const nint MoveResizeMove = 9;

    /// <summary>How long to give the server to map a window before asking
    /// again, and how many times to ask again at most.</summary>
    private const int MapCheckMs = 100;
    private const int MapTries = 50;

    private static readonly long WindowEvents =
        EventMask.KeyPress | EventMask.KeyRelease | EventMask.ButtonPress | EventMask.ButtonRelease
        | EventMask.EnterWindow | EventMask.LeaveWindow | EventMask.PointerMotion | EventMask.ButtonMotion
        | EventMask.Exposure | EventMask.StructureNotify | EventMask.FocusChange | EventMask.PropertyChange;

    private readonly LinuxBackend _backend;
    private readonly WindowHandler _handler;
    private readonly WindowOptions _options;
    private readonly double _scale;
    private readonly List<nint> _states = []; // what the window is to have: above, full screen
    private LinuxSurface? _surface;
    private XdndTarget? _dnd;
    private XdndSource? _dndSource;

    private int _x, _y, _width, _height;
    private int _screenX, _screenY; // the window's place on the screen, in pixels
    private bool _shown;       // the app asked for the window to show
    private bool _mapped;      // the window is on the screen
    private bool _mapAsked;    // a map request is out that the server has not reported done
    private int _mapTries;
    private bool _hiddenByApp; // the app unmapped it: what a window manager then sends is no minimizing
    private bool _closed, _destroying;
    private bool _focused;
    private bool _minimized, _maximized, _showMaximized;
    private bool _closable, _movable;

    internal LinuxWindow(LinuxBackend backend, WindowOptions options, WindowHandler handler)
    {
        _backend = backend;
        _handler = handler;
        _options = options;
        _scale = backend.Scale;
        _closable = options.Closable;
        _movable = options.Movable;

        nint display = backend.Display;
        int screen = backend.Screen;
        _width = Math.Max(1, Px(options.Width));
        _height = Math.Max(1, Px(options.Height));
        if (options.Center)
        {
            // The center of the primary screen.
            _x = Math.Max(0, (Xlib.XDisplayWidth(display, screen) - _width) / 2);
            _y = Math.Max(0, (Xlib.XDisplayHeight(display, screen) - _height) / 2);
        }
        else
        {
            _x = Px(options.X);
            _y = Px(options.Y);
        }

        Handle = Xlib.CreateWindow(display, backend.Root, _x, _y, (uint)_width, (uint)_height, 0, 0, 0, 0, 0);
        if (Handle == 0)
        {
            throw new InvalidOperationException("luno: cannot create a window");
        }
        _screenX = _x;
        _screenY = _y;
        _backend.Register(Handle, this);
        Xlib.XSelectInput(display, Handle, WindowEvents);
        SetProtocols();
        _showMaximized = options.Maximized;
        if (options.AlwaysOnTop)
        {
            _states.Add(backend.Atoms.NetWmStateAbove);
        }
        if (options.FullScreen)
        {
            _states.Add(backend.Atoms.NetWmStateFullScreen);
        }

        if (options.Surface)
        {
            _surface = new LinuxSurface(this);
            _dnd = new XdndTarget(this);
            _dndSource = new XdndSource(this);
        }
        _backend.ActiveAppIcon?.ApplyTo(this);
    }

    /// <summary>The platform's handle of the window: X11's window.</summary>
    public nint Handle { get; }

    internal LinuxBackend Backend => _backend;

    internal WindowHandler Handler => _handler;

    internal LinuxSurface? ContentSurface => _surface;

    internal bool Closed => _closed;

    /// <summary>Whether the window is on the screen: mapped, and not minimized.</summary>
    internal bool Mapped => _mapped && !_closed;

    internal double Scale => _scale;

    /// <summary>The window's size in pixels, as the server last reported it.</summary>
    internal int PixelWidth => _width;

    internal int PixelHeight => _height;

    /// <summary>The window shows nothing of the system's around what it draws.</summary>
    internal bool IsFrameless => _options.Frameless;

    public ISurface? Surface => _surface;

    public string Title
    {
        get
        {
            if (_closed)
            {
                return string.Empty;
            }
            byte[] name = XProperties.Bytes(_backend.Display, Handle, _backend.Atoms.NetWmName, _backend.Atoms.Utf8String);
            return name.Length > 0 ? Encoding.UTF8.GetString(name) : string.Empty;
        }
        set
        {
            if (!_closed)
            {
                SetTitle(value ?? string.Empty);
            }
        }
    }

    public bool IsVisible => _shown && !_closed;

    public bool IsResizable => _options.Resizable;

    public bool IsMinimized => _minimized;

    public bool IsMaximized => _showMaximized || _maximized;

    public DipRect Bounds
    {
        get
        {
            if (_closed)
            {
                return default;
            }
            // A window manager puts a frame around the window, so its own
            // position is in the frame's: where it is on the screen comes from
            // translating to the root window.
            Xlib.XTranslateCoordinates(_backend.Display, Handle, _backend.Root, 0, 0, out int x, out int y, out _);
            return new DipRect(x / _scale, y / _scale, _width / _scale, _height / _scale);
        }
        set
        {
            if (_closed)
            {
                return;
            }
            // Given bounds, the window is no longer to show maximized.
            _showMaximized = _maximized = false;
            Place(value.X, value.Y, value.Width, value.Height);
        }
    }

    public DipSize ContentSize
    {
        get => _closed ? default : new DipSize(_width / _scale, _height / _scale);
        set
        {
            if (_closed)
            {
                return;
            }
            // The server reports the size it gave the window, and the app is
            // told then: a window manager may give it another.
            uint width = (uint)Math.Max(1, Px(value.Width)), height = (uint)Math.Max(1, Px(value.Height));
            if (width != _width || height != _height)
            {
                Xlib.XResizeWindow(_backend.Display, Handle, width, height);
            }
        }
    }

    public DipSize MinSize
    {
        get => _options.MinSize;
        set
        {
            double w = Math.Max(0, value.Width);
            double h = Math.Max(0, value.Height);
            if (Math.Abs(w - _options.MinSize.Width) < 0.5 && Math.Abs(h - _options.MinSize.Height) < 0.5) return;
            _options.MinSize = new DipSize(w, h);
            if (_closed) return;
            SetSizeHints();
            if (IsMinimized || IsMaximized) return;
            DipSize cur = ContentSize;
            double nextW = w > 0 ? Math.Max(cur.Width, w) : cur.Width;
            double nextH = h > 0 ? Math.Max(cur.Height, h) : cur.Height;
            if (nextW > cur.Width + 0.5 || nextH > cur.Height + 0.5)
            {
                ContentSize = new DipSize(nextW, nextH);
            }
        }
    }

    public void Show()
    {
        if (_closed)
        {
            return;
        }
        if (!_options.Focusable)
        {
            ShowInactive();
            return;
        }
        _shown = true;
        ShowWhenDrawn();
    }

    public void ShowInactive()
    {
        if (_closed)
        {
            return;
        }
        // A window manager gives the keyboard to a window as it shows, unless
        // the window says it was shown without the user asking for it.
        XProperties.Set(_backend.Display, Handle, _backend.Atoms.NetWmUserTime, Xa.Cardinal, [0]);
        _shown = true;
        ShowWhenDrawn();
    }

    /// <summary>Shows the window when a frame of its content is in it: one
    /// that has none yet shows in a second, whether or not a frame came.</summary>
    private void ShowWhenDrawn()
    {
        _hiddenByApp = false;
        if (_surface is { Drawn: false })
        {
            _backend.Cancel(Reveal);
            _backend.Later(UncloakAfterMs, Reveal);
            return;
        }
        Reveal();
    }

    /// <summary>Puts the window on screen, with the frame its content drew
    /// while it was not.</summary>
    private void Reveal()
    {
        if (_closed || !_shown || _mapped)
        {
            return;
        }
        _mapped = true;
        nint display = _backend.Display;
        AskToMap();
        if (!_backend.HasWindowManager && _options.Focusable)
        {
            Xlib.XSetInputFocus(display, Handle, RevertTo.PointerRoot, 0);
        }
        _surface?.Redraw();
        foreach (nint state in _states)
        {
            ChangeState(StateAdd, state, 0);
        }
        if (_showMaximized)
        {
            SetMaximized(true);
        }
        // What a swap chain presented while the window was not on screen went nowhere.
        _surface?.RequestFrame();
    }

    /// <summary>Asks for the window to be put on screen. A window manager
    /// takes the request, and may drop it: one that has not finished taking
    /// a window in ignores what comes for the window meanwhile, as WSLg's
    /// does. So the server is asked again until it reports the window
    /// mapped, which a window manager that took the request needs no second
    /// asking for.</summary>
    private void AskToMap()
    {
        _mapAsked = true;
        _mapTries = 0;
        Map();
    }

    private void Map()
    {
        _backend.Trace($"  map {Handle:x}");
        Xlib.XMapWindow(_backend.Display, Handle);
        _backend.Cancel(MapCheck);
        _backend.Later(MapCheckMs, MapCheck);
    }

    private void MapCheck()
    {
        if (!_mapAsked || _closed)
        {
            return;
        }
        if (!_shown || _mapTries >= MapTries)
        {
            // Hidden meanwhile, or asked enough: a window manager that never
            // maps the window is not to be asked forever.
            _mapAsked = false;
            return;
        }
        _mapTries++;
        Map();
    }

    /// <summary>Tells that the content's first frame is in the window: a
    /// window that is to show shows then, as Windows shows a cloaked one.</summary>
    internal void FrameShown()
    {
        if (!_shown || _mapped || _closed)
        {
            return;
        }
        _backend.Cancel(Reveal);
        Reveal();
    }

    public void Hide()
    {
        _shown = false;
        _mapAsked = false;
        _backend.Cancel(MapCheck);
        if (_mapped && !_closed)
        {
            _hiddenByApp = true;
            _mapped = false;
            _backend.Trace($"  unmap {Handle:x}");
            Xlib.XUnmapWindow(_backend.Display, Handle);
        }
    }

    public void Close() => Destroy();

    /// <summary>Brings the window to the front and gives it the keyboard.</summary>
    public void Activate()
    {
        if (_closed)
        {
            return;
        }
        nint display = _backend.Display;
        _shown = true;
        if (!_mapped)
        {
            Reveal();
        }
        else
        {
            Xlib.XRaiseWindow(display, Handle);
        }
        if (_backend.HasWindowManager)
        {
            // The window manager takes a window out of its minimizing, and gives it the keyboard.
            XEvent message = Message(_backend.Atoms.NetActiveWindow);
            message.DataL0 = SourceApplication;
            _backend.SendToRoot(message);
        }
        else
        {
            Xlib.XSetInputFocus(display, Handle, RevertTo.PointerRoot, 0);
        }
    }

    /// <summary>Starts a native OS window drag move (for frameless custom titlebars).</summary>
    public void BeginDragMove()
    {
        if (!_movable || _closed)
        {
            return;
        }
        Xlib.XQueryPointer(_backend.Display, _backend.Root, out _, out _, out int x, out int y, out _, out _, out _);
        MoveResize(x, y, MoveResizeMove, 1);
    }

    /// <summary>Starts a native resize of a frameless window by one of its
    /// edges: the pointer presses it with a button.</summary>
    internal void BeginEdgeResize(int direction, int button, int xRoot, int yRoot)
    {
        if (IsResizable && !_maximized)
        {
            MoveResize(xRoot, yRoot, direction, button);
        }
    }

    /// <summary>Asks the window manager to move or resize the window as the
    /// pointer with a button held goes: what a frame's title bar and edges do.</summary>
    private void MoveResize(int xRoot, int yRoot, nint direction, int button)
    {
        if (!_backend.HasWindowManager)
        {
            return;
        }
        XEvent message = Message(_backend.Atoms.NetWmMoveResize);
        message.DataL0 = xRoot;
        message.DataL1 = yRoot;
        message.DataL2 = direction;
        message.DataL3 = button;
        message.DataL4 = SourceApplication;
        _backend.SendToRoot(message);
    }

    public void Minimize()
    {
        if (!_closed)
        {
            // XIconifyWindow asks the window manager, and unmaps the window where there is none.
            Xlib.XIconifyWindow(_backend.Display, Handle, _backend.Screen);
        }
    }

    public void ToggleMaximize() => SetMaximized(!_maximized);

    private void SetMaximized(bool maximized)
    {
        if (_closed || maximized == _maximized)
        {
            return;
        }
        _maximized = maximized;
        _showMaximized = false;
        if (!_backend.HasWindowManager)
        {
            // Without a window manager the window takes the whole screen itself.
            if (maximized)
            {
                Place(0, 0, Xlib.XDisplayWidth(_backend.Display, _backend.Screen) / _scale,
                    Xlib.XDisplayHeight(_backend.Display, _backend.Screen) / _scale);
            }
            _handler.Resized();
            return;
        }
        Atoms atoms = _backend.Atoms;
        ChangeState(StateToggle, atoms.NetWmStateMaximizedVert, atoms.NetWmStateMaximizedHorz);
    }

    /// <summary>Destroys the window, as its close box does; Closed runs, and
    /// the server's records of it go before it returns.</summary>
    private void Destroy()
    {
        if (_closed || _destroying)
        {
            return;
        }
        _destroying = true;
        _mapAsked = false;
        _backend.Cancel(Reveal);
        _backend.Cancel(MapCheck);
        _surface?.Dispose();
        _surface = null;
        _backend.Unregister(Handle);
        _closed = true;
        _mapped = false;
        Xlib.XDestroyWindow(_backend.Display, Handle);
        _handler.Closed();
    }

    public void Dispose() => Destroy();

    /// <summary>Puts the window at a rectangle, in DIPs: the server reports
    /// where it put it, as a window manager may have another place in mind.</summary>
    private void Place(double x, double y, double width, double height)
    {
        Xlib.XMoveResizeWindow(_backend.Display, Handle, Px(x), Px(y),
            (uint)Math.Max(1, Px(width)), (uint)Math.Max(1, Px(height)));
    }

    private int Px(double dip) => (int)Math.Round(dip * _scale);

    private XEvent Message(nint type)
    {
        XEvent message = default;
        message.Type = Ev.ClientMessage;
        message.Display = _backend.Display;
        message.Window = Handle;
        message.MessageType = type;
        message.Format = 32;
        return message;
    }

    /// <summary>Asks the window manager to add, remove or toggle two of the window's states.</summary>
    private void ChangeState(nint action, nint first, nint second)
    {
        XEvent message = Message(_backend.Atoms.NetWmState);
        message.DataL0 = action;
        message.DataL1 = first;
        message.DataL2 = second;
        message.DataL3 = SourceApplication;
        _backend.SendToRoot(message);
    }

    /// <summary>The app's icon, as the task bar and the window list show it:
    /// _NET_WM_ICON, a width, a height and the pixels as 0xRRGGBBAA.</summary>
    internal void SetIcon(ReadOnlySpan<byte> argb, int width, int height)
    {
        var property = new long[2 + width * height];
        property[0] = width;
        property[1] = height;
        for (int i = 0; i < width * height; i++)
        {
            property[2 + i] = BinaryPrimitives.ReadInt32LittleEndian(argb[(i * 4)..]);
        }
        XProperties.Set(_backend.Display, Handle, _backend.Atoms.NetWmIcon, Xa.Cardinal, property);
    }

    /// <summary>Asks the window manager to draw the user's attention to the
    /// window, or to stop: it flashes the window's button, as the task bar does on Windows.</summary>
    internal void DemandAttention(bool on)
    {
        ChangeState(on ? StateAdd : 0, _backend.Atoms.NetWmStateDemandsAttention, 0);
    }

    /// <summary>Takes the events of the window: the window manager's messages
    /// and the changes of its state and geometry, and hands the input to the surface.</summary>
    internal bool BeginFileDrag(IReadOnlyList<string> paths) => _dndSource?.Begin(paths) == true;

    public void Event(XEvent ev)
    {
        if (_closed)
        {
            return;
        }
        if (_dndSource?.HandleEvent(ev) == true)
        {
            return;
        }
        switch (ev.Type)
        {
            case Ev.ClientMessage:
                OnClientMessage(ev);
                break;
            case Ev.ConfigureNotify:
                if (ev.ConfigureWindow == Handle)
                {
                    OnConfigured(ev);
                }
                break;
            case Ev.PropertyNotify:
                if (ev.Atom == _backend.Atoms.NetWmState)
                {
                    ReadMaximized();
                }
                else if (ev.Atom == _backend.Atoms.WmState && ev.PropertyState == PropertyNewValue)
                {
                    long[] state = XProperties.Words(_backend.Display, Handle, _backend.Atoms.WmState);
                    if (state.Length > 0 && state[0] == WmState.Iconic)
                    {
                        MinimizedToIcon();
                    }
                    else
                    {
                        Restored();
                    }
                }
                else
                {
                    // The property the files of a drop come in, where they come in pieces.
                    _dnd?.PropertyNotify(ev);
                }
                break;
            case Ev.FocusIn:
                // A grab switches the focus mode too: what changes for the app is the normal one.
                if (ev.FocusMode == NotifyMode.Normal)
                {
                    SetFocused(true);
                }
                break;
            case Ev.FocusOut:
                if (ev.FocusMode == NotifyMode.Normal)
                {
                    SetFocused(false);
                }
                break;
            case Ev.UnmapNotify:
                // A window manager that minimizes a window sends this itself.
                if (ev.SendEvent != 0 && !_hiddenByApp)
                {
                    MinimizedToIcon();
                }
                break;
            case Ev.MapNotify:
                // The server mapped the window: as the app asked, or as the
                // user took it out of its minimizing, which a window manager
                // reports by itself too, or by the mapping alone.
                _mapAsked = false;
                _backend.Cancel(MapCheck);
                _mapped = true;
                if (_minimized && !_hiddenByApp)
                {
                    Restored();
                }
                break;
            case Ev.DestroyNotify:
                // The window went without the app closing it.
                _destroying = true;
                _dndSource?.Cancel();
                _surface?.Dispose();
                _surface = null;
                _backend.Unregister(Handle);
                _closed = true;
                _mapped = false;
                _handler.Closed();
                break;
            case Ev.SelectionClear:
            case Ev.SelectionRequest:
            case Ev.SelectionNotify:
                // The files of a drop come by a selection of the drag and drop
                // protocol's; the clipboard's are the clipboard's.
                if (_dnd?.SelectionEvent(ev) != true)
                {
                    _backend.ClipboardSink.Event(ev);
                }
                break;
            default:
                _surface?.Event(ev);
                break;
        }
    }

    /// <summary>Takes what the server says of the window: its size, which the
    /// app is told of, and where it is on the screen. A reparenting window
    /// manager reports the latter in a ConfigureNotify it sends itself; the
    /// server's own has the window's place in the manager's frame.</summary>
    private void OnConfigured(XEvent ev)
    {
        bool resized = ev.ConfigureWidth != _width || ev.ConfigureHeight != _height;
        int screenX, screenY;
        if (ev.SendEvent != 0)
        {
            screenX = ev.ConfigureX;
            screenY = ev.ConfigureY;
        }
        else
        {
            _ = Xlib.XTranslateCoordinates(_backend.Display, Handle, _backend.Root, 0, 0, out screenX, out screenY, out _);
        }
        bool moved = screenX != _screenX || screenY != _screenY;
        _screenX = screenX;
        _screenY = screenY;
        _x = ev.ConfigureX;
        _y = ev.ConfigureY;
        _width = Math.Max(1, ev.ConfigureWidth);
        _height = Math.Max(1, ev.ConfigureHeight);
        if (resized)
        {
            // The content learns the new size and asks for a frame: it draws
            // now, so the content follows the window while it is resized.
            _surface?.Resized();
            _handler.Resized();
            _surface?.DrawNow();
        }
        else if (moved)
        {
            _handler.Moved();
        }
    }

    private void OnClientMessage(XEvent ev)
    {
        Atoms atoms = _backend.Atoms;
        if (ev.MessageType == atoms.WmProtocols && ev.DataL0 == atoms.WmDeleteWindow)
        {
            // The window's close box: the app may veto it.
            if (_closable && _handler.ShouldClose())
            {
                Destroy();
            }
            return;
        }
        _dnd?.ClientMessage(ev);
    }

    /// <summary>Whether the window manager says the window is maximized, and
    /// tells the app when that changed.</summary>
    private void ReadMaximized()
    {
        long[] state = XProperties.Words(_backend.Display, Handle, _backend.Atoms.NetWmState);
        bool vertical = Array.IndexOf(state, (long)_backend.Atoms.NetWmStateMaximizedVert) >= 0;
        bool horizontal = Array.IndexOf(state, (long)_backend.Atoms.NetWmStateMaximizedHorz) >= 0;
        bool maximized = vertical && horizontal;
        if (maximized == _maximized)
        {
            return;
        }
        _maximized = maximized;
        _showMaximized = false;
        if (maximized)
        {
            Restored();
            _handler.Maximized();
        }
        else
        {
            _handler.Unmaximized();
        }
    }

    private void MinimizedToIcon()
    {
        if (_minimized)
        {
            return;
        }
        _minimized = true;
        _mapped = false;
        _handler.Minimized();
        // Nothing of a minimized window shows.
        _surface?.SendSimple(SurfaceEventKind.Hidden);
    }

    private void Restored()
    {
        if (!_minimized)
        {
            return;
        }
        _minimized = false;
        _mapped = true;
        _handler.Restored();
        _surface?.SendSimple(SurfaceEventKind.Shown);
        _surface?.RequestFrame();
    }

    private void SetFocused(bool focused)
    {
        if (focused == _focused)
        {
            return;
        }
        _focused = focused;
        _surface?.Focus(focused);
        if (focused)
        {
            _handler.Focused();
        }
        else
        {
            _handler.Blurred();
        }
    }

    private void SetProtocols()
    {
        nint display = _backend.Display;
        Atoms atoms = _backend.Atoms;
        // The window manager closes the window by this message, which the app may veto.
        XProperties.Set(display, Handle, atoms.WmProtocols, Xa.Atom, [atoms.WmDeleteWindow]);
        XProperties.Set(display, Handle, atoms.NetWmPid, Xa.Cardinal, [LibC.GetPid()]);
        XProperties.Set(display, Handle, atoms.NetWmWindowType, Xa.Atom, [atoms.NetWmWindowTypeNormal]);
        // Files are dropped on the window by the fifth version of the drag and drop protocol.
        XProperties.Set(display, Handle, atoms.XdndAware, Xa.Atom, [5]);
        SetTitle(_options.Title);
        SetSizeHints();
        SetManagerHints();
        SetFrameHints();
    }

    private void SetTitle(string title)
    {
        nint display = _backend.Display;
        Atoms atoms = _backend.Atoms;
        byte[] utf8 = Encoding.UTF8.GetBytes(title);
        // The freedesktop protocols carry a title as UTF-8; the X ones as Latin-1 or compound text.
        XProperties.SetBytes(display, Handle, atoms.NetWmName, atoms.Utf8String, utf8);
        fixed (byte* text = utf8)
        {
            byte* list = text;
            XTextProperty property = default;
            if (Xlib.XStringListToTextProperty(&list, 1, &property) != 0)
            {
                Xlib.XSetWMProperties(display, Handle, &property, null, null, 0, null, null, null);
                _ = Xlib.XFree((void*)property.Value);
            }
        }
    }

    /// <summary>Tells the window manager how small and large the user can make the window.</summary>
    private void SetSizeHints()
    {
        XSizeHints hints = default;
        hints.Flags = SizeHintFlags.USPosition | SizeHintFlags.USSize;
        double minWidth = _options.MinSize.Width, minHeight = _options.MinSize.Height;
        double maxWidth = _options.MaxSize.Width, maxHeight = _options.MaxSize.Height;
        if (!_options.Resizable)
        {
            // A window the user cannot resize keeps the size it was made with.
            minWidth = maxWidth = _options.Width;
            minHeight = maxHeight = _options.Height;
        }
        if (minWidth > 0 || minHeight > 0)
        {
            hints.Flags |= SizeHintFlags.PMinSize;
            hints.MinWidth = Math.Max(1, Px(minWidth));
            hints.MinHeight = Math.Max(1, Px(minHeight));
        }
        if (maxWidth > 0 || maxHeight > 0)
        {
            hints.Flags |= SizeHintFlags.PMaxSize;
            hints.MaxWidth = Math.Max(1, Px(maxWidth));
            hints.MaxHeight = Math.Max(1, Px(maxHeight));
        }
        Xlib.XSetWMNormalHints(_backend.Display, Handle, &hints);
    }

    /// <summary>Tells the window manager the window takes the keyboard, shows
    /// in its normal state, and what the app is: its name and its class, as the
    /// desktop groups windows by.</summary>
    private void SetManagerHints()
    {
        byte[] name = Encoding.ASCII.GetBytes(_backend.AppName.Replace(" ", string.Empty).ToLowerInvariant() + "\0");
        byte[] @class = Encoding.ASCII.GetBytes(_backend.AppName + "\0");
        fixed (byte* nameText = name)
        fixed (byte* classText = @class)
        {
            XClassHint cls = default;
            cls.ResName = (nint)nameText;
            cls.ResClass = (nint)classText;
            XWMHints hints = default;
            hints.Flags = WmHintFlags.Input | WmHintFlags.State;
            hints.Input = 1;
            hints.InitialState = WmState.Normal;
            Xlib.XSetWMProperties(_backend.Display, Handle, null, null, null, 0, null, &hints, &cls);
        }
    }

    /// <summary>Takes the system's frame off a frameless window, and the
    /// buttons the app says the window does not have off the others.</summary>
    private void SetFrameHints()
    {
        const long Functions = 1 << 0, Decorations = 1 << 1;
        const long MoveFunction = 1 << 1, ResizeFunction = 1 << 2, MinimizeFunction = 1 << 3, MaximizeFunction = 1 << 4;
        long flags = 0, functions = 0;
        if (_options.Frameless)
        {
            flags |= Decorations;
        }
        else if (!_options.Resizable || !_options.Minimizable || !_options.Maximizable)
        {
            flags |= Functions;
            functions = MoveFunction;
            if (_options.Resizable)
            {
                functions |= ResizeFunction;
            }
            if (_options.Minimizable)
            {
                functions |= MinimizeFunction;
            }
            if (_options.Maximizable)
            {
                functions |= MaximizeFunction;
            }
        }
        if (flags == 0)
        {
            return;
        }
        // The _MOTIF_WM_HINTS property: flags, functions, decorations, input mode, status.
        XProperties.Set(_backend.Display, Handle, _backend.Atoms.MotifWmHints, Xa.Cardinal, [flags, functions, 0, 0, 0]);
    }
}
