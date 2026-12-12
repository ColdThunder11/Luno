// Native macOS top menu-bar status icon (ITrayIcon) backed by NSStatusBar / NSStatusItem:
//   - Custom RGBA8888 icon (18pt Retina NSImage, optional template mode for dark/light menu bar adaptation)
//   - Title & badge text displayed next to the menu-bar icon
//   - Left-click & right-click callbacks via NativeAOT-safe Objective-C target class
//   - Native NSMenu popup menu (items, separators, enabled/checked states)
//   - Show/hide Visible toggle and ShowBalloon routing through MacOSNotificationCenter

using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed unsafe class MacOSTrayIcon : ITrayIcon
{
    private const uint CGBitmapByteOrder32Big = 4u << 12;
    private const uint CGImageAlphaPremultipliedLast = 1u;
    private const nuint NSEventTypeRightMouseUp = 4;
    private const nuint NSEventMaskLeftMouseUp = 1u << 2;
    private const nuint NSEventMaskRightMouseUp = 1u << 4;

    private static readonly object TargetClassGate = new();
    private static nint _targetClass;
    private static readonly ConcurrentDictionary<nint, MacOSTrayIcon> Targets = new();

    private readonly MacOSBackend _backend;
    internal static bool IsSupported => ObjC.RespondsTo(ObjC.GetClass("NSStatusBar"), "systemStatusBar") &&
        ObjC.InstancesRespondTo("NSStatusBar", "statusItemWithLength:") &&
        ObjC.InstancesRespondTo("NSStatusItem", "button");

    private nint _statusItem;
    private nint _targetObj;
    private nint _menu;

    private bool _visible = true;
    private string _tooltip;
    private string _title = string.Empty;
    private string _badge = string.Empty;
    private bool _hasImage;
    private TrayMenuItem[] _items = [];
    private bool _disposed;

    public event Action? Clicked;
    public event Action? RightClicked;

    internal MacOSTrayIcon(MacOSBackend backend, string tooltip, Action? onClick, Action? onRightClick)
    {
        _backend = backend;
        _tooltip = tooltip ?? string.Empty;
        if (onClick is not null) Clicked += onClick;
        if (onRightClick is not null) RightClicked += onRightClick;

        if (!OperatingSystem.IsMacOS()) return;
        ObjC.EnsureLoaded();
        if (!IsSupported) return;
        EnsureTargetClass();

        nint pool = ObjC.PushPool();
        try
        {
            nint bar = ObjC.SendNint(ObjC.GetClass("NSStatusBar"), ObjC.Sel("systemStatusBar"));
            _statusItem = ObjC.SendNint(bar, ObjC.Sel("statusItemWithLength:"), -1.0); // NSVariableStatusItemLength
            if (_statusItem == 0) return;
            ObjC.Retain(_statusItem);

            _targetObj = ObjC.SendNint(ObjC.SendNint(_targetClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
            Targets[_targetObj] = this;

            nint btn = ObjC.SendNint(_statusItem, ObjC.Sel("button"));
            if (btn != 0)
            {
                ObjC.SendVoid(btn, ObjC.Sel("setTarget:"), _targetObj);
                ObjC.SendVoid(btn, ObjC.Sel("setAction:"), ObjC.Sel("onTrayButton:"));
                ObjC.SendVoid(btn, ObjC.Sel("sendActionOn:"), NSEventMaskLeftMouseUp | NSEventMaskRightMouseUp);
                ObjC.SendVoid(btn, ObjC.Sel("setToolTip:"), ObjC.NSString(_tooltip));
            }
            UpdateButtonTitle();
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public bool Visible
    {
        get => _visible;
        set
        {
            if (_disposed || _visible == value) return;
            _visible = value;
            if (_statusItem == 0 || !OperatingSystem.IsMacOS()) return;

            nint pool = ObjC.PushPool();
            try
            {
                if (!ObjC.RespondsTo(_statusItem, "setVisible:")) return;
                ObjC.SendVoid(_statusItem, ObjC.Sel("setVisible:"), (byte)(value ? 1 : 0));
            }
            finally
            {
                ObjC.PopPool(pool);
            }
        }
    }

    public string Tooltip
    {
        get => _tooltip;
        set
        {
            _tooltip = value ?? string.Empty;
            if (_disposed || _statusItem == 0 || !OperatingSystem.IsMacOS()) return;
            nint pool = ObjC.PushPool();
            try
            {
                nint btn = ObjC.SendNint(_statusItem, ObjC.Sel("button"));
                if (btn != 0)
                {
                    ObjC.SendVoid(btn, ObjC.Sel("setToolTip:"), ObjC.NSString(_tooltip));
                }
            }
            finally
            {
                ObjC.PopPool(pool);
            }
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            UpdateButtonTitle();
        }
    }

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height, bool templateOnMacOS = false)
    {
        if (_disposed || _statusItem == 0 || !OperatingSystem.IsMacOS()) return;

        nint pool = ObjC.PushPool();
        try
        {
            nint btn = ObjC.SendNint(_statusItem, ObjC.Sel("button"));
            if (btn == 0) return;

            if (rgbaPixels.IsEmpty || width <= 0 || height <= 0 || rgbaPixels.Length < width * height * 4)
            {
                ObjC.SendVoid(btn, ObjC.Sel("setImage:"), 0);
                _hasImage = false;
                UpdateButtonTitle();
                return;
            }

            byte[] premul = new byte[width * height * 4];
            for (int i = 0; i < premul.Length; i += 4)
            {
                byte a = rgbaPixels[i + 3];
                if (a == 255)
                {
                    premul[i] = rgbaPixels[i];
                    premul[i + 1] = rgbaPixels[i + 1];
                    premul[i + 2] = rgbaPixels[i + 2];
                    premul[i + 3] = 255;
                }
                else if (a > 0)
                {
                    premul[i] = (byte)((rgbaPixels[i] * a + 127) / 255);
                    premul[i + 1] = (byte)((rgbaPixels[i + 1] * a + 127) / 255);
                    premul[i + 2] = (byte)((rgbaPixels[i + 2] * a + 127) / 255);
                    premul[i + 3] = a;
                }
            }

            nint cs = ObjC.CGColorSpaceCreateWithName(ObjC.KCGColorSpaceSRGB);
            fixed (byte* p = premul)
            {
                nint ctx = ObjC.CGBitmapContextCreate(p, (nuint)width, (nuint)height, 8, (nuint)(width * 4), cs, CGBitmapByteOrder32Big | CGImageAlphaPremultipliedLast);
                if (ctx != 0)
                {
                    nint cgImg = ObjC.CGBitmapContextCreateImage(ctx);
                    if (cgImg != 0)
                    {
                        nint nsImgAlloc = ObjC.SendNint(ObjC.GetClass("NSImage"), ObjC.Sel("alloc"));
                        // Standard macOS menu-bar icon size is 18x18 points (Retina uses full pixel density).
                        nint nsImg = ObjC.SendInitWithCGImage(nsImgAlloc, ObjC.Sel("initWithCGImage:size:"), cgImg, new CGSize(18, 18));
                        if (nsImg != 0)
                        {
                            ObjC.SendVoid(nsImg, ObjC.Sel("setTemplate:"), (byte)(templateOnMacOS ? 1 : 0));
                            ObjC.SendVoid(btn, ObjC.Sel("setImage:"), nsImg);
                            ObjC.Release(nsImg);
                            _hasImage = true;
                        }
                        ObjC.CGImageRelease(cgImg);
                    }
                    ObjC.CGContextRelease(ctx);
                }
            }
            ObjC.CGColorSpaceRelease(cs);
            UpdateButtonTitle();
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void SetBadge(string? label)
    {
        if (_disposed) return;
        string normalized = string.IsNullOrWhiteSpace(label) ? string.Empty : label.Trim();
        if (normalized == _badge) return;
        _badge = normalized;
        UpdateButtonTitle();
    }

    public void SetMenu(params TrayMenuItem[] items)
    {
        if (_disposed) return;
        _items = items ?? [];
        if (_statusItem == 0 || !OperatingSystem.IsMacOS()) return;

        nint pool = ObjC.PushPool();
        try
        {
            if (_menu != 0)
            {
                ObjC.Release(_menu);
                _menu = 0;
            }
            if (_items.Length == 0) return;

            _menu = ObjC.AllocInit("NSMenu");
            ObjC.SendVoid(_menu, ObjC.Sel("setAutoenablesItems:"), (byte)0);

            nint miCls = ObjC.GetClass("NSMenuItem");
            nint initSel = ObjC.Sel("initWithTitle:action:keyEquivalent:");
            nint sepSel = ObjC.Sel("separatorItem");
            nint actionSel = ObjC.Sel("onMenuItem:");
            nint emptyStr = ObjC.NSString(string.Empty);

            for (int i = 0; i < _items.Length; i++)
            {
                TrayMenuItem item = _items[i];
                if (item.IsSeparator)
                {
                    nint sep = ObjC.SendNint(miCls, sepSel);
                    ObjC.SendVoid(_menu, ObjC.Sel("addItem:"), sep);
                    continue;
                }

                nint miAlloc = ObjC.SendNint(miCls, ObjC.Sel("alloc"));
                nint mi = ObjC.SendNint(miAlloc, initSel, ObjC.NSString(item.Label), actionSel, emptyStr);
                ObjC.SendVoid(mi, ObjC.Sel("setTarget:"), _targetObj);
                ObjC.SendVoid(mi, ObjC.Sel("setTag:"), (nint)i);
                ObjC.SendVoid(mi, ObjC.Sel("setEnabled:"), (byte)(item.Enabled ? 1 : 0));
                ObjC.SendVoid(mi, ObjC.Sel("setState:"), (nint)(item.Checked ? 1 : 0));
                ObjC.SendVoid(_menu, ObjC.Sel("addItem:"), mi);
                ObjC.Release(mi);
            }
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed) return;
        _backend.Notifications.Show(new Notification(Guid.NewGuid().ToString("N"), title, text));
    }

    private void UpdateButtonTitle()
    {
        if (_disposed || _statusItem == 0 || !OperatingSystem.IsMacOS()) return;
        nint pool = ObjC.PushPool();
        try
        {
            nint btn = ObjC.SendNint(_statusItem, ObjC.Sel("button"));
            if (btn == 0) return;

            string display = FormatMenuBarTitle(_title, _badge, _hasImage, _tooltip);
            ObjC.SendVoid(btn, ObjC.Sel("setTitle:"), ObjC.NSString(display));
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    /// <summary>Formats the compact title shown beside the macOS menu-bar icon.</summary>
    internal static string FormatMenuBarTitle(string title, string badge, bool hasImage, string tooltip)
    {
        bool hasTitle = !string.IsNullOrWhiteSpace(title);
        bool hasBadge = !string.IsNullOrWhiteSpace(badge);
        if (hasTitle && hasBadge) return $" {title.Trim()} ({badge.Trim()})";
        if (hasTitle) return hasImage ? $" {title.Trim()}" : title.Trim();
        if (hasBadge) return hasImage ? $" {badge.Trim()}" : badge.Trim();
        if (hasImage) return string.Empty;
        return string.IsNullOrWhiteSpace(tooltip) ? "L" : tooltip.Trim()[..Math.Min(2, tooltip.Trim().Length)];
    }

    private void HandleTrayButtonClick()
    {
        if (_disposed || _statusItem == 0) return;
        nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
        nint ev = nsApp != 0 ? ObjC.SendNint(nsApp, ObjC.Sel("currentEvent")) : 0;
        nuint evType = ev != 0 ? ObjC.SendNuint(ev, ObjC.Sel("type")) : 0;

        if (evType == NSEventTypeRightMouseUp)
        {
            RightClicked?.Invoke();
            if (_menu != 0)
            {
                ObjC.SendVoid(_statusItem, ObjC.Sel("popUpStatusItemMenu:"), _menu);
            }
            return;
        }

        if (Clicked is not null)
        {
            Clicked.Invoke();
        }
        else if (_menu != 0)
        {
            ObjC.SendVoid(_statusItem, ObjC.Sel("popUpStatusItemMenu:"), _menu);
        }
    }

    private void HandleMenuItemClick(nint sender)
    {
        if (_disposed || sender == 0) return;
        int idx = (int)ObjC.SendNint(sender, ObjC.Sel("tag"));
        if (idx >= 0 && idx < _items.Length)
        {
            _items[idx].OnClick?.Invoke();
        }
    }

    private static void EnsureTargetClass()
    {
        if (_targetClass != 0) return;
        lock (TargetClassGate)
        {
            if (_targetClass != 0) return;
            nint cls = ObjC.AllocateClassPair("NSObject", "LunoTrayTarget");
            ObjC.AddMethod(cls, "onTrayButton:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnTrayButton, "v@:@");
            ObjC.AddMethod(cls, "onMenuItem:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnMenuItem, "v@:@");
            ObjC.RegisterClassPair(cls);
            _targetClass = cls;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnTrayButton(nint self, nint sel, nint sender)
    {
        if (Targets.TryGetValue(self, out MacOSTrayIcon? tray))
        {
            tray.HandleTrayButtonClick();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMenuItem(nint self, nint sel, nint sender)
    {
        if (Targets.TryGetValue(self, out MacOSTrayIcon? tray))
        {
            tray.HandleMenuItemClick(sender);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (OperatingSystem.IsMacOS())
        {
            nint pool = ObjC.PushPool();
            try
            {
                if (_statusItem != 0)
                {
                    nint bar = ObjC.SendNint(ObjC.GetClass("NSStatusBar"), ObjC.Sel("systemStatusBar"));
                    ObjC.SendVoid(bar, ObjC.Sel("removeStatusItem:"), _statusItem);
                    ObjC.Release(_statusItem);
                    _statusItem = 0;
                }
                if (_menu != 0)
                {
                    ObjC.Release(_menu);
                    _menu = 0;
                }
                if (_targetObj != 0)
                {
                    Targets.TryRemove(_targetObj, out _);
                    ObjC.Release(_targetObj);
                    _targetObj = 0;
                }
            }
            finally
            {
                ObjC.PopPool(pool);
            }
        }
        _backend.RemoveTrayIcon(this);
    }
}
