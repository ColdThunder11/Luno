// Native macOS NSView + CAMetalLayer surface with mouse, keyboard, trackpad scroll,
// drag-and-drop files, NSCursor, NSTextInputClient Chinese/CJK IME, and CGImage CPU fallback.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed unsafe class MacOSSurface : ISurface
{
    private static readonly ConcurrentDictionary<nint, MacOSSurface> ViewMap = new();
    private static nint _viewClass;

    private readonly MacOSWindow _window;
    private readonly SurfaceEvent _ev = new();
    private readonly nint _nsView;
    private readonly nint _layer;
    private readonly nint _metalLayer;
    private bool _framePending;
    private long _lastFrame;
    private long _refreshCheckedTicks;
    private double _cachedRefreshHz = 60.0;
    private bool _disposed;

    // IME / NSTextInputClient state
    private bool _imeActive;
    private Rect _imeCaret;
    private string _markedText = string.Empty;
    private CFRange _markedRange = new(AppKitConst.NSNotFound, 0);

    // Cursor state
    private Cursor _cursor = Cursor.Default;
    private MacOSAccessibilityBridge? _accessibility;

    internal MacOSSurface(MacOSWindow window, int width, int height)
    {
        ObjC.EnsureLoaded();
        EnsureViewClass();

        _window = window;

        nint pool = ObjC.PushPool();
        try
        {
            nint alloc = ObjC.SendNint(_viewClass, ObjC.Sel("alloc"));
            _nsView = ObjC.SendNint(alloc, ObjC.Sel("initWithFrame:"), new CGRect(0, 0, Math.Max(1, width), Math.Max(1, height)));
            ViewMap[_nsView] = this;

            // Attach CAMetalLayer for native Metal rendering (and CALayer.contents for CPU fallback).
            if (ObjC.InstancesRespondTo("CAMetalLayer", "nextDrawable"))
                _metalLayer = ObjC.SendNint(ObjC.GetClass("CAMetalLayer"), ObjC.Sel("layer"));
            _layer = _metalLayer != 0 ? _metalLayer : ObjC.SendNint(ObjC.GetClass("CALayer"), ObjC.Sel("layer"));
            ObjC.Retain(_layer);
            ObjC.SendVoid(_nsView, ObjC.Sel("setLayer:"), _layer);
            ObjC.SendVoid(_nsView, ObjC.Sel("setWantsLayer:"), (byte)1);

            // Install NSTrackingArea for mouse moved / entered / exited events.
            nint taAlloc = ObjC.SendNint(ObjC.GetClass("NSTrackingArea"), ObjC.Sel("alloc"));
            nint ta = ObjC.SendInitTrackingArea(
                taAlloc,
                ObjC.Sel("initWithRect:options:owner:userInfo:"),
                default,
                AppKitConst.TrackingMouseEnteredAndExited | AppKitConst.TrackingMouseMoved | AppKitConst.TrackingActiveAlways | AppKitConst.TrackingInVisibleRect,
                _nsView,
                0);
            ObjC.SendVoid(_nsView, ObjC.Sel("addTrackingArea:"), ta);
            ObjC.Release(ta);

            // Register file drag-and-drop (NSPasteboardTypeFileURL).
            if (ObjC.NSPasteboardTypeFileURL != 0)
            {
                nint arr = ObjC.SendNint(ObjC.GetClass("NSArray"), ObjC.Sel("arrayWithObject:"), ObjC.NSPasteboardTypeFileURL);
                ObjC.SendVoid(_nsView, ObjC.Sel("registerForDraggedTypes:"), arr);
            }
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    internal nint NsView => _nsView;

    public SurfaceNative Native => new()
    {
        MetalLayer = _metalLayer,
        NsView = _nsView,
    };

    public SurfaceSize Size()
    {
        if (_disposed) return new SurfaceSize(1, 1, 1);
        CGRect b = ObjC.SendRect(_nsView, ObjC.Sel("bounds"));
        double scale = ObjC.SendDouble(_window.NsWindow, ObjC.Sel("backingScaleFactor"));
        if (scale <= 0.0) scale = 1.0;
        return new SurfaceSize(Math.Max(1.0, b.Size.Width), Math.Max(1.0, b.Size.Height), scale);
    }

    public void RequestFrame()
    {
        if (_disposed || _framePending) return;
        _framePending = true;
        // Reposting directly from a frame callback spins the run loop during animations.
        double remaining = 1.0 / GetCachedRefreshHz() - Stopwatch.GetElapsedTime(_lastFrame).TotalSeconds;
        if (remaining > 0)
        {
            _ = Task.Delay((int)Math.Ceiling(remaining * 1000)).ContinueWith(
                _ => _window.Backend.Post(DeliverFrame), TaskScheduler.Default);
        }
        else
        {
            _window.Backend.Post(DeliverFrame);
        }
    }

    private void DeliverFrame()
    {
        _framePending = false;
        if (_disposed || _window.Closed) return;
        _lastFrame = Stopwatch.GetTimestamp();
        SendSimple(SurfaceEventKind.Frame, paced: true);
    }

    private double GetCachedRefreshHz()
    {
        long now = Stopwatch.GetTimestamp();
        if (_refreshCheckedTicks == 0 || Stopwatch.GetElapsedTime(_refreshCheckedTicks, now).TotalSeconds >= 2.0)
        {
            _refreshCheckedTicks = now;
            double hz = RefreshRate();
            _cachedRefreshHz = hz >= 30.0 && hz <= 360.0 ? hz : 60.0;
        }
        return _cachedRefreshHz;
    }

    public double RefreshRate()
    {
        if (_disposed) return 60.0;
        nint screen = _window.NsWindow != 0 ? ObjC.SendNint(_window.NsWindow, ObjC.Sel("screen")) : 0;
        if (screen == 0)
        {
            screen = ObjC.SendNint(ObjC.GetClass("NSScreen"), ObjC.Sel("mainScreen"));
        }
        if (screen != 0 && ObjC.RespondsTo(screen, "maximumFramesPerSecond"))
        {
            nint fps = ObjC.SendNint(screen, ObjC.Sel("maximumFramesPerSecond"));
            if (fps is >= 30 and <= 360)
            {
                return fps;
            }
        }
        return 60.0;
    }

    public void MarkPresented() { }

    public void SetAccessibility(IAccessibilityTree? tree)
    {
        if (tree is null)
        {
            _accessibility?.SetTree(null);
            return;
        }
        _accessibility ??= new MacOSAccessibilityBridge(_window.NsWindow, _nsView);
        _accessibility.SetTree(tree);
    }

    public void PresentPixels(ReadOnlySpan<byte> pixels, int stride, int width, int height)
    {
        if (_disposed || width <= 0 || height <= 0 || pixels.Length < stride * height) return;

        nint pool = ObjC.PushPool();
        try
        {
            // Premultiplied BGRA8888 (kCGBitmapByteOrder32Little | kCGImageAlphaPremultipliedFirst = 0x2002)
            const uint bitmapInfo = 0x2000u | 2u;
            nint cs = ObjC.CGColorSpaceCreateWithName(ObjC.KCGColorSpaceSRGB);
            fixed (byte* p = pixels)
            {
                nint ctx = ObjC.CGBitmapContextCreate(p, (nuint)width, (nuint)height, 8, (nuint)stride, cs, bitmapInfo);
                if (ctx != 0)
                {
                    nint img = ObjC.CGBitmapContextCreateImage(ctx);
                    if (img != 0)
                    {
                        ObjC.SendVoid(_layer, ObjC.Sel("setContents:"), img);
                        ObjC.CGImageRelease(img);
                    }
                    ObjC.CGContextRelease(ctx);
                }
            }
            ObjC.CGColorSpaceRelease(cs);
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void SetTextInput(in TextInputState state)
    {
        _imeActive = state.Active && !state.Secure;
        _imeCaret = state.Caret;
        if (!_imeActive && _markedText.Length > 0)
        {
            _markedText = string.Empty;
            _markedRange = new CFRange(AppKitConst.NSNotFound, 0);
        }
    }

    public void SetCursor(Cursor cursor)
    {
        if (_cursor == cursor || _disposed) return;
        _cursor = cursor;

        nint cls = ObjC.GetClass("NSCursor");
        string sel = cursor switch
        {
            Cursor.Pointer => "pointingHandCursor",
            Cursor.Text or Cursor.VerticalText => "IBeamCursor",
            Cursor.Crosshair => "crosshairCursor",
            Cursor.ResizeEW or Cursor.ResizeE or Cursor.ResizeW or Cursor.ResizeColumn => "resizeLeftRightCursor",
            Cursor.ResizeNS or Cursor.ResizeN or Cursor.ResizeS or Cursor.ResizeRow => "resizeUpDownCursor",
            Cursor.NotAllowed or Cursor.NoDrop => "operationNotAllowedCursor",
            Cursor.Grab => "openHandCursor",
            Cursor.Grabbing => "closedHandCursor",
            _ => "arrowCursor",
        };
        nint nsCursor = ObjC.SendNint(cls, ObjC.Sel(sel));
        if (nsCursor != 0) ObjC.SendVoid(nsCursor, ObjC.Sel("set"));
    }

    internal bool SendSimple(SurfaceEventKind kind, bool paced = false)
    {
        if (_disposed || _window.Closed) return false;
        _ev.Reset();
        _ev.Kind = kind;
        _ev.Paced = paced;
        return _window.Handler.SurfaceEvent(_ev);
    }

    private CGPoint EventPoint(nint nsEvent)
    {
        CGPoint winPt = ObjC.SendPoint(nsEvent, ObjC.Sel("locationInWindow"));
        return ObjC.SendPoint(_nsView, ObjC.Sel("convertPoint:fromView:"), winPt, 0);
    }

    // Valid only while AppKit is dispatching the mouse drag.
    private nint _dragEvent;

    private void DispatchPointer(SurfaceEventKind kind, nint nsEvent, int button)
    {
        if (_disposed || _window.Closed) return;
        CGPoint pt = EventPoint(nsEvent);
        nuint flags = ObjC.SendNuint(nsEvent, ObjC.Sel("modifierFlags"));
        _ev.Reset();
        _ev.Kind = kind;
        _ev.X = pt.X;
        _ev.Y = pt.Y;
        _ev.Button = button;
        _ev.Clicks = (int)ObjC.SendNint(nsEvent, ObjC.Sel("clickCount"));
        _ev.Mods = MacKeyMap.TranslateModifiers(flags);
        _dragEvent = kind == SurfaceEventKind.PointerMove && ObjC.SendNint(nsEvent, ObjC.Sel("type")) == 6
            ? nsEvent : 0; // NSEventTypeLeftMouseDragged
        try { _window.Handler.SurfaceEvent(_ev); }
        finally { _dragEvent = 0; }
    }

    private void DispatchScroll(nint nsEvent)
    {
        if (_disposed || _window.Closed) return;
        CGPoint pt = EventPoint(nsEvent);
        double dx = ObjC.SendDouble(nsEvent, ObjC.Sel("scrollingDeltaX"));
        double dy = ObjC.SendDouble(nsEvent, ObjC.Sel("scrollingDeltaY"));
        byte precise = ObjC.SendBool(nsEvent, ObjC.Sel("hasPreciseScrollingDeltas"));
        double mult = precise != 0 ? 1.0 : 12.0;
        _ev.Reset();
        _ev.Kind = SurfaceEventKind.PointerScroll;
        _ev.X = pt.X;
        _ev.Y = pt.Y;
        _ev.DX = -dx * mult;
        _ev.DY = -dy * mult;
        _window.Handler.SurfaceEvent(_ev);
    }

    private void DispatchKey(SurfaceEventKind kind, nint nsEvent)
    {
        if (_disposed || _window.Closed) return;
        ushort keyCode = ObjC.SendUShort(nsEvent, ObjC.Sel("keyCode"));
        nuint flags = ObjC.SendNuint(nsEvent, ObjC.Sel("modifierFlags"));
        byte repeat = kind == SurfaceEventKind.KeyPressed ? ObjC.SendBool(nsEvent, ObjC.Sel("isARepeat")) : (byte)0;
        Key key = MacKeyMap.TranslateKeyCode(keyCode);

        _ev.Reset();
        _ev.Kind = kind;
        _ev.Key = key;
        _ev.PhysicalKey = key;
        _ev.Mods = MacKeyMap.TranslateModifiers(flags);
        _ev.Repeat = repeat != 0;
        bool handled = _window.Handler.SurfaceEvent(_ev);

        // Route unhandled KeyPressed to AppKit's NSTextInputContext for IME / character input!
        if (!handled && kind == SurfaceEventKind.KeyPressed && _imeActive)
        {
            nint arr = ObjC.SendNint(ObjC.GetClass("NSArray"), ObjC.Sel("arrayWithObject:"), nsEvent);
            ObjC.SendVoid(_nsView, ObjC.Sel("interpretKeyEvents:"), arr);
        }
    }

    private void DispatchTextInput(string text)
    {
        if (_disposed || _window.Closed || string.IsNullOrEmpty(text)) return;
        _ev.Reset();
        _ev.Kind = SurfaceEventKind.TextInput;
        _ev.Text = text;
        _window.Handler.SurfaceEvent(_ev);
    }

    private void DispatchComposition(string text, int caret)
    {
        if (_disposed || _window.Closed) return;
        _ev.Reset();
        _ev.Kind = SurfaceEventKind.TextComposition;
        _ev.Text = text;
        _ev.Caret = caret;
        _window.Handler.SurfaceEvent(_ev);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _accessibility?.Dispose();
        _accessibility = null;
        ViewMap.TryRemove(_nsView, out _);
        ObjC.Release(_layer);
        ObjC.Release(_nsView);
    }

    // ---- Dynamic NSView + NSTextInputClient subclass registration ----

    private static void EnsureViewClass()
    {
        if (_viewClass != 0) return;
        nint cls = ObjC.AllocateClassPair("NSView", "LunoSurfaceView");
        ObjC.AddProtocol(cls, "NSTextInputClient");

        ObjC.AddMethod(cls, "isFlipped", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&IsFlipped, "c@:");
        ObjC.AddMethod(cls, "acceptsFirstResponder", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AcceptsFirstResponder, "c@:");
        ObjC.AddMethod(cls, "mouseMoved:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&MouseMoved, "v@:@");
        ObjC.AddMethod(cls, "mouseDragged:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&MouseMoved, "v@:@");
        ObjC.AddMethod(cls, "mouseExited:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&MouseExited, "v@:@");
        ObjC.AddMethod(cls, "mouseDown:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&LeftDown, "v@:@");
        ObjC.AddMethod(cls, "mouseUp:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&LeftUp, "v@:@");
        ObjC.AddMethod(cls, "rightMouseDown:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&RightDown, "v@:@");
        ObjC.AddMethod(cls, "rightMouseUp:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&RightUp, "v@:@");
        ObjC.AddMethod(cls, "scrollWheel:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&ScrollWheel, "v@:@");
        ObjC.AddMethod(cls, "keyDown:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&KeyDown, "v@:@");
        ObjC.AddMethod(cls, "keyUp:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&KeyUp, "v@:@");
        ObjC.AddMethod(cls, "doCommandBySelector:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&DoCommandBySelector, "v@::");

        // NSTextInputClient methods
        ObjC.AddMethod(cls, "insertText:replacementRange:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, CFRange, void>)&InsertText, "v@:@{_NSRange=QQ}");
        ObjC.AddMethod(cls, "setMarkedText:selectedRange:replacementRange:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, CFRange, CFRange, void>)&SetMarkedText, "v@:@{_NSRange=QQ}{_NSRange=QQ}");
        ObjC.AddMethod(cls, "unmarkText", (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&UnmarkText, "v@:");
        ObjC.AddMethod(cls, "hasMarkedText", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&HasMarkedText, "c@:");
        ObjC.AddMethod(cls, "markedRange", (nint)(delegate* unmanaged[Cdecl]<nint, nint, CFRange>)&MarkedRange, "{_NSRange=QQ}@:");
        ObjC.AddMethod(cls, "selectedRange", (nint)(delegate* unmanaged[Cdecl]<nint, nint, CFRange>)&SelectedRange, "{_NSRange=QQ}@:");
        ObjC.AddMethod(cls, "validAttributesForMarkedText", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&ValidAttributesForMarkedText, "@@:");
        ObjC.AddMethod(cls, "firstRectForCharacterRange:actualRange:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, CFRange, CFRange*, CGRect>)&FirstRectForCharacterRange, "{CGRect={CGPoint=dd}{CGSize=dd}}@:{_NSRange=QQ}^{_NSRange=QQ}");

        ObjC.AddProtocol(cls, "NSDraggingSource");
        ObjC.AddMethod(cls, "draggingSession:sourceOperationMaskForDraggingContext:",
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nuint>)&DraggingMask, "Q@:@q");

        // NSDraggingDestination methods
        ObjC.AddMethod(cls, "draggingEntered:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nuint>)&DraggingEntered, "Q@:@");
        ObjC.AddMethod(cls, "performDragOperation:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)&PerformDragOperation, "c@:@");

        // NSAccessibility container methods
        ObjC.AddMethod(cls, "isAccessibilityElement", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&ViewIsAccessibilityElement, "c@:");
        ObjC.AddMethod(cls, "accessibilityRole", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&ViewAccessibilityRole, "@@:");
        ObjC.AddMethod(cls, "accessibilityChildren", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&ViewAccessibilityChildren, "@@:");
        ObjC.AddMethod(cls, "accessibilityFocusedUIElement", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&ViewAccessibilityFocused, "@@:");
        ObjC.AddMethod(cls, "accessibilityHitTest:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, CGPoint, nint>)&ViewAccessibilityHitTest, "@@:{CGPoint=dd}");

        ObjC.RegisterClassPair(cls);
        _viewClass = cls;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte ViewIsAccessibilityElement(nint self, nint cmd) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityRole(nint self, nint cmd) => ObjC.NSString("AXGroup");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityChildren(nint self, nint cmd) =>
        ViewMap.TryGetValue(self, out MacOSSurface? s) && s._accessibility is { } ax ? ax.GetChildrenArrayForView() : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityFocused(nint self, nint cmd) =>
        ViewMap.TryGetValue(self, out MacOSSurface? s) && s._accessibility is { } ax ? ax.GetFocusedElementForView() : self;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ViewAccessibilityHitTest(nint self, nint cmd, CGPoint pt) =>
        ViewMap.TryGetValue(self, out MacOSSurface? s) && s._accessibility is { } ax ? ax.HitTestScreenPoint(pt) : self;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte IsFlipped(nint self, nint cmd) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AcceptsFirstResponder(nint self, nint cmd) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MouseMoved(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchPointer(SurfaceEventKind.PointerMove, ev, -1);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void MouseExited(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.SendSimple(SurfaceEventKind.PointerLeave);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void LeftDown(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchPointer(SurfaceEventKind.PointerDown, ev, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void LeftUp(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchPointer(SurfaceEventKind.PointerUp, ev, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RightDown(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchPointer(SurfaceEventKind.PointerDown, ev, 1);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RightUp(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchPointer(SurfaceEventKind.PointerUp, ev, 1);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void ScrollWheel(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchScroll(ev);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyDown(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchKey(SurfaceEventKind.KeyPressed, ev);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyUp(nint self, nint cmd, nint ev)
    {
        if (ViewMap.TryGetValue(self, out MacOSSurface? s)) s.DispatchKey(SurfaceEventKind.KeyReleased, ev);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DoCommandBySelector(nint self, nint cmd, nint selector) { }

    private static string ExtractString(nint strOrAttrStr)
    {
        if (strOrAttrStr == 0) return string.Empty;
        nint attrCls = ObjC.GetClass("NSAttributedString");
        if (ObjC.SendBool(strOrAttrStr, ObjC.Sel("isKindOfClass:"), attrCls) != 0)
        {
            strOrAttrStr = ObjC.SendNint(strOrAttrStr, ObjC.Sel("string"));
        }
        return ObjC.ReadNSString(strOrAttrStr);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void InsertText(nint self, nint cmd, nint str, CFRange replacementRange)
    {
        if (!ViewMap.TryGetValue(self, out MacOSSurface? s)) return;
        s._markedText = string.Empty;
        s._markedRange = new CFRange(AppKitConst.NSNotFound, 0);
        s.DispatchComposition(string.Empty, 0);
        s.DispatchTextInput(ExtractString(str));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetMarkedText(nint self, nint cmd, nint str, CFRange selectedRange, CFRange replacementRange)
    {
        if (!ViewMap.TryGetValue(self, out MacOSSurface? s)) return;
        string text = ExtractString(str);
        s._markedText = text;
        s._markedRange = text.Length > 0 ? new CFRange(0, text.Length) : new CFRange(AppKitConst.NSNotFound, 0);
        int caret = Math.Clamp((int)selectedRange.Location, 0, text.Length);
        s.DispatchComposition(text, caret);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void UnmarkText(nint self, nint cmd)
    {
        if (!ViewMap.TryGetValue(self, out MacOSSurface? s)) return;
        s._markedText = string.Empty;
        s._markedRange = new CFRange(AppKitConst.NSNotFound, 0);
        s.DispatchComposition(string.Empty, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte HasMarkedText(nint self, nint cmd) =>
        ViewMap.TryGetValue(self, out MacOSSurface? s) && s._markedText.Length > 0 ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static CFRange MarkedRange(nint self, nint cmd) =>
        ViewMap.TryGetValue(self, out MacOSSurface? s) ? s._markedRange : new CFRange(AppKitConst.NSNotFound, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static CFRange SelectedRange(nint self, nint cmd) => new(0, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ValidAttributesForMarkedText(nint self, nint cmd) =>
        ObjC.SendNint(ObjC.GetClass("NSArray"), ObjC.Sel("array"));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static CGRect FirstRectForCharacterRange(nint self, nint cmd, CFRange range, CFRange* actualRange)
    {
        if (actualRange != null) *actualRange = range;
        if (!ViewMap.TryGetValue(self, out MacOSSurface? s)) return default;
        var local = new CGRect(s._imeCaret.X, s._imeCaret.Y, Math.Max(1.0, s._imeCaret.W), Math.Max(16.0, s._imeCaret.H));
        CGRect winRect = ObjC.SendRect(self, ObjC.Sel("convertRect:toView:"), local, 0);
        return ObjC.SendRect(s._window.NsWindow, ObjC.Sel("convertRectToScreen:"), winRect);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint DraggingEntered(nint self, nint cmd, nint sender) => 1; // NSDragOperationCopy

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte PerformDragOperation(nint self, nint cmd, nint sender)
    {
        if (!ViewMap.TryGetValue(self, out MacOSSurface? s)) return 0;
        nint pb = ObjC.SendNint(sender, ObjC.Sel("draggingPasteboard"));
        var paths = MacFileUrls.Read(pb);
        if (paths.Length == 0) return 0;
        var point = ObjC.SendPoint(sender, ObjC.Sel("draggingLocation"));
        point = ObjC.SendPoint(self, ObjC.Sel("convertPoint:fromView:"), point, 0);
        s._window.Handler.FilesDropped(paths, point.X, point.Y);
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nuint DraggingMask(nint self, nint cmd, nint session, nint context) => 1; // copy only

    public bool BeginFileDrag(IReadOnlyList<string> paths)
    {
        const string begin = "beginDraggingSessionWithItems:event:source:";
        if (_disposed || _dragEvent == 0 || paths.Count == 0 || !ObjC.RespondsTo(_nsView, begin) ||
            !ObjC.InstancesRespondTo("NSDraggingItem", "setDraggingFrame:contents:")) return false;

        var point = EventPoint(_dragEvent);
        nint items = ObjC.SendNint(ObjC.GetClass("NSMutableArray"), ObjC.Sel("array"));
        nint workspace = ObjC.SendNint(ObjC.GetClass("NSWorkspace"), ObjC.Sel("sharedWorkspace"));
        foreach (string path in paths)
        {
            nint url = MacFileUrls.Create(path);
            if (url == 0) return false;
            nint icon = ObjC.SendNint(workspace, ObjC.Sel("iconForFile:"), ObjC.NSString(path));
            if (icon == 0) return false;
            nint alloc = ObjC.SendNint(ObjC.GetClass("NSDraggingItem"), ObjC.Sel("alloc"));
            nint item = ObjC.SendNint(alloc, ObjC.Sel("initWithPasteboardWriter:"), url);
            if (item == 0) return false;
            ObjC.SendVoid(item, ObjC.Sel("setDraggingFrame:contents:"), new CGRect(point.X - 16, point.Y - 16, 32, 32), icon);
            ObjC.SendVoid(items, ObjC.Sel("addObject:"), item);
            ObjC.Release(item);
        }
        return ObjC.SendNint(_nsView, ObjC.Sel(begin), items, _dragEvent, _nsView) != 0;
    }
}
