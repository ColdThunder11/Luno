// Native macOS NSAccessibility bridge for VoiceOver and macOS Accessibility Inspector.
// Hand-written Objective-C LunoAccessibilityElement subclass (zero third-party bindings, NativeAOT compatible).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed unsafe class MacOSAccessibilityBridge : IDisposable
{
    private static readonly ConcurrentDictionary<nint, (MacOSAccessibilityBridge Bridge, int NodeId)> ElementMap = new();
    private static nint _elementClass;

    private readonly nint _nsWindow;
    private readonly nint _nsView;
    private readonly Dictionary<int, nint> _elements = [];
    private IAccessibilityTree? _tree;
    private bool _disposed;

    internal MacOSAccessibilityBridge(nint nsWindow, nint nsView)
    {
        _nsWindow = nsWindow;
        _nsView = nsView;
    }

    internal static bool IsSupported => OperatingSystem.IsMacOS() && ObjC.GetClass("NSAccessibilityElement") != 0;

    internal void SetTree(IAccessibilityTree? tree)
    {
        if (ReferenceEquals(_tree, tree)) return;
        if (_tree is not null) _tree.Changed -= OnTreeChanged;
        ReleaseElements();
        _tree = tree;
        if (_tree is not null) _tree.Changed += OnTreeChanged;
    }

    internal nint GetChildrenArrayForView()
    {
        if (_disposed || _tree is null) return 0;
        AccessibilityNode? root = _tree.GetNode(_tree.RootId);
        return root is null ? 0 : BuildChildArray(root.ChildIds);
    }

    internal nint GetFocusedElementForView()
    {
        if (_disposed || _tree is null) return _nsView;
        int focusedId = _tree.FocusedId;
        return focusedId == _tree.RootId ? _nsView : GetOrCreateElement(focusedId);
    }

    internal nint HitTestScreenPoint(CGPoint screenPt)
    {
        if (_disposed || _tree is null || _nsWindow == 0 || _nsView == 0) return _nsView;
        CGPoint winPt = ObjC.SendPoint(_nsWindow, ObjC.Sel("convertPointFromScreen:"), screenPt);
        CGPoint viewPt = ObjC.SendPoint(_nsView, ObjC.Sel("convertPoint:fromView:"), winPt, 0);
        int hitId = _tree.HitTest(viewPt.X, viewPt.Y);
        return hitId == _tree.RootId ? _nsView : GetOrCreateElement(hitId);
    }

    internal static string RoleName(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Window => "AXWindow",
        AccessibilityRole.Group => "AXGroup",
        AccessibilityRole.Text => "AXStaticText",
        AccessibilityRole.Button => "AXButton",
        AccessibilityRole.CheckBox => "AXCheckBox",
        AccessibilityRole.Switch => "AXCheckBox",
        AccessibilityRole.TextInput => "AXTextField",
        AccessibilityRole.TextArea => "AXTextArea",
        AccessibilityRole.Slider => "AXSlider",
        AccessibilityRole.ProgressBar => "AXProgressIndicator",
        AccessibilityRole.TabList => "AXTabGroup",
        AccessibilityRole.Tab => "AXRadioButton",
        AccessibilityRole.List => "AXList",
        AccessibilityRole.ListItem => "AXRow",
        AccessibilityRole.Tree => "AXOutline",
        AccessibilityRole.TreeItem => "AXRow",
        AccessibilityRole.DataGrid => "AXTable",
        AccessibilityRole.Menu => "AXMenu",
        AccessibilityRole.MenuItem => "AXMenuItem",
        AccessibilityRole.Dialog => "AXSheet",
        AccessibilityRole.ComboBox => "AXPopUpButton",
        AccessibilityRole.Image => "AXImage",
        AccessibilityRole.Link => "AXLink",
        AccessibilityRole.ScrollBar => "AXScrollBar",
        AccessibilityRole.Separator => "AXSplitter",
        AccessibilityRole.Toolbar => "AXToolbar",
        _ => "AXGroup",
    };

    internal static string? SubroleName(AccessibilityRole role, AccessibilityState state)
    {
        if (role == AccessibilityRole.Switch) return "AXSwitch";
        if (role == AccessibilityRole.TextInput && (state & AccessibilityState.Password) != 0) return "AXSecureTextField";
        if (role == AccessibilityRole.Dialog) return "AXDialog";
        if (role == AccessibilityRole.Tab) return "AXTabButton";
        return null;
    }

    private void OnTreeChanged(AccessibilityEvent e)
    {
        if (_disposed || _tree is null || ObjC.NSAccessibilityPostNotification == null) return;
        nint target = e.NodeId == _tree.RootId ? _nsView : GetOrCreateElement(e.NodeId);
        if (target == 0) target = _nsView;

        nint pool = ObjC.PushPool();
        try
        {
            switch (e.Kind)
            {
                case AccessibilityEventKind.FocusChanged:
                    ObjC.NSAccessibilityPostNotification(target, ObjC.NSString("AXFocusedUIElementChanged"));
                    break;
                case AccessibilityEventKind.ValueChanged:
                    ObjC.NSAccessibilityPostNotification(target, ObjC.NSString("AXValueChanged"));
                    break;
                case AccessibilityEventKind.NameChanged:
                    ObjC.NSAccessibilityPostNotification(target, ObjC.NSString("AXTitleChanged"));
                    break;
                case AccessibilityEventKind.StateChanged:
                    ObjC.NSAccessibilityPostNotification(target, ObjC.NSString("AXValueChanged"));
                    break;
                case AccessibilityEventKind.StructureChanged:
                    PruneDetachedElements();
                    ObjC.NSAccessibilityPostNotification(_nsView, ObjC.NSString("AXLayoutChanged"));
                    break;
                case AccessibilityEventKind.LiveRegionChanged:
                    ObjC.NSAccessibilityPostNotification(target, ObjC.NSString("AXLiveRegionChanged"));
                    break;
            }
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    private nint GetOrCreateElement(int nodeId)
    {
        if (_elements.TryGetValue(nodeId, out nint existing)) return existing;
        EnsureElementClass();
        if (_elementClass == 0) return 0;

        nint el = ObjC.SendNint(ObjC.SendNint(_elementClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
        if (el == 0) return 0;
        _elements[nodeId] = el;
        ElementMap[el] = (this, nodeId);
        return el;
    }

    private nint BuildChildArray(int[] childIds)
    {
        nint arr = ObjC.SendNint(ObjC.GetClass("NSMutableArray"), ObjC.Sel("arrayWithCapacity:"), (nuint)childIds.Length);
        for (int i = 0; i < childIds.Length; i++)
        {
            nint child = GetOrCreateElement(childIds[i]);
            if (child != 0)
            {
                ObjC.SendVoid(arr, ObjC.Sel("addObject:"), child);
            }
        }
        return arr;
    }

    private CGRect ToScreenFrame(Rect dip)
    {
        if (_nsWindow == 0 || _nsView == 0) return default;
        var viewRect = new CGRect(dip.X, dip.Y, Math.Max(0, dip.W), Math.Max(0, dip.H));
        CGRect winRect = ObjC.SendRect(_nsView, ObjC.Sel("convertRect:toView:"), viewRect, 0);
        return ObjC.SendRect(_nsWindow, ObjC.Sel("convertRectToScreen:"), winRect);
    }

    private void PruneDetachedElements()
    {
        if (_tree is null || _elements.Count == 0) return;
        List<int>? stale = null;
        foreach (int id in _elements.Keys)
        {
            if (_tree.GetNode(id) is null)
            {
                stale ??= [];
                stale.Add(id);
            }
        }
        if (stale is null) return;
        foreach (int id in stale)
        {
            if (_elements.Remove(id, out nint ptr))
            {
                ElementMap.TryRemove(ptr, out _);
                ObjC.Release(ptr);
            }
        }
    }

    private void ReleaseElements()
    {
        foreach (nint ptr in _elements.Values)
        {
            ElementMap.TryRemove(ptr, out _);
            ObjC.Release(ptr);
        }
        _elements.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_tree is not null)
        {
            _tree.Changed -= OnTreeChanged;
            _tree = null;
        }
        ReleaseElements();
    }

    // ---- Dynamic NSAccessibilityElement subclass registration ----

    private static void EnsureElementClass()
    {
        if (_elementClass != 0) return;
        nint existing = ObjC.GetClass("LunoAccessibilityElement");
        if (existing != 0)
        {
            _elementClass = existing;
            return;
        }
        string superCls = ObjC.GetClass("NSAccessibilityElement") != 0 ? "NSAccessibilityElement" : "NSObject";
        nint cls = ObjC.AllocateClassPair(superCls, "LunoAccessibilityElement");
        if (cls == 0) return;

        ObjC.AddMethod(cls, "isAccessibilityElement", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AxIsElement, "c@:");
        ObjC.AddMethod(cls, "accessibilityRole", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxRole, "@@:");
        ObjC.AddMethod(cls, "accessibilitySubrole", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxSubrole, "@@:");
        ObjC.AddMethod(cls, "accessibilityLabel", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxLabel, "@@:");
        ObjC.AddMethod(cls, "accessibilityTitle", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxLabel, "@@:");
        ObjC.AddMethod(cls, "accessibilityHelp", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxHelp, "@@:");
        ObjC.AddMethod(cls, "accessibilityIdentifier", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxIdentifier, "@@:");
        ObjC.AddMethod(cls, "accessibilityValue", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxValue, "@@:");
        ObjC.AddMethod(cls, "setAccessibilityValue:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&AxSetValue, "v@:@");
        ObjC.AddMethod(cls, "accessibilityMinValue", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxMinValue, "@@:");
        ObjC.AddMethod(cls, "accessibilityMaxValue", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxMaxValue, "@@:");
        ObjC.AddMethod(cls, "accessibilityEnabled", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AxEnabled, "c@:");
        ObjC.AddMethod(cls, "accessibilityFocused", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AxFocused, "c@:");
        ObjC.AddMethod(cls, "setAccessibilityFocused:", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte, void>)&AxSetFocused, "v@:c");
        ObjC.AddMethod(cls, "accessibilitySelected", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AxSelected, "c@:");
        ObjC.AddMethod(cls, "accessibilityFrame", (nint)(delegate* unmanaged[Cdecl]<nint, nint, CGRect>)&AxFrame, "{CGRect={CGPoint=dd}{CGSize=dd}}@:");
        ObjC.AddMethod(cls, "accessibilityParent", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxParent, "@@:");
        ObjC.AddMethod(cls, "accessibilityChildren", (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint>)&AxChildren, "@@:");
        ObjC.AddMethod(cls, "accessibilityPerformPress", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AxPerformPress, "c@:");
        ObjC.AddMethod(cls, "accessibilityPerformIncrement", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AxPerformIncrement, "c@:");
        ObjC.AddMethod(cls, "accessibilityPerformDecrement", (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte>)&AxPerformDecrement, "c@:");

        ObjC.RegisterClassPair(cls);
        _elementClass = cls;
    }

    private static bool TryGetNode(nint self, out MacOSAccessibilityBridge bridge, out AccessibilityNode node)
    {
        if (ElementMap.TryGetValue(self, out var pair) && !pair.Bridge._disposed && pair.Bridge._tree?.GetNode(pair.NodeId) is { } n)
        {
            bridge = pair.Bridge;
            node = n;
            return true;
        }
        bridge = null!;
        node = null!;
        return false;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AxIsElement(nint self, nint cmd) => TryGetNode(self, out _, out _) ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxRole(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) ? ObjC.NSString(RoleName(n.Role)) : ObjC.NSString("AXGroup");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxSubrole(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && SubroleName(n.Role, n.State) is { } sub ? ObjC.NSString(sub) : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxLabel(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) ? ObjC.NSString(n.Name) : ObjC.NSString(string.Empty);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxHelp(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && !string.IsNullOrEmpty(n.Description) ? ObjC.NSString(n.Description) : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxIdentifier(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && !string.IsNullOrEmpty(n.AutomationId) ? ObjC.NSString(n.AutomationId) : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxValue(nint self, nint cmd)
    {
        if (!TryGetNode(self, out _, out var n)) return 0;
        if ((n.State & AccessibilityState.HasToggle) != 0)
        {
            return ObjC.SendNint(ObjC.GetClass("NSNumber"), ObjC.Sel("numberWithInt:"), (n.State & AccessibilityState.Checked) != 0 ? 1 : 0);
        }
        if (n.NumericValue is { } num)
        {
            return ObjC.SendNint(ObjC.GetClass("NSNumber"), ObjC.Sel("numberWithDouble:"), num);
        }
        if ((n.State & AccessibilityState.HasValue) != 0 || !string.IsNullOrEmpty(n.Value))
        {
            return ObjC.NSString(n.Value);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AxSetValue(nint self, nint cmd, nint nsValue)
    {
        if (!TryGetNode(self, out var bridge, out var n) || bridge._tree is null || nsValue == 0) return;
        if ((n.State & AccessibilityState.HasRange) != 0 && ObjC.RespondsTo(nsValue, "doubleValue"))
        {
            double val = ObjC.SendDouble(nsValue, ObjC.Sel("doubleValue"));
            bridge._tree.PerformAction(n.Id, AccessibilityAction.SetNumericValue, numericArg: val);
        }
        else if (ObjC.RespondsTo(nsValue, "UTF8String"))
        {
            bridge._tree.PerformAction(n.Id, AccessibilityAction.SetValue, stringArg: ObjC.ReadNSString(nsValue));
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxMinValue(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && n.MinValue is { } min
            ? ObjC.SendNint(ObjC.GetClass("NSNumber"), ObjC.Sel("numberWithDouble:"), min)
            : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxMaxValue(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && n.MaxValue is { } max
            ? ObjC.SendNint(ObjC.GetClass("NSNumber"), ObjC.Sel("numberWithDouble:"), max)
            : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AxEnabled(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && (n.State & AccessibilityState.Disabled) == 0 ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AxFocused(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && (n.State & AccessibilityState.Focused) != 0 ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void AxSetFocused(nint self, nint cmd, byte focused)
    {
        if (focused != 0 && TryGetNode(self, out var bridge, out var n))
        {
            bridge._tree?.PerformAction(n.Id, AccessibilityAction.Focus);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AxSelected(nint self, nint cmd) =>
        TryGetNode(self, out _, out var n) && (n.State & AccessibilityState.Selected) != 0 ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static CGRect AxFrame(nint self, nint cmd) =>
        TryGetNode(self, out var bridge, out var n) ? bridge.ToScreenFrame(n.BoundsDip) : default;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxParent(nint self, nint cmd)
    {
        if (!TryGetNode(self, out var bridge, out var n) || bridge._tree is null) return 0;
        return n.ParentId == bridge._tree.RootId ? bridge._nsView : bridge.GetOrCreateElement(n.ParentId);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint AxChildren(nint self, nint cmd) =>
        TryGetNode(self, out var bridge, out var n) ? bridge.BuildChildArray(n.ChildIds) : 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AxPerformPress(nint self, nint cmd)
    {
        if (!TryGetNode(self, out var bridge, out var n) || bridge._tree is null) return 0;
        AccessibilityAction action = (n.State & AccessibilityState.HasToggle) != 0
            ? AccessibilityAction.Toggle
            : AccessibilityAction.Click;
        return bridge._tree.PerformAction(n.Id, action) ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AxPerformIncrement(nint self, nint cmd) =>
        TryGetNode(self, out var bridge, out var n) && bridge._tree?.PerformAction(n.Id, AccessibilityAction.Increment) == true ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte AxPerformDecrement(nint self, nint cmd) =>
        TryGetNode(self, out var bridge, out var n) && bridge._tree?.PerformAction(n.Id, AccessibilityAction.Decrement) == true ? (byte)1 : (byte)0;
}
