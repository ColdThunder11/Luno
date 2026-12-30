// Native macOS NSWindow implementation with dynamic Objective-C NSWindowDelegate.

using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed unsafe class MacOSWindow : IWindow
{
    private static readonly ConcurrentDictionary<nint, MacOSWindow> DelegateMap = new();
    private static nint _delegateClass;

    private readonly MacOSBackend _backend;
    private readonly WindowHandler _handler;
    private readonly WindowOptions _options;
    private readonly nint _nsWindow;
    private readonly nint _delegateObj;
    private MacOSSurface? _surface;
    private bool _closed;
    private bool _released;

    internal MacOSWindow(MacOSBackend backend, WindowOptions options, WindowHandler handler)
    {
        ObjC.EnsureLoaded();
        EnsureDelegateClass();

        _backend = backend;
        _handler = handler;
        _options = options;

        nint pool = ObjC.PushPool();
        try
        {
            nuint mask = AppKitConst.StyleTitled;
            if (options.Frameless)
            {
                // Keep StyleTitled + StyleFullSizeContentView so macOS provides native
                // rounded corners, window shadow, edge resizing, and minimize/zoom animations,
                // while making the title bar transparent and hiding the built-in title/buttons.
                mask |= AppKitConst.StyleFullSizeContentView;
                if (options.Closable) mask |= AppKitConst.StyleClosable;
                if (options.Minimizable) mask |= AppKitConst.StyleMiniaturizable;
                if (options.Resizable) mask |= AppKitConst.StyleResizable;
            }
            else
            {
                if (options.Closable) mask |= AppKitConst.StyleClosable;
                if (options.Minimizable) mask |= AppKitConst.StyleMiniaturizable;
                if (options.Resizable) mask |= AppKitConst.StyleResizable;
            }

            var frame = new CGRect(options.X, options.Y, Math.Max(1, options.Width), Math.Max(1, options.Height));
            nint alloc = ObjC.SendNint(ObjC.GetClass("NSWindow"), ObjC.Sel("alloc"));
            _nsWindow = ObjC.SendInitWindow(
                alloc,
                ObjC.Sel("initWithContentRect:styleMask:backing:defer:"),
                frame,
                mask,
                AppKitConst.BackingStoreBuffered,
                0);

            ObjC.SendVoid(_nsWindow, ObjC.Sel("setReleasedWhenClosed:"), (byte)0);
            ObjC.SendVoid(_nsWindow, ObjC.Sel("setAcceptsMouseMovedEvents:"), (byte)1);
            if (options.Frameless)
            {
                // Transparent hidden titlebar with full-size content view for native rounded corners
                ObjC.SendVoid(_nsWindow, ObjC.Sel("setTitlebarAppearsTransparent:"), (byte)1);
                ObjC.SendVoid(_nsWindow, ObjC.Sel("setTitleVisibility:"), (nint)1); // NSWindowTitleHidden
                for (nint btnIdx = 0; btnIdx <= 2; btnIdx++) // Close=0, Miniaturize=1, Zoom=2
                {
                    nint stdBtn = ObjC.SendNint(_nsWindow, ObjC.Sel("standardWindowButton:"), btnIdx);
                    if (stdBtn != 0)
                    {
                        ObjC.SendVoid(stdBtn, ObjC.Sel("setHidden:"), (byte)1);
                    }
                }
            }
            Title = options.Title;

            if (options.AlwaysOnTop)
            {
                ObjC.SendVoid(_nsWindow, ObjC.Sel("setLevel:"), AppKitConst.FloatingWindowLevel);
            }
            if (options.MinSize.Width > 0 || options.MinSize.Height > 0)
            {
                ObjC.SendVoid(_nsWindow, ObjC.Sel("setContentMinSize:"), new CGSize(options.MinSize.Width, options.MinSize.Height));
            }
            if (options.MaxSize.Width > 0 || options.MaxSize.Height > 0)
            {
                ObjC.SendVoid(_nsWindow, ObjC.Sel("setContentMaxSize:"), new CGSize(
                    options.MaxSize.Width > 0 ? options.MaxSize.Width : 100000.0,
                    options.MaxSize.Height > 0 ? options.MaxSize.Height : 100000.0));
            }
            if (options.Center)
            {
                ObjC.SendVoid(_nsWindow, ObjC.Sel("center"));
            }

            _delegateObj = ObjC.SendNint(ObjC.SendNint(_delegateClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
            DelegateMap[_delegateObj] = this;
            ObjC.SendVoid(_nsWindow, ObjC.Sel("setDelegate:"), _delegateObj);

            if (options.Surface)
            {
                _surface = new MacOSSurface(this, options.Width, options.Height);
                ObjC.SendVoid(_nsWindow, ObjC.Sel("setContentView:"), _surface.NsView);
                ObjC.SendVoid(_nsWindow, ObjC.Sel("makeFirstResponder:"), _surface.NsView);
            }
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    internal MacOSBackend Backend => _backend;
    internal WindowHandler Handler => _handler;
    internal nint NsWindow => _nsWindow;
    internal bool Closed => _closed;

    public nint Handle => _nsWindow;
    public ISurface? Surface => _surface;

    public string Title
    {
        get => _closed ? string.Empty : ObjC.ReadNSString(ObjC.SendNint(_nsWindow, ObjC.Sel("title")));
        set { if (!_closed) ObjC.SendVoid(_nsWindow, ObjC.Sel("setTitle:"), ObjC.NSString(value ?? string.Empty)); }
    }

    public bool IsVisible => !_closed && ObjC.SendBool(_nsWindow, ObjC.Sel("isVisible")) != 0;
    public bool IsResizable => !_closed && (ObjC.SendNuint(_nsWindow, ObjC.Sel("styleMask")) & AppKitConst.StyleResizable) != 0;
    public bool IsMinimized => !_closed && ObjC.SendBool(_nsWindow, ObjC.Sel("isMiniaturized")) != 0;
    public bool IsMaximized => !_closed && ObjC.SendBool(_nsWindow, ObjC.Sel("isZoomed")) != 0;

    public DipRect Bounds
    {
        get
        {
            if (_closed) return default;
            CGRect r = ObjC.SendRect(_nsWindow, ObjC.Sel("frame"));
            return new DipRect(r.Origin.X, r.Origin.Y, r.Size.Width, r.Size.Height);
        }
        set
        {
            if (_closed) return;
            ObjC.SendVoid(_nsWindow, ObjC.Sel("setFrame:display:"), new CGRect(value.X, value.Y, value.Width, value.Height), (byte)1);
        }
    }

    public DipSize ContentSize
    {
        get
        {
            if (_closed) return default;
            nint content = ObjC.SendNint(_nsWindow, ObjC.Sel("contentView"));
            if (content == 0) return default;
            CGRect b = ObjC.SendRect(content, ObjC.Sel("bounds"));
            return new DipSize(b.Size.Width, b.Size.Height);
        }
        set
        {
            if (_closed) return;
            ObjC.SendVoid(_nsWindow, ObjC.Sel("setContentSize:"), new CGSize(value.Width, value.Height));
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
            ObjC.SendVoid(_nsWindow, ObjC.Sel("setContentMinSize:"), new CGSize(w, h));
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
        if (_closed) return;
        ObjC.SendVoid(_nsWindow, ObjC.Sel("makeKeyAndOrderFront:"), 0);
        if (_options.Maximized) ToggleMaximize();
    }

    public void ShowInactive()
    {
        if (_closed) return;
        ObjC.SendVoid(_nsWindow, ObjC.Sel("orderFront:"), 0);
    }

    public void Hide()
    {
        if (_closed) return;
        ObjC.SendVoid(_nsWindow, ObjC.Sel("orderOut:"), 0);
    }

    public void Activate()
    {
        if (_closed) return;
        if (IsMinimized) ObjC.SendVoid(_nsWindow, ObjC.Sel("deminiaturize:"), 0);
        ObjC.SendVoid(_nsWindow, ObjC.Sel("makeKeyAndOrderFront:"), 0);
    }

    public void BeginDragMove()
    {
        if (_closed) return;
        nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
        nint ev = ObjC.SendNint(nsApp, ObjC.Sel("currentEvent"));
        if (ev != 0)
        {
            ObjC.SendVoid(_nsWindow, ObjC.Sel("performWindowDragWithEvent:"), ev);
        }
    }

    public void Minimize()
    {
        if (!_closed) ObjC.SendVoid(_nsWindow, ObjC.Sel("miniaturize:"), 0);
    }

    public void ToggleMaximize()
    {
        if (!_closed) ObjC.SendVoid(_nsWindow, ObjC.Sel("zoom:"), 0);
    }

    public void Close()
    {
        if (_closed) return;
        ObjC.SendVoid(_nsWindow, ObjC.Sel("close"));
    }

    public void Dispose()
    {
        if (!_closed)
        {
            _closed = true;
            DelegateMap.TryRemove(_delegateObj, out _);
            ObjC.SendVoid(_nsWindow, ObjC.Sel("setDelegate:"), 0);
            _surface?.Dispose();
            _surface = null;
            ObjC.SendVoid(_nsWindow, ObjC.Sel("close"));
            _backend.RemoveWindow(this);
        }
        ReleaseNative();
    }

    private void ReleaseNative()
    {
        if (_released) return;
        _released = true;
        ObjC.SendVoid(_nsWindow, ObjC.Sel("setDelegate:"), 0);
        ObjC.Release(_delegateObj);
        ObjC.Release(_nsWindow);
    }

    private static void EnsureDelegateClass()
    {
        if (_delegateClass != 0) return;
        nint cls = ObjC.AllocateClassPair("NSObject", "LunoWindowDelegate");
        ObjC.AddMethod(cls, "windowShouldClose:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)&OnWindowShouldClose, "c@:@");
        ObjC.AddMethod(cls, "windowWillClose:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnWindowWillClose, "v@:@");
        ObjC.AddMethod(cls, "windowDidResize:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnWindowDidResize, "v@:@");
        ObjC.AddMethod(cls, "windowDidMove:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnWindowDidMove, "v@:@");
        ObjC.AddMethod(cls, "windowDidBecomeKey:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnWindowDidBecomeKey, "v@:@");
        ObjC.AddMethod(cls, "windowDidResignKey:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnWindowDidResignKey, "v@:@");
        ObjC.AddMethod(cls, "windowDidMiniaturize:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnWindowDidMiniaturize, "v@:@");
        ObjC.AddMethod(cls, "windowDidDeminiaturize:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnWindowDidDeminiaturize, "v@:@");
        ObjC.RegisterClassPair(cls);
        _delegateClass = cls;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte OnWindowShouldClose(nint self, nint cmd, nint sender) =>
        DelegateMap.TryGetValue(self, out MacOSWindow? w) && !w._handler.ShouldClose() ? (byte)0 : (byte)1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWindowWillClose(nint self, nint cmd, nint notif)
    {
        if (DelegateMap.TryGetValue(self, out MacOSWindow? w) && !w._closed)
        {
            w._closed = true;
            DelegateMap.TryRemove(self, out _);
            w._surface?.Dispose();
            w._surface = null;
            w._backend.RemoveWindow(w);
            w._handler.Closed();
            w.ReleaseNative();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWindowDidResize(nint self, nint cmd, nint notif)
    {
        if (DelegateMap.TryGetValue(self, out MacOSWindow? w))
        {
            w._handler.Resized();
            w._surface?.SendSimple(SurfaceEventKind.Resize);
            w._surface?.RequestFrame();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWindowDidMove(nint self, nint cmd, nint notif)
    {
        if (DelegateMap.TryGetValue(self, out MacOSWindow? w)) w._handler.Moved();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWindowDidBecomeKey(nint self, nint cmd, nint notif)
    {
        if (DelegateMap.TryGetValue(self, out MacOSWindow? w))
        {
            w._handler.Focused();
            w._surface?.SendSimple(SurfaceEventKind.Focus);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWindowDidResignKey(nint self, nint cmd, nint notif)
    {
        if (DelegateMap.TryGetValue(self, out MacOSWindow? w))
        {
            w._handler.Blurred();
            w._surface?.SendSimple(SurfaceEventKind.Blur);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWindowDidMiniaturize(nint self, nint cmd, nint notif)
    {
        if (DelegateMap.TryGetValue(self, out MacOSWindow? w))
        {
            w._handler.Minimized();
            w._surface?.SendSimple(SurfaceEventKind.Hidden);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnWindowDidDeminiaturize(nint self, nint cmd, nint notif)
    {
        if (DelegateMap.TryGetValue(self, out MacOSWindow? w))
        {
            w._handler.Restored();
            w._surface?.SendSimple(SurfaceEventKind.Shown);
        }
    }
}
