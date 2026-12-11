// Native macOS Cocoa/AppKit IBackend implementation:
// NSApplication event loop, CFRunLoopSource cross-thread wake/post, NSPasteboard clipboard,
// NSOpenPanel/NSSavePanel file dialogs, and NSStatusBar tray icons.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

/// <summary>The macOS (Cocoa / AppKit) implementation of <see cref="IBackend"/>.</summary>
public sealed unsafe class MacOSBackend : IBackend, IDisposable
{
    public string Name => "macos";

    private static MacOSBackend? _current;
    private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
    private readonly object _postedGate = new();
    private readonly List<Action> _posted = [];
    private readonly List<MacOSWindow> _windows = [];
    private readonly List<MacOSTrayIcon> _trayIcons = [];

    private AppHandler _handler = null!;
    private nint _nsApp;
    private nint _runLoop;
    private nint _wakeSource;
    private int _signaled;
    private bool _readySent;
    private bool _disposed;

    private ITheme? _theme;
    private IClipboard? _clipboard;
    private IFileDialogs? _fileDialogs;
    private MacOSNotificationCenter? _notifications;
    private MacOSDockIcon? _appIcon;

    internal static MacOSBackend? Current => _current;

    public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId;
    public ITheme Theme => _theme ??= new MacOSTheme();
    public IClipboard Clipboard => _clipboard ??= new MacOSClipboard();
    public IFileDialogs FileDialogs => _fileDialogs ??= new MacOSFileDialogs();
    public INotificationCenter Notifications => _notifications ??= new MacOSNotificationCenter();
    public IAppIcon AppIcon => _appIcon ??= new MacOSDockIcon();

    public void Init(AppHandler handler, AppOptions options)
    {
        ObjC.EnsureLoaded();
        _handler = handler;
        _current = this;

        nint pool = ObjC.PushPool();
        try
        {
            _nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            ObjC.SendVoid(_nsApp, ObjC.Sel("setActivationPolicy:"), AppKitConst.ActivationPolicyRegular);

            _runLoop = ObjC.CFRunLoopGetMain();
            var ctx = new CFRunLoopSourceContext { Perform = &OnRunLoopWake };
            _wakeSource = ObjC.CFRunLoopSourceCreate(0, 0, &ctx);
            ObjC.CFRunLoopAddSource(_runLoop, _wakeSource, ObjC.KCFRunLoopCommonModes);
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void Run()
    {
        nint pool = ObjC.PushPool();
        try
        {
            // Schedule Ready() right as the main run loop begins.
            Post(() =>
            {
                if (!_readySent)
                {
                    _readySent = true;
                    _handler.Ready();
                }
            });
            ObjC.SendVoid(_nsApp, ObjC.Sel("activateIgnoringOtherApps:"), (byte)1);
            ObjC.SendVoid(_nsApp, ObjC.Sel("run"));
        }
        finally
        {
            ObjC.PopPool(pool);
            Dispose();
        }
    }

    public void Quit()
    {
        if (_nsApp == 0) return;
        Post(() =>
        {
            ObjC.SendVoid(_nsApp, ObjC.Sel("stop:"), 0);
            // Wake run loop immediately so NSApp.run returns cleanly.
            WakeRunLoop();
        });
    }

    public void Signal()
    {
        if (_wakeSource == 0 || Interlocked.CompareExchange(ref _signaled, 1, 0) != 0) return;
        WakeRunLoop();
    }

    public void Post(Action action)
    {
        lock (_postedGate)
        {
            _posted.Add(action);
        }
        WakeRunLoop();
    }

    public IWindow NewWindow(WindowOptions options, WindowHandler handler)
    {
        var win = new MacOSWindow(this, options, handler);
        _windows.Add(win);
        return win;
    }

    public ITrayIcon CreateTrayIcon(string tooltip, Action? onClick = null, Action? onRightClick = null)
    {
        var icon = new MacOSTrayIcon(this, tooltip, onClick, onRightClick);
        _trayIcons.Add(icon);
        return icon;
    }

    internal void RemoveWindow(MacOSWindow win) => _windows.Remove(win);
    internal void RemoveTrayIcon(MacOSTrayIcon icon) => _trayIcons.Remove(icon);

    private void WakeRunLoop()
    {
        if (_wakeSource == 0 || _runLoop == 0) return;
        ObjC.CFRunLoopSourceSignal(_wakeSource);
        ObjC.CFRunLoopWakeUp(_runLoop);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnRunLoopWake(void* info)
    {
        MacOSBackend? self = _current;
        if (self is null) return;

        nint pool = ObjC.PushPool();
        try
        {
            if (Interlocked.Exchange(ref self._signaled, 0) != 0)
            {
                self._handler.Dispatch();
            }

            Action[]? batch = null;
            lock (self._postedGate)
            {
                if (self._posted.Count > 0)
                {
                    batch = [.. self._posted];
                    self._posted.Clear();
                }
            }
            if (batch is not null)
            {
                for (int i = 0; i < batch.Length; i++)
                {
                    batch[i]();
                }
            }
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _appIcon?.Dispose();
        foreach (MacOSTrayIcon icon in _trayIcons.ToArray()) icon.Dispose();
        foreach (MacOSWindow win in _windows.ToArray()) win.Dispose();
        if (_wakeSource != 0)
        {
            ObjC.CFRelease(_wakeSource);
            _wakeSource = 0;
        }
        if (ReferenceEquals(_current, this)) _current = null;
    }
}

internal sealed class MacOSTheme : ITheme
{
    public bool IsDark
    {
        get
        {
            if (!OperatingSystem.IsMacOS()) return true;
            ObjC.EnsureLoaded();
            nint pool = ObjC.PushPool();
            try
            {
                nint defaults = ObjC.SendNint(ObjC.GetClass("NSUserDefaults"), ObjC.Sel("standardUserDefaults"));
                nint style = ObjC.SendNint(defaults, ObjC.Sel("stringForKey:"), ObjC.NSString("AppleInterfaceStyle"));
                return string.Equals(ObjC.ReadNSString(style), "Dark", StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                ObjC.PopPool(pool);
            }
        }
    }
}

internal sealed class MacOSClipboard : IClipboard
{
    public string ReadText()
    {
        if (!OperatingSystem.IsMacOS()) return string.Empty;
        ObjC.EnsureLoaded();
        nint pool = ObjC.PushPool();
        try
        {
            nint pb = ObjC.SendNint(ObjC.GetClass("NSPasteboard"), ObjC.Sel("generalPasteboard"));
            nint str = ObjC.SendNint(pb, ObjC.Sel("stringForType:"), ObjC.NSPasteboardTypeString);
            return ObjC.ReadNSString(str);
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void WriteText(string text)
    {
        if (!OperatingSystem.IsMacOS()) return;
        ObjC.EnsureLoaded();
        nint pool = ObjC.PushPool();
        try
        {
            nint pb = ObjC.SendNint(ObjC.GetClass("NSPasteboard"), ObjC.Sel("generalPasteboard"));
            ObjC.SendVoid(pb, ObjC.Sel("clearContents"));
            ObjC.SendNint(pb, ObjC.Sel("setString:forType:"), ObjC.NSString(text ?? string.Empty), ObjC.NSPasteboardTypeString);
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }
}

internal sealed class MacOSFileDialogs : IFileDialogs
{
    public string? OpenFile(IWindow? owner = null, string title = "Open", string filter = "All Files (*.*)|*.*")
    {
        if (!OperatingSystem.IsMacOS()) return null;
        ObjC.EnsureLoaded();
        nint pool = ObjC.PushPool();
        try
        {
            nint panel = ObjC.SendNint(ObjC.GetClass("NSOpenPanel"), ObjC.Sel("openPanel"));
            ObjC.SendVoid(panel, ObjC.Sel("setTitle:"), ObjC.NSString(title));
            ObjC.SendVoid(panel, ObjC.Sel("setCanChooseFiles:"), (byte)1);
            ObjC.SendVoid(panel, ObjC.Sel("setCanChooseDirectories:"), (byte)0);
            ObjC.SendVoid(panel, ObjC.Sel("setAllowsMultipleSelection:"), (byte)0);
            ApplyExtensions(panel, filter);

            if (ObjC.SendNint(panel, ObjC.Sel("runModal")) != AppKitConst.ModalResponseOK) return null;
            nint url = ObjC.SendNint(panel, ObjC.Sel("URL"));
            return url == 0 ? null : ObjC.ReadNSString(ObjC.SendNint(url, ObjC.Sel("path")));
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public string? SaveFile(IWindow? owner = null, string title = "Save", string defaultFileName = "", string filter = "All Files (*.*)|*.*")
    {
        if (!OperatingSystem.IsMacOS()) return null;
        ObjC.EnsureLoaded();
        nint pool = ObjC.PushPool();
        try
        {
            nint panel = ObjC.SendNint(ObjC.GetClass("NSSavePanel"), ObjC.Sel("savePanel"));
            ObjC.SendVoid(panel, ObjC.Sel("setTitle:"), ObjC.NSString(title));
            if (!string.IsNullOrEmpty(defaultFileName))
            {
                ObjC.SendVoid(panel, ObjC.Sel("setNameFieldStringValue:"), ObjC.NSString(defaultFileName));
            }
            ApplyExtensions(panel, filter);

            if (ObjC.SendNint(panel, ObjC.Sel("runModal")) != AppKitConst.ModalResponseOK) return null;
            nint url = ObjC.SendNint(panel, ObjC.Sel("URL"));
            return url == 0 ? null : ObjC.ReadNSString(ObjC.SendNint(url, ObjC.Sel("path")));
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    private static void ApplyExtensions(nint panel, string filter)
    {
        string[] exts = MacKeyMap.ParseAllowedExtensions(filter);
        if (exts.Length == 0) return;
        nint arr = ObjC.SendNint(ObjC.GetClass("NSMutableArray"), ObjC.Sel("arrayWithCapacity:"), (nuint)exts.Length);
        foreach (string ext in exts)
        {
            ObjC.SendVoid(arr, ObjC.Sel("addObject:"), ObjC.NSString(ext));
        }
        ObjC.SendVoid(panel, ObjC.Sel("setAllowedFileTypes:"), arr);
    }
}

internal sealed class MacOSTrayIcon : ITrayIcon
{
    private readonly MacOSBackend _backend;
    private nint _statusItem;
    private bool _disposed;

    internal MacOSTrayIcon(MacOSBackend backend, string tooltip, Action? onClick, Action? onRightClick)
    {
        _backend = backend;
        _ = onClick;
        _ = onRightClick;
        ObjC.EnsureLoaded();
        nint pool = ObjC.PushPool();
        try
        {
            nint bar = ObjC.SendNint(ObjC.GetClass("NSStatusBar"), ObjC.Sel("systemStatusBar"));
            _statusItem = ObjC.SendNint(bar, ObjC.Sel("statusItemWithLength:"), -1.0); // NSVariableStatusItemLength
            ObjC.Retain(_statusItem);
            Tooltip = tooltip;
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public string Tooltip
    {
        set
        {
            if (_disposed || _statusItem == 0) return;
            nint pool = ObjC.PushPool();
            try
            {
                nint btn = ObjC.SendNint(_statusItem, ObjC.Sel("button"));
                if (btn != 0)
                {
                    ObjC.SendVoid(btn, ObjC.Sel("setToolTip:"), ObjC.NSString(value ?? string.Empty));
                    ObjC.SendVoid(btn, ObjC.Sel("setTitle:"), ObjC.NSString(string.IsNullOrEmpty(value) ? "L" : value[..Math.Min(2, value.Length)]));
                }
            }
            finally
            {
                ObjC.PopPool(pool);
            }
        }
    }

    public void ShowBalloon(string title, string text)
    {
        // macOS user notifications require a signed .app bundle; update status button tooltip as graceful fallback.
        Tooltip = string.IsNullOrEmpty(title) ? text : $"{title}: {text}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_statusItem != 0)
        {
            nint bar = ObjC.SendNint(ObjC.GetClass("NSStatusBar"), ObjC.Sel("systemStatusBar"));
            ObjC.SendVoid(bar, ObjC.Sel("removeStatusItem:"), _statusItem);
            ObjC.Release(_statusItem);
            _statusItem = 0;
        }
        _backend.RemoveTrayIcon(this);
    }
}
