// Native macOS global menu bar (NSMenu / NSMenuItem) implementation for IAppMenu.
// Zero third-party dependencies, NativeAOT compatible via [UnmanagedCallersOnly].

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed unsafe class MacOSAppMenu : IAppMenu, IDisposable
{
    private const nuint ShiftMask = 1 << 17;
    private const nuint ControlMask = 1 << 18;
    private const nuint OptionMask = 1 << 19;
    private const nuint CommandMask = 1 << 20;

    private static readonly ConcurrentDictionary<nint, Action> ItemActions = new();
    private static nint _targetClass;
    private static nint _targetInstance;
    private readonly List<nint> _registeredTags = [];
    private nint _currentBar;
    private int _nextTag = 1000;
    private bool _disposed;

    public bool IsSupported => OperatingSystem.IsMacOS()
        && ObjC.GetClass("NSMenu") != 0
        && ObjC.GetClass("NSMenuItem") != 0;

    public void SetMenuBar(params AppMenuGroup[] menus)
    {
        if (!OperatingSystem.IsMacOS() || _disposed) return;
        ObjC.EnsureLoaded();
        if (!IsSupported) return;

        nint pool = ObjC.PushPool();
        try
        {
            ClearRegisteredActions();
            EnsureTarget();

            nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            if (nsApp == 0) return;

            nint bar = ObjC.SendNint(ObjC.SendNint(ObjC.GetClass("NSMenu"), ObjC.Sel("alloc")), ObjC.Sel("initWithTitle:"), ObjC.NSString(string.Empty));
            ObjC.SendVoid(bar, ObjC.Sel("setAutoenablesItems:"), (byte)0);

            foreach (AppMenuGroup group in menus)
            {
                nint topItem = ObjC.SendNint(ObjC.SendNint(ObjC.GetClass("NSMenuItem"), ObjC.Sel("alloc")), ObjC.Sel("init"));
                nint submenu = ObjC.SendNint(ObjC.SendNint(ObjC.GetClass("NSMenu"), ObjC.Sel("alloc")), ObjC.Sel("initWithTitle:"), ObjC.NSString(group.Title ?? string.Empty));
                ObjC.SendVoid(submenu, ObjC.Sel("setAutoenablesItems:"), (byte)0);

                foreach (AppMenuItem item in group.Items)
                {
                    if (item.IsSeparator)
                    {
                        nint sep = ObjC.SendNint(ObjC.GetClass("NSMenuItem"), ObjC.Sel("separatorItem"));
                        ObjC.SendVoid(submenu, ObjC.Sel("addItem:"), sep);
                        continue;
                    }

                    (string keyEq, nuint modMask) = ParseShortcut(item.Shortcut);
                    nint nsItem = ObjC.SendNint(
                        ObjC.SendNint(ObjC.GetClass("NSMenuItem"), ObjC.Sel("alloc")),
                        ObjC.Sel("initWithTitle:action:keyEquivalent:"),
                        ObjC.NSString(item.Label ?? string.Empty),
                        item.OnClick is not null ? ObjC.Sel("onAppMenuItem:") : 0,
                        ObjC.NSString(keyEq));

                    if (modMask != 0 && keyEq.Length > 0)
                    {
                        ObjC.SendVoid(nsItem, ObjC.Sel("setKeyEquivalentModifierMask:"), modMask);
                    }
                    ObjC.SendVoid(nsItem, ObjC.Sel("setEnabled:"), item.Enabled ? (byte)1 : (byte)0);
                    ObjC.SendVoid(nsItem, ObjC.Sel("setState:"), (nint)(item.Checked ? 1 : 0));

                    if (item.OnClick is { } cb)
                    {
                        nint tag = ++_nextTag;
                        ItemActions[tag] = cb;
                        _registeredTags.Add(tag);
                        ObjC.SendVoid(nsItem, ObjC.Sel("setTag:"), tag);
                        ObjC.SendVoid(nsItem, ObjC.Sel("setTarget:"), _targetInstance);
                    }

                    ObjC.SendVoid(submenu, ObjC.Sel("addItem:"), nsItem);
                    ObjC.Release(nsItem);
                }

                ObjC.SendVoid(topItem, ObjC.Sel("setSubmenu:"), submenu);
                ObjC.SendVoid(bar, ObjC.Sel("addItem:"), topItem);
                ObjC.Release(submenu);
                ObjC.Release(topItem);
            }

            ObjC.SendVoid(nsApp, ObjC.Sel("setMainMenu:"), bar);
            if (_currentBar != 0) ObjC.Release(_currentBar);
            _currentBar = bar;
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void Clear()
    {
        if (!OperatingSystem.IsMacOS() || _disposed) return;
        ClearRegisteredActions();
        if (_currentBar != 0)
        {
            nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            if (nsApp != 0) ObjC.SendVoid(nsApp, ObjC.Sel("setMainMenu:"), 0);
            ObjC.Release(_currentBar);
            _currentBar = 0;
        }
    }

    /// <summary>Parses a cross-platform shortcut string (e.g. "Cmd+Shift+S", "Ctrl+Q") into macOS keyEquivalent and NSEventModifierFlags.</summary>
    internal static (string KeyEquivalent, nuint ModifierMask) ParseShortcut(string? shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return (string.Empty, 0);
        nuint mask = 0;
        string key = string.Empty;
        foreach (string rawPart in shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string lower = rawPart.ToLowerInvariant();
            switch (lower)
            {
                case "cmd" or "command" or "super" or "meta":
                    mask |= CommandMask;
                    break;
                case "ctrl" or "control":
                    mask |= ControlMask;
                    break;
                case "alt" or "opt" or "option":
                    mask |= OptionMask;
                    break;
                case "shift":
                    mask |= ShiftMask;
                    break;
                default:
                    key = rawPart.Length == 1 ? lower : lower switch
                    {
                        "comma" => ",",
                        "period" => ".",
                        "enter" or "return" => "\r",
                        "tab" => "\t",
                        "esc" or "escape" => "\u001b",
                        "backspace" => "\u0008",
                        "space" => " ",
                        _ => lower,
                    };
                    break;
            }
        }
        return (key, mask);
    }

    private static void EnsureTarget()
    {
        if (_targetInstance != 0) return;
        nint cls = ObjC.GetClass("LunoAppMenuTarget");
        if (cls == 0)
        {
            cls = ObjC.AllocateClassPair("NSObject", "LunoAppMenuTarget");
            if (cls == 0) return;
            ObjC.AddMethod(cls, "onAppMenuItem:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnMenuItemClicked, "v@:@");
            ObjC.RegisterClassPair(cls);
        }
        _targetClass = cls;
        _targetInstance = ObjC.SendNint(ObjC.SendNint(_targetClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMenuItemClicked(nint self, nint cmd, nint sender)
    {
        if (sender == 0) return;
        nint tag = ObjC.SendNint(sender, ObjC.Sel("tag"));
        if (ItemActions.TryGetValue(tag, out Action? action))
        {
            action();
        }
    }

    private void ClearRegisteredActions()
    {
        foreach (nint tag in _registeredTags)
        {
            ItemActions.TryRemove(tag, out _);
        }
        _registeredTags.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Clear();
        _disposed = true;
    }
}
