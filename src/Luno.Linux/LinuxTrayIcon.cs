// A background-resident icon in the desktop's system tray, through XEmbed:
// the tray's manager docks a small window of the app's, which shows the icon.
//
// The protocols are the freedesktop's System Tray Protocol and XEmbed's. The
// app makes a window, saying by its _XEMBED_INFO property that it is to be
// embedded, and maps it where there is a tray: the tray's manager — the owner
// of the screen's _NET_SYSTEM_TRAY_S selection — takes the window into its
// own, and says so by an _XEMBED message. Without a tray the window stays off
// the screen, and the app asks again in a while: a tray may start after the
// app did.

using System;
using System.Runtime.InteropServices;
using System.Text;
using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>A system tray notification icon.</summary>
internal sealed unsafe class LinuxTrayIcon : ITrayIcon, IXEventSink, IDisposable
{
    /// <summary>XEmbed's message that says the tray took the window in: the
    /// first of them, in the message's second word.</summary>
    private const long XembedEmbedded = 0;

    /// <summary>The side of the icon's window, in DIPs, as trays have theirs.</summary>
    private const double IconSide = 24.0;

    /// <summary>How long to wait before asking again where the desktop has no tray yet.</summary>
    private const int TrayCheckMs = 1000;

    private const uint DarkTray = 0x2a2a2e, LightTray = 0xf2f2f2;

    private static readonly long IconEvents = EventMask.Exposure | EventMask.StructureNotify | EventMask.ButtonPress;

    private readonly LinuxBackend _backend;
    private readonly nint _window;
    private nint _gc;
    private readonly int _side; // what the window asks to be, in pixels
    private int _width, _height; // what the tray made it, as the server reports it
    private byte[] _icon = [];
    private int _iconWidth, _iconHeight;
    private string _tooltip = string.Empty, _title = string.Empty;
    private bool _visible = true;
    private bool _mapped;
    private bool _docked;
    private bool _disposed;

    internal LinuxTrayIcon(LinuxBackend backend, string tooltip, Action? onClick, Action? onRightClick)
    {
        _backend = backend;
        _tooltip = tooltip ?? string.Empty;
        if (onClick is not null)
        {
            Clicked += onClick;
        }
        if (onRightClick is not null)
        {
            RightClicked += onRightClick;
        }

        nint display = backend.Display;
        _side = Math.Max(1, (int)Math.Round(IconSide * backend.Scale));
        _width = _height = _side;
        _window = Xlib.CreateWindow(display, backend.Root, 0, 0, (uint)_side, (uint)_side, 0, 0,
            Cw.BackPixel | Cw.EventMask, Background(), (nuint)IconEvents);
        if (_window == 0)
        {
            throw new InvalidOperationException("luno: cannot make the tray icon's window");
        }
        _gc = Xlib.XCreateGC(display, _window, 0, null);
        // No window manager takes the window in: a tray does, and the tray protocols have their own.
        XSetWindowAttributes unmanaged = default;
        unmanaged.OverrideRedirect = 1;
        Xlib.XChangeWindowAttributes(display, _window, Cw.OverrideRedirect, &unmanaged);
        // What the tray's manager reads before taking the window in: that it
        // is a window to embed, and of which version of XEmbed.
        XProperties.Set(display, _window, backend.Atoms.XembedInfo, backend.Atoms.XembedInfo, [0L, 0L]);
        backend.Register(_window, this);
        SetName();
        Update();
    }

    /// <summary>Whether the tray took the icon in.</summary>
    internal bool Docked => _docked;

    /// <summary>The icon's window: what the tray docks.</summary>
    internal nint Handle => _window;

    public bool Visible
    {
        get => _visible;
        set
        {
            if (value != _visible)
            {
                _visible = value;
                Update();
            }
        }
    }

    public string Tooltip
    {
        get => _tooltip;
        set
        {
            _tooltip = value ?? string.Empty;
            SetName();
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            SetName();
        }
    }

    public event Action? Clicked;

    public event Action? RightClicked;

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height, bool templateOnMacOS = false)
    {
        _icon = width > 0 && height > 0 && rgbaPixels.Length >= width * height * 4 ? rgbaPixels[..(width * height * 4)].ToArray() : [];
        _iconWidth = _icon.Length > 0 ? width : 0;
        _iconHeight = _icon.Length > 0 ? height : 0;
        Draw();
    }

    /// <summary>Nothing shows on X11: the tray protocols have no badge. The
    /// icon's picture is where a badge is drawn instead.</summary>
    public void SetBadge(string? label)
    {
    }

    /// <summary>The menu is kept, and nothing opens it: the tray protocols
    /// have no popup menu of the desktop's, and Luno draws none.</summary>
    public void SetMenu(params TrayMenuItem[] items)
    {
    }

    /// <summary>Shows the balloon as the desktop shows notifications, where it does.</summary>
    public void ShowBalloon(string title, string text)
    {
        _backend.Notifications.Show(new Notification(Guid.NewGuid().ToString("N"), title, text, NotificationIcon.Info, false));
    }

    /// <summary>Shows the icon where there is a tray to show it in, and hides
    /// it as the app asks.</summary>
    private void Update()
    {
        _backend.Cancel(CheckTray);
        if (_disposed)
        {
            return;
        }
        nint display = _backend.Display;
        nint tray = Xlib.XGetSelectionOwner(display, _backend.Atoms.NetSystemTray);
        if (!_visible || tray == 0)
        {
            if (_mapped)
            {
                _backend.Trap(() => Xlib.XUnmapWindow(display, _window));
                _mapped = false;
            }
            _docked = false;
            // Without a tray, one may still come: the app asks again in a while.
            if (_visible)
            {
                _backend.Later(TrayCheckMs, CheckTray);
            }
            return;
        }
        if (!_mapped)
        {
            // The tray takes the windows it sees mapped that are to be embedded.
            Xlib.XMapWindow(display, _window);
            _mapped = true;
            _backend.Trace($"  tray icon { _window:x} shown");
        }
        Xlib.XFlush(display);
    }

    private void CheckTray() => Update();

    /// <summary>The window's name, as a tray may show by the icon: its title, or else its tooltip.</summary>
    private void SetName()
    {
        if (_window == 0)
        {
            return;
        }
        string name = _title.Length > 0 ? _title : _tooltip;
        XProperties.SetBytes(_backend.Display, _window, _backend.Atoms.NetWmName, _backend.Atoms.Utf8String, Encoding.UTF8.GetBytes(name));
    }

    /// <summary>Takes the events of the icon's window: the tray's taking it
    /// in, its size as the tray makes it, what shows of it, and the clicks.</summary>
    public void Event(XEvent ev)
    {
        switch (ev.Type)
        {
            case Ev.ClientMessage:
                if (ev.MessageType == _backend.Atoms.Xembed && ev.DataL1 == XembedEmbedded)
                {
                    _backend.Cancel(CheckTray);
                    _docked = true;
                    _backend.Trace($"  tray icon {ev.Window:x} taken in by the tray");
                }
                break;
            case Ev.ConfigureNotify:
                if (ev.ConfigureWindow == _window && (ev.ConfigureWidth != _width || ev.ConfigureHeight != _height))
                {
                    _width = Math.Max(1, ev.ConfigureWidth);
                    _height = Math.Max(1, ev.ConfigureHeight);
                    Draw();
                }
                break;
            case Ev.Expose:
                Draw();
                break;
            case Ev.ButtonPress:
                if (ev.Detail == 1)
                {
                    Clicked?.Invoke();
                }
                else if (ev.Detail == 3)
                {
                    RightClicked?.Invoke();
                }
                break;
            case Ev.DestroyNotify:
                // The window went without the app disposing of the icon.
                _disposed = true;
                _backend.Cancel(CheckTray);
                _backend.Unregister(_window);
                break;
        }
    }

    private uint Background() => _backend.Theme.IsDark ? DarkTray : LightTray;

    /// <summary>Puts the icon in the window at the window's size, over a
    /// background of the appearance's: what the tray shows of the window is
    /// opaque, so nothing shows through the icon's transparent pixels.</summary>
    private void Draw()
    {
        if (_disposed || _width <= 0 || _height <= 0)
        {
            return;
        }
        nint display = _backend.Display;
        XImage* image = Xlib.XCreateImage(display, 0, (uint)_backend.Depth, ImageFormat.ZPixmap, 0, null, (uint)_width, (uint)_height, 32, 0);
        if (image == null || image->BitsPerPixel != 32)
        {
            if (image != null)
            {
                _ = image->Destroy(image);
            }
            return;
        }
        // The pixels are this method's: Xlib is told of them, and does not free them.
        void* memory = NativeMemory.AllocZeroed((nuint)image->BytesPerLine * (nuint)_height);
        image->Data = (byte*)memory;
        try
        {
            uint background = Background();
            int stride = image->BytesPerLine / 4;
            uint* pixels = (uint*)memory;
            bool hasIcon = _icon.Length > 0;
            // The mark of an icon the app gave none: a dot, in the blue of the accent.
            int radius = Math.Min(_width, _height) / 4;
            int middleX = _width / 2, middleY = _height / 2;
            for (int y = 0; y < _height; y++)
            {
                for (int x = 0; x < _width; x++)
                {
                    uint pixel = background;
                    if (hasIcon)
                    {
                        int sourceX = x * _iconWidth / _width, sourceY = y * _iconHeight / _height;
                        int at = (sourceY * _iconWidth + sourceX) * 4;
                        int alpha = _icon[at + 3];
                        pixel = (uint)(((_icon[at] * alpha + (int)((background >> 16) & 255) * (255 - alpha) + 127) / 255) << 16
                            | ((_icon[at + 1] * alpha + (int)((background >> 8) & 255) * (255 - alpha) + 127) / 255) << 8
                            | (_icon[at + 2] * alpha + (int)(background & 255) * (255 - alpha) + 127) / 255);
                    }
                    else if ((x - middleX) * (x - middleX) + (y - middleY) * (y - middleY) <= radius * radius)
                    {
                        pixel = 0x4c8dff;
                    }
                    pixels[y * stride + x] = pixel;
                }
            }
            Xlib.XPutImage(display, _window, _gc, image, 0, 0, 0, 0, (uint)_width, (uint)_height);
        }
        finally
        {
            image->Data = null;
            _ = image->Destroy(image);
            NativeMemory.Free(memory);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _backend.Cancel(CheckTray);
        _backend.Unregister(_window);
        if (_gc != 0)
        {
            Xlib.XFreeGC(_backend.Display, _gc);
            _gc = 0;
        }
        Xlib.XDestroyWindow(_backend.Display, _window);
    }
}
