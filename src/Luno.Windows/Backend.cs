// The Windows backend. A window procedure handles the windows of every class;
// the windows are found by their HWND.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

/// <summary>The Windows (Win32) implementation of <see cref="IBackend"/>.</summary>
public sealed unsafe class WindowsBackend : IBackend, IDisposable
{
    /// <summary>The platform's name.</summary>
    public string Name => "windows";

    public PlatformCapabilities Capabilities => _appHwnd == 0 || _exiting ? default : new()
    {
        Clipboard = true,
        FileClipboard = true,
        FileDragSource = true,
        FileDialogs = true,
        TrayIcon = true,
        Notifications = Notifications.IsSupported,
        NativeImageDecoding = true,
        Accessibility = true,
    };

    private AppHandler _handler = null!;
    private nint _appHwnd; // the hidden window that takes the app's messages
    private bool _running;
    // exiting tells that the windows are destroyed with the default procedure alone.
    private bool _exiting;
    private int _signaled;
    private readonly object _postedGate = new();
    private List<Action>? _posted;

    // On-demand DwmFlush() VSync scheduler shared across all windows of this backend:
    // 0% CPU when idle; locks animations to the display's true hardware VSync edge (60/120/144/240/360Hz).
    private readonly List<Surface> _vsyncWaiting = [];
    private readonly List<Surface> _vsyncFire = [];
    private AutoResetEvent? _vsyncWake;
    private Thread? _vsyncThread;
    private volatile bool _vsyncStop;
    private volatile bool _vsyncArmed;
    private volatile bool _dwmUnavailable;

    // The exception a handler threw inside a window procedure, which Run rethrows.
    private ExceptionDispatchInfo? _pending;
    private ITheme? _theme;
    private IClipboard? _clipboard;
    private IFileDialogs? _fileDialogs;
    private Win32NotificationCenter? _notifications;
    private Win32AppIcon? _appIcon;
    private Win32ImageDecoder? _imageDecoder;
    private string _appName = "Luno";
    internal uint TaskbarButtonCreatedMsg;
    private uint _nextTrayId = 1;
    private readonly Dictionary<uint, Win32TrayIcon> _trayIcons = [];

    internal readonly Dictionary<nint, Window> Windows = [];
    internal readonly Dictionary<nint, Surface> Surfaces = [];
    internal readonly uint ThreadId = Win32.GetCurrentThreadId();

    internal const string AppClass = "LunoApp";
    internal const string WindowClass = "LunoWindow";
    internal const string SurfaceClass = "LunoSurface";

    private static WindowsBackend? _current;
    private static bool _classesRegistered;

    /// <summary>The backend whose windows are on screen.</summary>
    internal static WindowsBackend? Current => _current;

    public bool IsMainThread => Win32.GetCurrentThreadId() == ThreadId;

    public ITheme Theme => _theme ??= new Theme();

    public IClipboard Clipboard => _clipboard ??= new Win32Clipboard(() => _appHwnd);

    public IFileDialogs FileDialogs => _fileDialogs ??= new Win32FileDialogs();

    public INotificationCenter Notifications => _notifications ??= new Win32NotificationCenter(this, () => _appHwnd, () => _appName);

    public IAppIcon AppIcon => _appIcon ??= new Win32AppIcon(this);

    public IImageDecoder ImageDecoder => _imageDecoder ??= new Win32ImageDecoder();

    internal Win32AppIcon? ActiveAppIcon => _appIcon;

    public ITrayIcon CreateTrayIcon(string tooltip, Action? onClick = null, Action? onRightClick = null)
    {
        uint id = _nextTrayId++;
        var icon = new Win32TrayIcon(this, _appHwnd, id, tooltip, onClick, onRightClick);
        _trayIcons[id] = icon;
        return icon;
    }

    internal void RemoveTrayIcon(uint id) => _trayIcons.Remove(id);

    internal void ReapplyTrayIcons()
    {
        foreach (Win32TrayIcon tray in _trayIcons.Values)
        {
            tray.ReapplyAfterExplorerRestart();
        }
    }

    public void Init(AppHandler handler, AppOptions options)
    {
        _handler = handler;
        _appName = string.IsNullOrWhiteSpace(options.Name) ? "Luno" : options.Name;
        _current = this;
        Win32.CoInitializeEx(null, Ole.CoinitApartmentThreaded);
        // Fails when the process is already aware, as a manifest made it.
        Win32.SetProcessDpiAwarenessContext(DpiAwareness.PerMonitorV2);
        RegisterClasses();
        fixed (char* tbMsg = "TaskbarButtonCreated")
        {
            TaskbarButtonCreatedMsg = Win32.RegisterWindowMessageW(tbMsg);
        }
        fixed (char* name = AppClass)
        {
            _appHwnd = Win32.CreateWindow(0, name, null, Style.Overlapped, 0, 0, 0, 0, 0);
        }
        if (_appHwnd == 0)
        {
            throw new InvalidOperationException("luno: cannot create the application window");
        }
    }

    /// <summary>Runs the event loop until Quit: a handler's exception ends it,
    /// and is thrown here.</summary>
    public void Run()
    {
        _running = true;
        try
        {
            Win32.Post(_appHwnd, Msg.AppReady, 0, 0);
            if (_posted is { Count: > 0 })
            {
                Win32.Post(_appHwnd, Msg.AppRun, 0, 0);
            }
            while (Win32.GetMessage(out var message))
            {
                Win32.Dispatch(in message);
                if (_pending is { } pending)
                {
                    pending.Throw();
                }
            }
        }
        finally
        {
            _running = false;
            Dispose();
        }
    }

    /// <summary>Ends the event loop: Run returns afterwards. Safe to call from any thread (including Ctrl+C handlers).</summary>
    public void Quit()
    {
        if (!IsMainThread)
        {
            Post(() => Win32.PostQuitMessage(0));
            if (_appHwnd != 0 && _running)
            {
                Win32.Post(_appHwnd, Msg.AppRun, 0, 0);
            }
            return;
        }
        Win32.PostQuitMessage(0);
    }

    /// <summary>Wakes the event loop from any thread; calls coalesce.</summary>
    public void Signal()
    {
        if (_appHwnd == 0 || Interlocked.CompareExchange(ref _signaled, 1, 0) != 0)
        {
            return;
        }
        Win32.Post(_appHwnd, Msg.AppDispatch, 0, 0);
    }

    /// <summary>Runs an action on the main thread, from any thread.</summary>
    public void Post(Action action)
    {
        lock (_postedGate)
        {
            bool first = _posted is null || _posted.Count == 0;
            (_posted ??= []).Add(action);
            if (first && _appHwnd != 0 && _running)
            {
                Win32.Post(_appHwnd, Msg.AppRun, 0, 0);
            }
        }
    }

    private void RunPosted()
    {
        List<Action>? posted;
        lock (_postedGate)
        {
            posted = _posted;
            _posted = null;
        }
        if (posted is null)
        {
            return;
        }
        foreach (var action in posted)
        {
            action();
        }
    }

    internal bool RequestVSync(Surface surface)
    {
        if (_exiting || _appHwnd == 0 || _dwmUnavailable)
        {
            return false;
        }
        if (!_vsyncWaiting.Contains(surface))
        {
            _vsyncWaiting.Add(surface);
        }
        if (_vsyncThread is null)
        {
            _vsyncWake = new AutoResetEvent(false);
            _vsyncThread = new Thread(VSyncLoop)
            {
                IsBackground = true,
                Name = "Luno.DwmVSync",
                Priority = ThreadPriority.AboveNormal,
            };
            _vsyncThread.Start();
        }
        if (!_vsyncArmed)
        {
            _vsyncArmed = true;
            _vsyncWake!.Set();
        }
        return true;
    }

    internal void CancelVSync(Surface surface) => _vsyncWaiting.Remove(surface);

    private void VSyncLoop()
    {
        int consecutiveFastReturns = 0;
        while (!_vsyncStop)
        {
            _vsyncWake!.WaitOne();
            if (_vsyncStop) break;

            long t0 = Stopwatch.GetTimestamp();
            int hr = Win32.DwmFlush();
            if (_vsyncStop) break;

            if (hr != 0)
            {
                _dwmUnavailable = true;
            }
            else if (Stopwatch.GetElapsedTime(t0).TotalMilliseconds < 1.0)
            {
                // Real physical monitors never exceed 1000 Hz; repeated <1ms returns mean DWM is not pacing
                // (e.g. headless or detached virtual session), so fall back to timer-based pacing.
                if (++consecutiveFastReturns >= 3)
                {
                    _dwmUnavailable = true;
                }
            }
            else
            {
                consecutiveFastReturns = 0;
            }

            _vsyncArmed = false;
            nint hwnd = Volatile.Read(ref _appHwnd);
            if (hwnd != 0 && !_vsyncStop)
            {
                Win32.Post(hwnd, Msg.AppVSync, 0, 0);
            }
        }
    }

    private void DeliverVSync()
    {
        if (_vsyncWaiting.Count == 0)
        {
            return;
        }
        _vsyncFire.Clear();
        _vsyncFire.AddRange(_vsyncWaiting);
        _vsyncWaiting.Clear();
        bool fallback = _dwmUnavailable;
        for (int i = 0; i < _vsyncFire.Count; i++)
        {
            _vsyncFire[i].OnVSyncSignal(dwmAvailable: !fallback);
        }
        _vsyncFire.Clear();
    }

    /// <summary>Creates a window.</summary>
    public IWindow NewWindow(WindowOptions options, WindowHandler handler)
    {
        return new Window(this, options, handler);
    }

    /// <summary>Destroys the windows still there, the application window
    /// last. It runs before the process exits, so that Windows does not call
    /// into the backend while the runtime shuts down.</summary>
    public void Dispose()
    {
        if (_exiting || _appHwnd == 0 || Win32.GetCurrentThreadId() != ThreadId)
        {
            return;
        }
        _exiting = true;
        _vsyncStop = true;
        _vsyncWaiting.Clear();
        _vsyncFire.Clear();
        _vsyncWake?.Set();
        if (_vsyncThread is not null && _vsyncThread.Join(50))
        {
            _vsyncWake?.Dispose();
        }
        _vsyncWake = null;
        _vsyncThread = null;
        _notifications?.Dispose();
        _appIcon?.Dispose();
        if (_trayIcons.Count > 0)
        {
            var icons = new Win32TrayIcon[_trayIcons.Count];
            ((ICollection<Win32TrayIcon>)_trayIcons.Values).CopyTo(icons, 0);
            foreach (var icon in icons)
            {
                icon.Dispose();
            }
        }
        // A copy: destroying a window takes it out of the table.
        var windows = new Window[Windows.Count];
        ((ICollection<Window>)Windows.Values).CopyTo(windows, 0);
        foreach (var window in windows)
        {
            Win32.DestroyWindow(window.Hwnd);
        }
        Win32.DestroyWindow(_appHwnd);
        _appHwnd = 0;
    }

    /// <summary>Keeps the first exception a handler threw, for Run.</summary>
    internal void Failed(Exception exception)
    {
        _pending ??= ExceptionDispatchInfo.Capture(exception);
    }

    private static void RegisterClasses()
    {
        if (_classesRegistered)
        {
            return;
        }
        nint cursor = Win32.LoadCursorW(0, Resource.CursorArrow);
        nint icon = Win32.LoadIconW(0, Resource.IconApplication);
        fixed (char* app = AppClass)
        fixed (char* window = WindowClass)
        fixed (char* surface = SurfaceClass)
        {
            Register(app, cursor, icon);
            Register(window, cursor, icon);
            // The surface paints itself whole: it erases nothing, and sets its cursor as the content asks.
            Register(surface, cursor, icon);
        }
        _classesRegistered = true;

        static void Register(char* name, nint cursor, nint icon)
        {
            WNDCLASSEXW wc = new()
            {
                Style = 0x0003, // CS_HREDRAW | CS_VREDRAW
                WndProc = &WndProc,
                Instance = Win32.Instance,
                Cursor = cursor,
                Icon = icon,
                IconSmall = icon,
                ClassName = name,
            };
            wc.Size = (uint)sizeof(WNDCLASSEXW);
            if (Win32.RegisterClassExW(&wc) == 0)
            {
                throw new InvalidOperationException("luno: cannot register the window class");
            }
        }
    }

    // Win32 calls it with stdcall, which is the only convention on x64 and arm64.
    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        var backend = _current;
        if (backend == null || backend._exiting)
        {
            return Win32.DefWindowProcW(hwnd, message, wParam, lParam);
        }
        try
        {
            if (hwnd == backend._appHwnd && backend.AppMessage(message, wParam, lParam, out nint result))
            {
                return result;
            }
            if (backend.Windows.TryGetValue(hwnd, out var window) && window.Message(message, wParam, lParam, out result))
            {
                return result;
            }
            if (backend.Surfaces.TryGetValue(hwnd, out var surface) && surface.Message(message, wParam, lParam, out result))
            {
                return result;
            }
        }
        catch (Exception e)
        {
            backend.Failed(e);
        }
        return Win32.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    /// <summary>Handles the messages of the application window. It returns
    /// false to let the default procedure run too.</summary>
    private bool AppMessage(uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (message)
        {
            case Msg.AppReady:
                _handler.Ready();
                return true;
            case Msg.AppDispatch:
                Interlocked.Exchange(ref _signaled, 0);
                _handler.Dispatch();
                return true;
            case Msg.AppWake:
                return true;
            case Msg.AppRun:
                RunPosted();
                return true;
            case Msg.AppTray:
                if (_trayIcons.TryGetValue((uint)wParam, out var tray))
                {
                    tray.HandleCallback(lParam);
                }
                return true;
            case Msg.AppNotify:
                _notifications?.HandleCallback(wParam, lParam);
                return true;
            case Msg.AppVSync:
                DeliverVSync();
                return true;
            case Msg.SettingChange:
                {
                    string setting = lParam != 0 ? new string((char*)lParam) : string.Empty;
                    if (setting == "ImmersiveColorSet")
                    {
                        _handler.ThemeChanged();
                    }
                    else if (setting == "intl")
                    {
                        // The display languages or the regional formats.
                        _handler.LocaleChanged();
                    }
                    return false;
                }
            case Msg.DisplayChange:
                _handler.DisplaysChanged();
                return false;
            case Msg.QueryEndSession:
                result = 1;
                return true;
            case Msg.EndSession:
                if (wParam != 0)
                {
                    _handler.QuitRequested();
                }
                return true;
        }
        return false;
    }
}

/// <summary>The system's appearance, from the user's preferences (via advapi32 RegGetValueW, no Microsoft.Win32.Registry dependency).</summary>
internal sealed unsafe class Theme : ITheme
{
    private static readonly nint HKeyCurrentUser = unchecked((nint)0x80000001);
    private const uint RrfRtRegDword = 0x00000010;
    private const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Whether the system's apps are in their dark appearance.</summary>
    public bool IsDark
    {
        get
        {
            uint value = 1;
            uint size = sizeof(uint);
            fixed (char* subKey = PersonalizeSubKey)
            fixed (char* name = "AppsUseLightTheme")
            {
                return Win32.RegGetValueW(HKeyCurrentUser, subKey, name, RrfRtRegDword, null, &value, &size) == 0 && value == 0;
            }
        }
    }
}
