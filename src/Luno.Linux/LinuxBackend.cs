// The Linux (X11) backend. The event loop polls the connection to the X server
// together with a wake pipe, which is how other threads wake it: the loop
// never spins, and frames reach the content no faster than the display
// refreshes. Windows, the clipboard's owner window and tray icons each take
// the events of their own window.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading;
using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>What takes the events of a window the backend made.</summary>
internal interface IXEventSink
{
    void Event(XEvent ev);
}

/// <summary>The Linux (X11) implementation of <see cref="IBackend"/>.</summary>
public sealed unsafe class LinuxBackend : IBackend, IDisposable
{
    /// <summary>The platform's name.</summary>
    public string Name => "linux";

    public PlatformCapabilities Capabilities => _display == 0 || _disposed ? default : new()
    {
        Clipboard = true,
        FileClipboard = true,
        FileDragSource = true,
        FileDialogs = LinuxFileDialogs.IsSupported,
        TrayIcon = Xlib.XGetSelectionOwner(_display, Atoms.NetSystemTray) != 0,
        Notifications = Notifications.IsSupported,
        NativeImageDecoding = GdkPixbuf.Available,
        HarfBuzz = HarfBuzz.Present,
        FriBidi = FriBidi.Present,
        XShm = XShm.Available(_display),
    };

    private static LinuxBackend? _current;

    // What an X error trap keeps: whether the server refused the request.
    private static int _trapDepth;
    private static bool _trapFailed;

    private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
    private readonly object _postedGate = new();
    private readonly List<Action> _posted = [];
    private readonly Dictionary<nint, IXEventSink> _clients = [];
    private readonly List<LinuxSurface> _frames = []; // the surfaces that asked for a frame
    private readonly List<(double Due, Action Run)> _timers = [];
    private readonly List<XEvent> _held = []; // what came while a handler waited for the server, and was other windows'
    private readonly long _started = Stopwatch.GetTimestamp();

    private AppHandler _handler = null!;
    private string _appName = "Luno";
    private nint _display;
    private int _screen;
    private nint _root;
    private int _fd = -1;
    private int _wakeRead = -1;
    private int _wakeWrite = -1;
    private int _randrEvent; // the type of RandR's screen change events, 0 without RandR
    private nint _im;        // the input method, 0 without a locale Xlib can run in
    private double _scale = 1.0;
    private double _frameIntervalMs = 1000.0 / 60.0;
    private double _lastFrameMs = -1e9;
    private bool _running;
    private bool _disposed;
    private int _quit;
    private int _signaled;
    private delegate* unmanaged[Cdecl]<nint, int> _previousIoErrorHandler;
    private delegate* unmanaged[Cdecl]<nint, XErrorEvent*, int> _previousErrorHandler; // what another connection's errors go to
    private readonly bool _trace = Environment.GetEnvironmentVariable("LUNO_X11_TRACE") is { Length: > 0 };
    private readonly Dictionary<nint, string> _atomNames = []; // for the trace

    // The exception a handler threw inside the loop, which Run rethrows.
    private ExceptionDispatchInfo? _pending;
    private LinuxTheme? _theme;
    private int _themeRefreshQueued;
    private X11Clipboard? _clipboard;
    private IFileDialogs? _fileDialogs;
    private INotificationCenter? _notifications;
    private LinuxAppIcon? _appIcon;
    private IImageDecoder? _imageDecoder;

    /// <summary>The backend whose windows are on screen.</summary>
    internal static LinuxBackend? Current => _current;

    public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;

    public ITheme Theme => _theme ??= new LinuxTheme();
    public IClipboard Clipboard => ClipboardSink;
    public IFileDialogs FileDialogs => _fileDialogs ??= new LinuxFileDialogs();
    public INotificationCenter Notifications => _notifications ??= new LinuxNotificationCenter();
    public IAppIcon AppIcon => _appIcon ??= new LinuxAppIcon(this);
    public IImageDecoder ImageDecoder => _imageDecoder ??= new LinuxImageDecoder();

    /// <summary>The clipboard, which takes the selection events of the windows.</summary>
    internal X11Clipboard ClipboardSink => _clipboard ??= new X11Clipboard(this);

    internal nint Display => _display;
    internal int Screen => _screen;
    internal nint Root => _root;

    /// <summary>The depth of the root window's visual, which the windows are made with.</summary>
    internal int Depth { get; private set; }

    internal Atoms Atoms { get; private set; } = null!;
    internal X11Cursors Cursors { get; private set; } = null!;
    internal double Scale => _scale;
    internal string AppName => _appName;

    /// <summary>The app's icon, when the app set one: windows made after it are given it.</summary>
    internal LinuxAppIcon? ActiveAppIcon => _appIcon;

    /// <summary>The app's windows that are open.</summary>
    internal LinuxWindow[] Windows()
    {
        var windows = new List<LinuxWindow>(_clients.Count);
        foreach (IXEventSink client in _clients.Values)
        {
            if (client is LinuxWindow window)
            {
                windows.Add(window);
            }
        }
        return [.. windows];
    }

    /// <summary>The input method, which the surfaces make their input contexts
    /// with: 0 where Xlib has none.</summary>
    internal nint InputMethod => _im;

    /// <summary>How many times a second the screen refreshes, or 0 when unknown.</summary>
    internal int RefreshRate { get; private set; }

    /// <summary>Whether a window manager runs: one takes the keyboard and the
    /// state a window asks for; without one the backend does, for its windows.</summary>
    internal bool HasWindowManager { get; private set; }

    /// <summary>Milliseconds since the backend was made, as its clock counts them.</summary>
    internal double Now => Stopwatch.GetElapsedTime(_started).TotalMilliseconds;

    /// <summary>Whether the trace is on: what only the trace needs is not found where it is off.</summary>
    internal bool TraceWanted => _trace;

    /// <summary>Runs at each turn of a <see cref="WaitUntil"/>, while the loop
    /// waits for the server: what a test playing another client does then.</summary>
    internal Action? WhileWaiting { get; set; }

    /// <summary>How long one wait of a <see cref="WaitUntil"/> lasts at most
    /// while <see cref="WhileWaiting"/> is set: the other side has its turn
    /// again this soon.</summary>
    private const int TurnMs = 10;

    /// <summary>Waits, inside a handler, for the server to answer a request,
    /// until done says the answer came: a paste asks another client for text,
    /// and has nothing until it answers. Meanwhile the events of listen's
    /// windows are handled as the loop handles them, and no others are: those
    /// are kept for the loop, which takes them once the handler returns. With
    /// each turn runs <see cref="WhileWaiting"/>. Tells whether done held in
    /// time: false where it did not, or where the loop is not running.</summary>
    internal bool WaitUntil(IXEventSink listen, Func<bool> done, int timeoutMs)
    {
        double deadline = Now + timeoutMs;
        PollFd* fd = stackalloc PollFd[1];
        fd[0] = new PollFd { Fd = _fd, Events = PollEvents.In };
        while (_running && Volatile.Read(ref _quit) == 0)
        {
            if (done())
            {
                return true;
            }
            // Asking what the server sent sends what the app asked of it.
            Xlib.XFlush(_display);
            // What was asked may need another to answer first, as a paste
            // needs the selection's owner: it has its turn before the wait.
            WhileWaiting?.Invoke();
            if (done())
            {
                return true;
            }
            if (Xlib.XPending(_display) == 0)
            {
                int wait = (int)Math.Ceiling(deadline - Now);
                if (wait <= 0)
                {
                    break;
                }
                // What runs while waiting may be who answers, a test's client:
                // it is given its turn again soon, not when the answer was due.
                _ = LibC.Poll(fd, 1, WhileWaiting is null ? wait : Math.Min(wait, TurnMs));
            }
            while (Xlib.XPending(_display) > 0)
            {
                Xlib.XNextEvent(_display, out XEvent ev);
                if (_clients.TryGetValue(ev.Window, out IXEventSink? client) && ReferenceEquals(client, listen))
                {
                    Handle(ev);
                }
                else
                {
                    _held.Add(ev);
                }
            }
        }
        return done();
    }

    public void Init(AppHandler handler, AppOptions options)
    {
        NativeProbe.Require("libX11.so.6", nameof(Xlib.XOpenDisplay), nameof(Xlib.XCloseDisplay),
            nameof(Xlib.XSetErrorHandler), nameof(Xlib.XSetIOErrorHandler), nameof(Xlib.XGetSelectionOwner));
        _handler = handler;
        _appName = string.IsNullOrWhiteSpace(options.Name) ? "Luno" : options.Name;
        _display = Xlib.XOpenDisplay(null);
        if (_display == 0)
        {
            throw new InvalidOperationException(
                "luno: cannot open the X display. Run in a desktop session, or in WSL with WSLg, which sets DISPLAY.");
        }
        _current = this;
        _previousErrorHandler = Xlib.XSetErrorHandler(&OnError);
        _previousIoErrorHandler = Xlib.XSetIOErrorHandler(&OnIoError);
        try
        {
            InitializeDisplay();
            (_theme ??= new LinuxTheme()).StartWatching(QueueThemeCheck);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void InitializeDisplay()
    {
        _fd = Xlib.XConnectionNumber(_display);
        _screen = Xlib.XDefaultScreen(_display);
        _root = Xlib.XDefaultRootWindow(_display);
        Depth = Xlib.XDefaultDepth(_display, _screen);
        Atoms = new Atoms(_display, _screen);
        Cursors = new X11Cursors(this);
        _scale = FindScale();
        RefreshRate = XRandR.RefreshRate(_display, _root);
        _frameIntervalMs = 1000.0 / Math.Clamp(RefreshRate, 30, 360);
        _randrEvent = XRandR.Watch(_display, _root);
        // A window manager announces itself on the root window.
        HasWindowManager = XProperties.Words(_display, _root, Atoms.NetSupportingWmCheck).Length > 0;

        LibC.DescriptorPair? pipe = LibC.MakeWakePipe()
            ?? throw new InvalidOperationException("luno: cannot make the wake pipe");
        _wakeRead = pipe.Value.Read;
        _wakeWrite = pipe.Value.Write;
        _im = OpenInputMethod();
    }

    /// <summary>Runs the event loop until Quit: a handler's exception ends it,
    /// and is thrown here.</summary>
    public void Run()
    {
        _running = true;
        try
        {
            // Ready runs as the loop begins, before any window's frame.
            Post(_handler.Ready);
            while (_running && Volatile.Read(ref _quit) == 0)
            {
                Pump();
            }
            if (_pending is { } pending)
            {
                pending.Throw();
            }
        }
        finally
        {
            _running = false;
            Dispose();
        }
    }

    /// <summary>Ends the event loop: Run returns afterwards.</summary>
    public void Quit()
    {
        Volatile.Write(ref _quit, 1);
        Wake();
    }

    /// <summary>Wakes the event loop from any thread; calls coalesce.</summary>
    public void Signal()
    {
        if (Interlocked.CompareExchange(ref _signaled, 1, 0) != 0)
        {
            return;
        }
        Wake();
    }

    /// <summary>Runs an action on the main thread, from any thread.</summary>
    public void Post(Action action)
    {
        lock (_postedGate)
        {
            _posted.Add(action);
        }
        Wake();
    }

    public IWindow NewWindow(WindowOptions options, WindowHandler handler)
    {
        return new LinuxWindow(this, options, handler);
    }

    public ITrayIcon CreateTrayIcon(string tooltip, Action? onClick = null, Action? onRightClick = null)
    {
        return new LinuxTrayIcon(this, tooltip, onClick, onRightClick);
    }

    /// <summary>One turn of the event loop: what the server and the other
    /// threads asked for, then the frames and timers that are due, then wait.</summary>
    private void Pump()
    {
        // What came while a handler waited for the server's answer, and was
        // other windows': the loop takes it now, in its turn.
        if (_held.Count > 0)
        {
            XEvent[] held = [.. _held];
            _held.Clear();
            foreach (XEvent ev in held)
            {
                Handle(ev);
            }
        }

        // Asking what the server sent sends what the app asked of it.
        while (Xlib.XPending(_display) > 0)
        {
            Xlib.XNextEvent(_display, out XEvent ev);
            Handle(ev);
        }

        List<Action>? batch = null;
        lock (_postedGate)
        {
            if (_posted.Count > 0)
            {
                batch = [.. _posted];
                _posted.Clear();
            }
        }
        if (batch is not null)
        {
            for (int i = 0; i < batch.Count && _running; i++)
            {
                Guard(batch[i]);
            }
        }
        if (Interlocked.Exchange(ref _signaled, 0) != 0)
        {
            Guard(_handler.Dispatch);
        }
        RunTimers();
        DeliverFrames();
        Xlib.XFlush(_display);
        if (!_running || Volatile.Read(ref _quit) != 0)
        {
            return;
        }

        // Wait for the server, for a wake, or for the next frame.
        PollFd* fds = stackalloc PollFd[2];
        fds[0] = new PollFd { Fd = _fd, Events = PollEvents.In };
        fds[1] = new PollFd { Fd = _wakeRead, Events = PollEvents.In };
        _ = LibC.Poll(fds, 2, WaitMs());
        if ((fds[1].Revents & PollEvents.In) != 0)
        {
            LibC.Drain(_wakeRead);
        }
    }

    private void Handle(XEvent ev)
    {
        if (_trace)
        {
            Trace(ev);
        }
        try
        {
            if (_randrEvent != 0 && ev.Type == _randrEvent)
            {
                _handler.DisplaysChanged();
                return;
            }
            if (_clients.TryGetValue(ev.Window, out IXEventSink? client))
            {
                client.Event(ev);
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    /// <summary>Writes an event to the standard error as it comes: what a
    /// display and its window manager do, for finding what went wrong. The
    /// environment's LUNO_X11_TRACE turns it on.</summary>
    private void Trace(XEvent ev)
    {
        string name = ev.Type switch
        {
            Ev.KeyPress => "KeyPress",
            Ev.KeyRelease => "KeyRelease",
            Ev.ButtonPress => "ButtonPress",
            Ev.ButtonRelease => "ButtonRelease",
            Ev.MotionNotify => "MotionNotify",
            Ev.EnterNotify => "EnterNotify",
            Ev.LeaveNotify => "LeaveNotify",
            Ev.FocusIn => "FocusIn",
            Ev.FocusOut => "FocusOut",
            Ev.KeymapNotify => "KeymapNotify",
            Ev.Expose => "Expose",
            Ev.VisibilityNotify => "VisibilityNotify",
            Ev.DestroyNotify => "DestroyNotify",
            Ev.UnmapNotify => "UnmapNotify",
            Ev.MapNotify => "MapNotify",
            Ev.ReparentNotify => "ReparentNotify",
            Ev.ConfigureNotify => "ConfigureNotify",
            Ev.PropertyNotify => "PropertyNotify",
            Ev.SelectionClear => "SelectionClear",
            Ev.SelectionRequest => "SelectionRequest",
            Ev.SelectionNotify => "SelectionNotify",
            Ev.ClientMessage => "ClientMessage",
            Ev.MappingNotify => "MappingNotify",
            _ => $"event {ev.Type}",
        };
        string what = ev.Type switch
        {
            Ev.ConfigureNotify => $" window {ev.ConfigureWindow:x} at {ev.ConfigureX},{ev.ConfigureY} {ev.ConfigureWidth}x{ev.ConfigureHeight}",
            Ev.PropertyNotify => $" window {ev.Window:x} {AtomName(ev.Atom)} {(ev.PropertyState == 0 ? "changed" : "deleted")}",
            Ev.ClientMessage => $" window {ev.Window:x} type {AtomName(ev.MessageType)}",
            Ev.UnmapNotify or Ev.MapNotify or Ev.DestroyNotify => $" window {ev.ChangeWindow:x} reported on {ev.Window:x}",
            Ev.Expose => $" window {ev.Window:x} {ev.Width}x{ev.Height}, {ev.Count} follow",
            Ev.FocusIn or Ev.FocusOut => $" window {ev.Window:x} mode {ev.FocusMode}",
            _ => $" window {ev.Window:x}",
        };
        Trace($"{name}{(ev.SendEvent != 0 ? " (sent)" : string.Empty)}{what}");
    }

    /// <summary>Writes a line to the standard error with the trace: what the
    /// backend does with a window.</summary>
    internal void Trace(string what)
    {
        if (_trace)
        {
            Console.Error.WriteLine($"luno: {Now,8:F1} ms {what}");
        }
    }

    /// <summary>An atom's name, as the server knows it: for the trace.</summary>
    private string AtomName(nint atom)
    {
        if (!_atomNames.TryGetValue(atom, out string? name))
        {
            byte* text = Xlib.XGetAtomName(_display, atom);
            name = text == null ? atom.ToString() : Marshal.PtrToStringUTF8((nint)text) ?? atom.ToString();
            if (text != null)
            {
                Xlib.XFree(text);
            }
            _atomNames[atom] = name;
        }
        return name;
    }

    private void RunTimers()
    {
        double now = Now;
        // What a timer runs may make or cancel timers, which moves the rest
        // in the list: each step looks where the loop has come to afresh.
        int i = _timers.Count - 1;
        while (i >= 0 && _running)
        {
            if (i >= _timers.Count)
            {
                i--;
                continue;
            }
            (double due, Action run) = _timers[i];
            if (due <= now)
            {
                _timers.RemoveAt(i);
                Guard(run);
            }
            i--;
        }
    }

    /// <summary>Hands the surfaces that asked for a frame one, when the
    /// display's refresh allows another: a surface may ask again as its frame
    /// draws, and then waits for the next one.</summary>
    private void DeliverFrames()
    {
        if (_frames.Count == 0)
        {
            return;
        }
        double now = Now;
        if (now - _lastFrameMs < _frameIntervalMs - 0.5)
        {
            return;
        }
        _lastFrameMs = now;
        int count = _frames.Count;
        for (int i = 0; i < count && _running; i++)
        {
            LinuxSurface surface = _frames[0];
            _frames.RemoveAt(0);
            surface.DeliverFrame();
        }
    }

    /// <summary>How long to wait at most: until the next frame or timer, or
    /// -1 for until the server or another thread has something.</summary>
    private int WaitMs()
    {
        double wait = double.MaxValue;
        if (_frames.Count > 0)
        {
            wait = Math.Max(0.0, _frameIntervalMs - (Now - _lastFrameMs));
        }
        for (int i = 0; i < _timers.Count; i++)
        {
            wait = Math.Min(wait, Math.Max(0.0, _timers[i].Due - Now));
        }
        return wait == double.MaxValue ? -1 : (int)Math.Ceiling(wait);
    }

    /// <summary>Runs an action of the app, whose exception ends the loop.</summary>
    private void Guard(Action run)
    {
        try
        {
            run();
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    /// <summary>Keeps the first exception a handler threw, for Run.</summary>
    private void Fail(Exception exception)
    {
        _pending ??= ExceptionDispatchInfo.Capture(exception);
        _running = false;
    }

    /// <summary>Writes a byte to the wake pipe, which the loop drains. The pipe
    /// is never full unless a wake is already waiting.</summary>
    private void Wake()
    {
        if (_wakeWrite >= 0)
        {
            LibC.Wake(_wakeWrite);
        }
    }

    /// <summary>Runs a request the server may refuse, and tells whether it
    /// did: its error stays out of the log, as the caller handles it.</summary>
    internal bool Trap(Action request)
    {
        _trapDepth++;
        _trapFailed = false;
        request();
        Xlib.XSync(_display, 0);
        _trapDepth--;
        return _trapFailed;
    }

    /// <summary>Runs an action on the main thread after delayMs. Timers are
    /// made and cancelled on the main thread.</summary>
    internal void Later(int delayMs, Action run)
    {
        _timers.Add((Now + Math.Max(0, delayMs), run));
    }

    /// <summary>Cancels the timers that would run an action.</summary>
    internal void Cancel(Action run)
    {
        for (int i = _timers.Count - 1; i >= 0; i--)
        {
            if (_timers[i].Run.Equals(run))
            {
                _timers.RemoveAt(i);
            }
        }
    }

    /// <summary>Queues a surface's frame: it comes at the next refresh.</summary>
    internal void WantFrame(LinuxSurface surface)
    {
        _frames.Add(surface);
    }

    internal bool IsRegistered(nint window) => _clients.ContainsKey(window);

    internal void Register(nint window, IXEventSink client) => _clients[window] = client;

    internal void Unregister(nint window) => _clients.Remove(window);

    /// <summary>Sends a message of a window manager protocol to the root
    /// window, where the window manager reads it.</summary>
    internal void SendToRoot(XEvent message)
    {
        Xlib.XSendEvent(_display, _root, 0, EventMask.ToWindowManager, &message);
        Xlib.XFlush(_display);
    }

    /// <summary>How many device pixels a DIP is, as the desktop's settings say:
    /// the Xft.dpi resource, or LUNO_SCALE where the app's environment sets it.</summary>
    private double FindScale()
    {
        string? forced = Environment.GetEnvironmentVariable("LUNO_SCALE");
        if (forced is { Length: > 0 }
            && double.TryParse(forced, NumberStyles.Float, CultureInfo.InvariantCulture, out double scale)
            && scale > 0)
        {
            return scale;
        }
        byte* dpiText = Xlib.XGetDefault(_display, "Xft", "dpi");
        string? dpiString = dpiText == null ? null : Marshal.PtrToStringUTF8((nint)dpiText);
        if (dpiString is not null
            && double.TryParse(dpiString, NumberStyles.Float, CultureInfo.InvariantCulture, out double dpi)
            && dpi > 0)
        {
            return Math.Max(1.0, dpi / 96.0);
        }
        return 1.0;
    }

    /// <summary>Opens the server's input method, which types through the
    /// keyboard layouts' dead keys and an input method server. 0 where Xlib
    /// has no input method for the locale.</summary>
    private nint OpenInputMethod()
    {
        // Xlib takes the locale of the environment: LC_ALL, LC_CTYPE, LANG.
        byte* empty = stackalloc byte[1];
        *empty = 0;
        _ = LibC.SetLocale(LocaleCategory.CharacterType, empty);
        if (Xlib.XSupportsLocale() == 0)
        {
            return 0;
        }
        _ = Xlib.XSetLocaleModifiers(string.Empty);
        return Xlib.XOpenIM(_display, 0, null, null);
    }

    /// <summary>Destroys what the backend made. It runs before the process
    /// exits, so that Xlib does not report the connection closing as an error.</summary>
    private void QueueThemeCheck()
    {
        if (_disposed || Interlocked.CompareExchange(ref _themeRefreshQueued, 1, 0) != 0) return;
        Post(() =>
        {
            Interlocked.Exchange(ref _themeRefreshQueued, 0);
            if (!_disposed && _theme?.Refresh() == true)
            {
                _handler.ThemeChanged();
            }
        });
    }

    public void Dispose()
    {
        if (_disposed || _display == 0 || !IsMainThread)
        {
            return;
        }
        _disposed = true;
        var clients = new IXEventSink[_clients.Count];
        ((ICollection<IXEventSink>)_clients.Values).CopyTo(clients, 0);
        for (int i = 0; i < clients.Length; i++)
        {
            (clients[i] as IDisposable)?.Dispose();
        }
        if (_im != 0)
        {
            Xlib.XCloseIM(_im);
            _im = 0;
        }
        Xlib.XCloseDisplay(_display);
        _display = 0;
        _fd = -1;
        _theme?.Dispose();
        if (_wakeRead >= 0)
        {
            LibC.CloseFd(_wakeRead);
            LibC.CloseFd(_wakeWrite);
            _wakeRead = _wakeWrite = -1;
        }
        if (ReferenceEquals(_current, this))
        {
            Xlib.XSetErrorHandler(_previousErrorHandler);
            Xlib.XSetIOErrorHandler(_previousIoErrorHandler);
            _current = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnError(nint display, XErrorEvent* error)
    {
        LinuxBackend? backend = _current;
        if (backend is null)
        {
            return 0;
        }
        // Xlib has an error handler for a process, not for a connection: what
        // another connection asked goes to the handler it had.
        if (display != backend._display)
        {
            return backend._previousErrorHandler != null ? backend._previousErrorHandler(display, error) : 0;
        }
        if (Volatile.Read(ref _trapDepth) > 0)
        {
            _trapFailed = true;
            return 0;
        }
        string what = error->ErrorCode switch
        {
            XErrorCode.Window => "a window is gone",
            XErrorCode.Access => "another client has the access",
            XErrorCode.Match => "a mismatch of visual or value",
            XErrorCode.Value => "a value is out of range",
            XErrorCode.Alloc => "out of memory",
            _ => "error " + error->ErrorCode,
        };
        Console.Error.WriteLine($"luno: the X server refused a request ({what}, request {error->RequestCode}.{error->MinorCode}, resource {error->ResourceId:x})");
        if (backend._trace)
        {
            // What asked of the server: as the request went out, or as the
            // loop read the answer.
            Console.Error.WriteLine(new StackTrace(1, true));
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnIoError(nint display)
    {
        Console.Error.WriteLine("luno: lost the connection to the X server.");
        return 0; // Xlib ends the process once this returns.
    }
}
