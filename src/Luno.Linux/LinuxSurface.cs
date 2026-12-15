// The surface of a window: the window itself, which Luno draws into. A frame
// drawn in memory goes on it through an image, from shared memory where the
// server has MIT-SHM (XShmPutImage), and through the connection where it has
// not (XPutImage). A GPU renderer presents into it with a swap chain. The
// surface takes the window's input and hands it to the content as events.

using System;
using System.Runtime.InteropServices;
using System.Text;
using Luno.Core;
using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>The drawing area of a window: the window itself. Unless a method
/// says otherwise it runs on the main thread.</summary>
internal sealed unsafe class LinuxSurface : ISurface
{
    private const int ClickMs = 400;      // GTK's double click time, as X has no system setting
    private const double ClickDistance = 4.0;
    private const int EdgeDip = 6;        // the edge a frameless window resizes from, as Windows' is
    private const int LookupBytes = 256;
    private const int ShmCreate = 0x200;  // IPC_CREAT
    private const int ShmMode = 0x180;    // 0600

    /// <summary>What the pointer reports while a button is held, wherever it goes.</summary>
    private const uint GrabEvents = unchecked((uint)(EventMask.ButtonPress | EventMask.ButtonRelease | EventMask.PointerMotion | EventMask.ButtonMotion));

    private readonly LinuxWindow _window;
    private readonly LinuxBackend _backend;
    private readonly double _scale;
    private readonly SurfaceEvent _ev = new();
    private readonly bool[] _keysDown = new bool[256]; // X's key codes

    private bool _frameWanted;
    private bool _drawn;     // the content's first frame reached the surface
    private bool _gpu;       // a GPU renderer presents into the window
    private bool _disposed;

    // The image a frame drawn in memory goes on the window with.
    private nint _image;     // XImage*
    private nint _gc;
    private XShmSegmentInfo* _shm; // where Xlib keeps the shared memory's segment: it must not move
    private bool _shmAttached, _shmBusy, _shmUnavailable;
    private void* _memory;   // the image's pixels, where the server cannot read them in shared memory
    private int _imageWidth, _imageHeight;
    private bool _imageFailed;

    // The pointer.
    private uint _buttons;   // X's buttons held, one bit each
    private int _clicks, _clickButton;
    private uint _clickTime;
    private double _clickX, _clickY;
    private Cursor _cursor = Cursor.Default;
    private int _edge; // the edge of a frameless window the pointer is on: _NET_WM_MOVERESIZE's direction and one, or 0

    // The keyboard and the input method.
    private nint _ic;
    private bool _imeActive; // a text input has the keyboard
    private int _spotX = -1, _spotY = -1;
    private int _group;      // the group of the key map, as the last key event's state told it

    internal LinuxSurface(LinuxWindow window)
    {
        _window = window;
        _backend = window.Backend;
        _scale = window.Scale;
        if (_backend.InputMethod != 0)
        {
            _ic = Xlib.CreateInputContext(_backend.InputMethod, 0, window.Handle);
        }
    }

    /// <summary>Tells that the content's first frame reached the surface.</summary>
    internal bool Drawn => _drawn;

    /// <summary>Tells whether frames go on the window from shared memory:
    /// the server has MIT-SHM, and attaches the memory.</summary>
    internal bool UsesSharedMemory => _shmAttached;

    public SurfaceNative Native
    {
        get
        {
            // A GPU renderer draws from now on: a swap chain presents to the
            // window, and the image lets go of it.
            _gpu = true;
            FreeImage();
            return new SurfaceNative { XlibDisplay = _backend.Display, XlibWindow = _window.Handle };
        }
    }

    public bool BeginFileDrag(IReadOnlyList<string> paths) => !_disposed && _window.BeginFileDrag(paths);

    public SurfaceSize Size()
    {
        return _disposed
            ? new SurfaceSize(1, 1, 1)
            : new SurfaceSize(Math.Max(1, _window.PixelWidth) / _scale, Math.Max(1, _window.PixelHeight) / _scale, _scale);
    }

    /// <summary>Asks for a frame: it comes at the display's next refresh.
    /// Requests made before it comes coalesce.</summary>
    public void RequestFrame()
    {
        if (_disposed || _frameWanted)
        {
            return;
        }
        _frameWanted = true;
        if (_backend.IsMainThread)
        {
            _backend.WantFrame(this);
        }
        else
        {
            _backend.Post(() =>
            {
                if (!_disposed && _frameWanted)
                {
                    _backend.WantFrame(this);
                }
            });
        }
    }

    internal void DeliverFrame()
    {
        if (!_frameWanted || _disposed)
        {
            return;
        }
        _frameWanted = false;
        Send(SurfaceEventKind.Frame, paced: true);
    }

    public double RefreshRate() => _backend.RefreshRate;

    /// <summary>Notifies that a GPU renderer presented a frame, which shows a
    /// window that waited for one.</summary>
    public void MarkPresented()
    {
        _drawn = true;
        _window.FrameShown();
    }

    public void PresentPixels(ReadOnlySpan<byte> pixels, int stride, int width, int height)
    {
        if (_disposed || width <= 0 || height <= 0 || pixels.Length < stride * (height - 1) + width * 4)
        {
            return;
        }
        EnsureImage(width, height);
        if (_image == 0)
        {
            return;
        }
        // The pixels are BGRA, the order a 24-bit X image takes them in: the
        // alpha byte is not shown.
        WaitForRead();
        XImage* image = (XImage*)_image;
        fixed (byte* source = pixels)
        {
            for (int row = 0; row < height; row++)
            {
                Buffer.MemoryCopy(source + row * stride, image->Data + row * image->BytesPerLine, width * 4, width * 4);
            }
        }
        _drawn = true;
        Put();
        // A window that is to show shows now that a frame is in it.
        _window.FrameShown();
    }

    public void SetTextInput(in TextInputState state)
    {
        _imeActive = state.Active && !state.Secure;
        if (!_imeActive || _ic == 0)
        {
            return;
        }
        // The input method puts its preedit and its candidates by the caret.
        int x = (int)Math.Round(state.Caret.X * _scale);
        int y = (int)Math.Round((state.Caret.Y + state.Caret.H) * _scale);
        if (x == _spotX && y == _spotY)
        {
            return;
        }
        _spotX = x;
        _spotY = y;
        _ = Xlib.SetInputSpot(_ic, new XPoint { X = (short)x, Y = (short)y });
    }

    public void SetCursor(Cursor cursor)
    {
        if (cursor == _cursor)
        {
            return;
        }
        _cursor = cursor;
        ShowCursor();
    }

    private void ShowCursor()
    {
        if (!_disposed)
        {
            // Over the edge of a frameless window the pointer resizes, whatever the content asks for.
            Cursor shape = _edge == 0 ? _cursor : EdgeCursor(_edge);
            Xlib.XDefineCursor(_backend.Display, _window.Handle, _backend.Cursors.For(shape));
        }
    }

    /// <summary>How the pointer looks on an edge: it shows which way the edge moves.</summary>
    private static Cursor EdgeCursor(int edge) => edge switch
    {
        1 or 5 => Cursor.ResizeNWSE,
        3 or 7 => Cursor.ResizeNESW,
        2 or 6 => Cursor.ResizeNS,
        _ => Cursor.ResizeEW,
    };

    /// <summary>Puts the last frame drawn in memory in the window again: it
    /// shows, or the server lost its pixels and asks for them (Expose).</summary>
    internal void Redraw()
    {
        if (!_disposed && _drawn && !_gpu && _image != 0 && _window.Mapped)
        {
            Put();
        }
    }

    internal void Resized() => _edge = 0;

    /// <summary>Draws a frame at once, as the window is resized, so the
    /// content follows it: the frame the content asked for as it learned the size.</summary>
    internal void DrawNow()
    {
        if (!_window.Closed)
        {
            DeliverFrame();
        }
    }

    internal void Focus(bool focused)
    {
        if (_ic != 0)
        {
            if (focused)
            {
                Xlib.XSetICFocus(_ic);
            }
            else
            {
                Xlib.XUnsetICFocus(_ic);
            }
        }
        if (!focused)
        {
            // Every button and key held is let go of, as nothing will release them.
            Array.Clear(_keysDown);
            if (_buttons != 0)
            {
                _buttons = 0;
                Xlib.XUngrabPointer(_backend.Display, 0);
                SendSimple(SurfaceEventKind.PointerCancel);
            }
        }
        SendSimple(focused ? SurfaceEventKind.Focus : SurfaceEventKind.Blur);
    }

    internal bool SendSimple(SurfaceEventKind kind)
    {
        if (_window.Closed)
        {
            return false;
        }
        _ev.Reset();
        _ev.Kind = kind;
        return _window.Handler.SurfaceEvent(_ev);
    }

    private bool Send(SurfaceEventKind kind, bool paced)
    {
        if (_window.Closed)
        {
            return false;
        }
        _ev.Reset();
        _ev.Kind = kind;
        _ev.Paced = paced;
        return _window.Handler.SurfaceEvent(_ev);
    }

    // ---- Images ----

    /// <summary>Makes the image a frame of this size goes on the window with:
    /// in shared memory where the server reads it there, in this process's
    /// memory where it does not.</summary>
    private void EnsureImage(int width, int height)
    {
        if (_image != 0 && _imageWidth == width && _imageHeight == height)
        {
            return;
        }
        FreeImage();
        if (_gc == 0)
        {
            _gc = Xlib.XCreateGC(_backend.Display, _window.Handle, 0, null);
        }
        _imageWidth = width;
        _imageHeight = height;
        nint display = _backend.Display;
        if (!_shmUnavailable && MakeSharedImage(width, height))
        {
            return;
        }
        XImage* image = Xlib.XCreateImage(display, 0, (uint)_backend.Depth, ImageFormat.ZPixmap, 0, null, (uint)width, (uint)height, 32, 0);
        if (image == null)
        {
            FailImage();
            return;
        }
        // The pixels are Luno's: Xlib is told of them, and does not free them.
        _memory = NativeMemory.AllocZeroed((nuint)image->BytesPerLine * (nuint)height);
        image->Data = (byte*)_memory;
        _image = (nint)image;
    }

    /// <summary>Makes the image in a shared memory segment, which the server
    /// is attached to: false where it cannot, and is not to be asked again.</summary>
    private bool MakeSharedImage(int width, int height)
    {
        nint display = _backend.Display;
        if (!XShm.Available(display))
        {
            _shmUnavailable = true;
            return false;
        }
        _shm = (XShmSegmentInfo*)NativeMemory.AllocZeroed((nuint)sizeof(XShmSegmentInfo));
        XImage* image = XShm.XShmCreateImage(display, 0, (uint)_backend.Depth, ImageFormat.ZPixmap, null, _shm, (uint)width, (uint)height);
        if (image == null)
        {
            NativeMemory.Free(_shm);
            _shm = null;
            _shmUnavailable = true;
            return false;
        }
        // The segment goes away once nothing maps it, whatever happens to this process.
        _shm->Id = LibC.ShmGet(0, (nuint)(image->BytesPerLine * height), ShmCreate | ShmMode);
        _shm->Address = _shm->Id < 0 ? 0 : (nint)LibC.ShmAt(_shm->Id, null, 0);
        if (_shm->Address == -1)
        {
            _shm->Address = 0;
        }
        bool attached = false;
        if (_shm->Address != 0)
        {
            _ = LibC.ShmControl(_shm->Id, ShmControl.RemoveId, null);
            image->Data = (byte*)_shm->Address;
            // The server may not read this process's shared memory, as between WSL's distros.
            attached = !_backend.Trap(() => XShm.XShmAttach(display, _shm));
            if (!attached)
            {
                _backend.Trap(() => XShm.XShmDetach(display, _shm));
            }
        }
        if (attached)
        {
            _shmAttached = true;
            _image = (nint)image;
            return true;
        }
        image->Data = null;
        image->ObData = 0;
        _ = image->Destroy(image);
        FreeSegment();
        _shmUnavailable = true; // no use asking this display again
        return false;
    }

    /// <summary>Frees the shared memory segment, which nothing maps any more.</summary>
    private void FreeSegment()
    {
        if (_shm == null)
        {
            return;
        }
        if (_shm->Address != 0)
        {
            _ = LibC.ShmDt((void*)_shm->Address);
            _shm->Address = 0;
        }
        if (_shm->Id >= 0)
        {
            _ = LibC.ShmControl(_shm->Id, ShmControl.RemoveId, null);
            _shm->Id = -1;
        }
    }

    private void FailImage()
    {
        if (!_imageFailed)
        {
            _imageFailed = true;
            Console.Error.WriteLine($"luno: native UI shows nothing: cannot make the image of a {_imageWidth}x{_imageHeight} frame");
        }
    }

    /// <summary>Waits for the server to finish reading the frame in shared
    /// memory, which the next one overwrites. It has by the time the next one
    /// comes: asking is one round trip.</summary>
    private void WaitForRead()
    {
        if (_shmBusy)
        {
            _shmBusy = false;
            Xlib.XSync(_backend.Display, 0);
        }
    }

    private void Put()
    {
        WaitForRead();
        nint display = _backend.Display;
        XImage* image = (XImage*)_image;
        if (_shmAttached)
        {
            _shmBusy = true;
            _ = XShm.XShmPutImage(display, _window.Handle, _gc, image, 0, 0, 0, 0, (uint)_imageWidth, (uint)_imageHeight, 0);
        }
        else
        {
            _ = Xlib.XPutImage(display, _window.Handle, _gc, image, 0, 0, 0, 0, (uint)_imageWidth, (uint)_imageHeight);
        }
    }

    private void FreeImage()
    {
        if (_image == 0)
        {
            return;
        }
        nint display = _backend.Display;
        XImage* image = (XImage*)_image;
        _image = 0;
        if (_shmAttached)
        {
            // The server lets go of the segment before it goes.
            WaitForRead();
            _ = XShm.XShmDetach(display, _shm);
            _shmAttached = false;
            Xlib.XSync(display, 0);
        }
        // The pixels are Luno's, and the segment is told of elsewhere.
        image->Data = null;
        image->ObData = 0;
        _ = image->Destroy(image);
        FreeSegment();
        if (_shm != null)
        {
            NativeMemory.Free(_shm);
            _shm = null;
        }
        if (_memory != null)
        {
            NativeMemory.Free(_memory);
            _memory = null;
        }
        _shmBusy = false;
    }

    // ---- Input ----

    /// <summary>Takes an event of the window that is its content's input.</summary>
    public void Event(XEvent ev)
    {
        switch (ev.Type)
        {
            case Ev.KeyPress:
                OnKey(ev, pressed: true);
                break;
            case Ev.KeyRelease:
                OnKey(ev, pressed: false);
                break;
            case Ev.ButtonPress:
                OnButton(ev, pressed: true);
                break;
            case Ev.ButtonRelease:
                OnButton(ev, pressed: false);
                break;
            case Ev.MotionNotify:
                OnMove(ev);
                break;
            case Ev.EnterNotify:
                // The pointer arrives where it is: the content learns where.
                if (ev.Mode == NotifyMode.Normal)
                {
                    OnMove(ev);
                }
                break;
            case Ev.LeaveNotify:
                if (ev.Mode == NotifyMode.Normal && _buttons == 0)
                {
                    SendSimple(SurfaceEventKind.PointerLeave);
                }
                break;
            case Ev.Expose:
                // A region comes as several events: the last draws it once.
                if (ev.Count == 0)
                {
                    Exposed();
                }
                break;
            case Ev.MappingNotify:
                if (ev.MappingRequest != Mapping.Modifier)
                {
                    Xlib.XRefreshKeyboardMapping(&ev);
                }
                break;
        }
    }

    private void Exposed()
    {
        if (!_drawn || _gpu)
        {
            // Nothing is in the window that a swap chain did not put there: ask for a frame.
            RequestFrame();
        }
        else
        {
            Redraw();
        }
    }

    private void OnKey(XEvent ev, bool pressed)
    {
        int keycode = (int)ev.Detail;
        if (keycode >= _keysDown.Length)
        {
            return;
        }
        // The input method takes the keys of what is being composed, while a text input has the keyboard.
        if (_imeActive && _ic != 0 && Xlib.XFilterEvent(&ev, _window.Handle) != 0)
        {
            return;
        }
        bool repeat = pressed && _keysDown[keycode];
        _keysDown[keycode] = pressed;

        // The event's state tells the group of the key map: what layout switching left.
        _group = XKeyMap.GroupOf(ev.State);
        long keysym = Keysym(ev);
        Modifiers mods = XKeyMap.TranslateModifiers(ev.State);
        if (XKeyMap.IsModifier(keysym))
        {
            _ev.Reset();
            _ev.Kind = SurfaceEventKind.ModifiersChanged;
            _ev.Mods = mods;
            _window.Handler.SurfaceEvent(_ev);
            return;
        }
        Key key = XKeyMap.TranslateKeysym(keysym);
        Key physical = XKeyMap.PhysicalKey(keycode);
        if (key == Key.Unknown && physical == Key.Unknown)
        {
            return;
        }
        _ev.Reset();
        _ev.Kind = pressed ? SurfaceEventKind.KeyPressed : SurfaceEventKind.KeyReleased;
        _ev.Key = key;
        _ev.PhysicalKey = physical;
        _ev.Mods = mods;
        _ev.Repeat = repeat;
        _window.Handler.SurfaceEvent(_ev);

        // The characters a key types follow its press, as WM_CHAR follows
        // WM_KEYDOWN: an input method commits what it composed.
        if (pressed && Text(ev, keysym) is { } text)
        {
            _ev.Reset();
            _ev.Kind = SurfaceEventKind.TextInput;
            _ev.Text = text;
            _window.Handler.SurfaceEvent(_ev);
        }
    }

    /// <summary>The keysym of a key event: the key's in the active group of
    /// the key map, at its shifted level with Shift, and with Caps Lock for
    /// the letters Caps Lock uppercases.</summary>
    private long Keysym(XEvent ev)
    {
        byte keycode = (byte)ev.Detail;
        long lower = Xlib.XkbKeycodeToKeysym(_backend.Display, keycode, _group, 0);
        long upper = Xlib.XkbKeycodeToKeysym(_backend.Display, keycode, _group, 1);
        bool shift = (ev.State & InputState.Shift) != 0;
        bool locked = (ev.State & InputState.Lock) != 0 && lower is >= 'a' and <= 'z' && upper == lower - ('a' - 'A');
        return shift != locked ? upper : lower;
    }

    /// <summary>The characters a key types, or null for a key that types none:
    /// a control key, whose key the content was told of.</summary>
    private string? Text(XEvent ev, long keysym)
    {
        string? text;
        if (_imeActive && _ic != 0)
        {
            // The input method composes what it is given, and commits the result as UTF-8.
            byte* buffer = stackalloc byte[LookupBytes];
            nint symbol = 0;
            int status = 0;
            XKeyEvent key = default;
            Buffer.MemoryCopy(&ev, &key, sizeof(XKeyEvent), sizeof(XKeyEvent));
            int count = Xlib.Xutf8LookupString(_ic, &key, buffer, LookupBytes, &symbol, &status);
            if (count <= 0 || count >= LookupBytes)
            {
                return null;
            }
            text = Encoding.UTF8.GetString(buffer, count);
        }
        else
        {
            text = XKeyMap.TextForKeysym(keysym);
        }
        return text is { Length: > 0 } && text[0] is >= (char)0x20 and not (char)0x7f ? text : null;
    }

    private void OnMove(XEvent ev)
    {
        // On the edge of a frameless window the pointer shows how the edge resizes.
        int edge = _window.IsFrameless && _window.IsResizable && !_window.IsMaximized
            ? EdgeAt(ev.X, ev.Y)
            : 0;
        if (edge != _edge)
        {
            _edge = edge;
            ShowCursor();
        }
        SendPointer(SurfaceEventKind.PointerMove, ev.X / _scale, ev.Y / _scale, 0, 0, ev.State);
    }

    /// <summary>The edge of a frameless window a point in pixels is on: the
    /// top left corner, the top, the top right corner, the right, and so on
    /// round the window, counted from one; 0 away from the edges.</summary>
    private int EdgeAt(int x, int y)
    {
        int border = Math.Max(4, (int)Math.Round(EdgeDip * _scale));
        bool left = x < border, right = x >= _window.PixelWidth - border;
        bool top = y < border, bottom = y >= _window.PixelHeight - border;
        if (top && left) return 1;
        if (top) return 2;
        if (top && right) return 3;
        if (right) return 4;
        if (bottom && right) return 5;
        if (bottom) return 6;
        if (bottom && left) return 7;
        return left ? 8 : 0;
    }

    private void OnButton(XEvent ev, bool pressed)
    {
        uint button = ev.Detail;
        double x = ev.X / _scale, y = ev.Y / _scale;
        if (button is >= (uint)Wheel.Up and <= (uint)Wheel.Right)
        {
            // The wheel is four buttons: a notch of it scrolls.
            if (pressed)
            {
                Scroll(ev, x, y, button);
            }
            return;
        }
        if (button is < 1 or > 3)
        {
            return;
        }
        if (!pressed)
        {
            _buttons &= ~(1u << (int)button);
            if (_buttons == 0)
            {
                Xlib.XUngrabPointer(_backend.Display, 0);
            }
            SendPointer(SurfaceEventKind.PointerUp, x, y, LunoButton(button), _clicks, ev.State);
            return;
        }
        if (_edge != 0)
        {
            // An edge of a frameless window resizes it, as a frame's edge does.
            _window.BeginEdgeResize(_edge - 1, (int)button, ev.XRoot, ev.YRoot);
            return;
        }
        // While a button is held the pointer stays with the window, so a drag goes on outside it.
        if (_buttons == 0)
        {
            Xlib.XGrabPointer(_backend.Display, _window.Handle, 0, GrabEvents, GrabMode.Async, GrabMode.Async, 0, 0, 0);
        }
        _buttons |= 1u << (int)button;
        // Presses that follow each other quickly, at the same place, count as clicks.
        bool again = button == _clickButton
            && ev.Time - _clickTime <= ClickMs
            && Math.Abs(x - _clickX) <= ClickDistance
            && Math.Abs(y - _clickY) <= ClickDistance;
        _clicks = again ? _clicks + 1 : 1;
        _clickButton = (int)button;
        _clickTime = (uint)ev.Time;
        _clickX = x;
        _clickY = y;
        SendPointer(SurfaceEventKind.PointerDown, x, y, LunoButton(button), _clicks, ev.State);
    }

    private void Scroll(XEvent ev, double x, double y, uint wheel)
    {
        double step = Wheel.Step;
        (double dx, double dy) = wheel switch
        {
            Wheel.Up => (0.0, -step), // as on Windows, a notch up scrolls the view up the content
            Wheel.Down => (0.0, step),
            Wheel.Left => (-step, 0.0),
            _ => (step, 0.0),
        };
        if (_window.Closed)
        {
            return;
        }
        _ev.Reset();
        _ev.Kind = SurfaceEventKind.PointerScroll;
        _ev.X = x;
        _ev.Y = y;
        _ev.DX = dx;
        _ev.DY = dy;
        _ev.Pointer = PointerKind.Mouse;
        _ev.Mods = XKeyMap.TranslateModifiers(ev.State);
        _window.Handler.SurfaceEvent(_ev);
    }

    private void SendPointer(SurfaceEventKind kind, double x, double y, int button, int clicks, uint state)
    {
        if (_window.Closed)
        {
            return;
        }
        _ev.Reset();
        _ev.Kind = kind;
        _ev.X = x;
        _ev.Y = y;
        _ev.Button = button;
        _ev.Clicks = clicks;
        _ev.Pointer = PointerKind.Mouse;
        _ev.Mods = XKeyMap.TranslateModifiers(state);
        _window.Handler.SurfaceEvent(_ev);
    }

    /// <summary>X's buttons are left, middle and right; Luno's are the
    /// primary, the secondary and the middle.</summary>
    private static int LunoButton(uint button) => button switch
    {
        1 => 0,
        3 => 1,
        _ => 2,
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _frameWanted = false;
        if (_buttons != 0)
        {
            _buttons = 0;
            Xlib.XUngrabPointer(_backend.Display, 0);
        }
        FreeImage();
        if (_gc != 0)
        {
            Xlib.XFreeGC(_backend.Display, _gc);
            _gc = 0;
        }
        if (_ic != 0)
        {
            Xlib.XDestroyIC(_ic);
            _ic = 0;
        }
    }
}
