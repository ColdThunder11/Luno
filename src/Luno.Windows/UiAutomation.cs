// Hand-written NativeAOT-compatible Windows UI Automation (UIA) server-side provider bridge.
// Implements IRawElementProviderSimple, IRawElementProviderFragment, IRawElementProviderFragmentRoot,
// IInvokeProvider, IToggleProvider, IValueProvider, and IRangeValueProvider via fixed unmanaged COM vtables.

using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Luno.Core;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct VARIANT
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(2)] public ushort wReserved1;
    [FieldOffset(4)] public ushort wReserved2;
    [FieldOffset(6)] public ushort wReserved3;
    [FieldOffset(8)] public int lVal;
    [FieldOffset(8)] public double dblVal;
    [FieldOffset(8)] public nint bstrVal;
    [FieldOffset(8)] public short boolVal;

    public const ushort VT_EMPTY = 0;
    public const ushort VT_I4 = 3;
    public const ushort VT_R8 = 5;
    public const ushort VT_BSTR = 8;
    public const ushort VT_BOOL = 11;

    public static VARIANT FromInt(int value) => new() { vt = VT_I4, lVal = value };
    public static VARIANT FromBool(bool value) => new() { vt = VT_BOOL, boolVal = value ? (short)-1 : (short)0 };
    public static VARIANT FromDouble(double value) => new() { vt = VT_R8, dblVal = value };

    public static unsafe VARIANT FromString(string? text)
    {
        text ??= string.Empty;
        fixed (char* p = text)
        {
            return new VARIANT { vt = VT_BSTR, bstrVal = Win32.SysAllocStringLen(p, (uint)text.Length) };
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct UiaRect
{
    public double left;
    public double top;
    public double width;
    public double height;
}

internal sealed unsafe class Win32UiaBridge : IDisposable
{
    internal const uint WmGetObject = 0x003D;
    internal const int UiaRootObjectId = -25;
    private const int UiaAppendRuntimeId = 3;

    // ProviderOptions
    private const int ProviderOptionsServerSide = 0x2;
    private const int ProviderOptionsUseComThreading = 0x20;

    // NavigateDirection
    private const int NavParent = 0;
    private const int NavNextSibling = 1;
    private const int NavPreviousSibling = 2;
    private const int NavFirstChild = 3;
    private const int NavLastChild = 4;

    // UIA Pattern IDs
    internal const int PatternInvoke = 10000;
    internal const int PatternValue = 10002;
    internal const int PatternRangeValue = 10003;
    internal const int PatternToggle = 10015;

    // UIA Property IDs
    internal const int PropControlType = 30003;
    internal const int PropName = 30005;
    internal const int PropHasKeyboardFocus = 30008;
    internal const int PropIsKeyboardFocusable = 30009;
    internal const int PropIsEnabled = 30010;
    internal const int PropAutomationId = 30011;
    internal const int PropHelpText = 30013;
    internal const int PropIsControlElement = 30016;
    internal const int PropIsContentElement = 30017;
    internal const int PropIsPassword = 30019;
    internal const int PropIsOffscreen = 30022;
    internal const int PropLiveSetting = 30135;

    // UIA Event IDs
    private const int EventFocusChanged = 20005;
    private const int EventLiveRegionChanged = 20024;
    private const int StructureChangeChildrenInvalidated = 1;

    private const int S_OK = 0;
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int E_POINTER = unchecked((int)0x80004003);
    private const int E_INVALIDARG = unchecked((int)0x80070057);
    private const int UIA_E_ELEMENTNOTAVAILABLE = unchecked((int)0x80040201);
    private const int UIA_E_ELEMENTNOTENABLED = unchecked((int)0x80040200);

    private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IID_IRawElementProviderSimple = new("D6DD68D1-86FD-4332-8666-9ABEDEA2D24C");
    private static readonly Guid IID_IRawElementProviderFragment = new("F7063DA8-8359-439C-9297-BBC5299A7D87");
    private static readonly Guid IID_IRawElementProviderFragmentRoot = new("620CE2A5-AB8F-40A9-86CB-DE3C75599B58");
    private static readonly Guid IID_IInvokeProvider = new("54FCB24B-E18E-47A2-B4D3-ECCBE77599A2");
    private static readonly Guid IID_IToggleProvider = new("56D00BD0-C4F4-433C-A836-1A52A57E0892");
    private static readonly Guid IID_IValueProvider = new("C7935180-6FB3-4201-B174-7DF73ADBF64A");
    private static readonly Guid IID_IRangeValueProvider = new("36DC7AEF-33E6-4691-AFE1-2BE7274B3D33");

    private static readonly nint* SimpleVtbl = BuildSimpleVtbl();
    private static readonly nint* FragmentVtbl = BuildFragmentVtbl();
    private static readonly nint* RootVtbl = BuildRootVtbl();
    private static readonly nint* InvokeVtbl = BuildInvokeVtbl();
    private static readonly nint* ToggleVtbl = BuildToggleVtbl();
    private static readonly nint* ValueVtbl = BuildValueVtbl();
    private static readonly nint* RangeVtbl = BuildRangeVtbl();

    [StructLayout(LayoutKind.Sequential)]
    private struct NodeComObj
    {
        public nint* SimpleVtbl;   // offset 0
        public nint* FragmentVtbl; // offset 8
        public nint* RootVtbl;     // offset 16
        public int RefCount;       // offset 24
        public int NodeId;         // offset 28
        public nint BridgeHandle;  // offset 32 (GCHandle to Win32UiaBridge)
        public byte IsRoot;        // offset 40
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PatternComObj
    {
        public nint* Vtbl;
        public int RefCount;
        public int NodeId;
        public nint BridgeHandle;
        public int PatternId;
    }

    private static readonly ConcurrentDictionary<nint, Win32UiaBridge> LiveBridges = new();
    private static long _nextBridgeId;

    private readonly nint _hwnd;
    private readonly Func<int> _getDpi;
    private readonly nint _bridgeId;
    private IAccessibilityTree? _tree;
    private bool _disposed;

    internal Win32UiaBridge(nint hwnd, Func<int> getDpi)
    {
        _hwnd = hwnd;
        _getDpi = getDpi;
        _bridgeId = (nint)Interlocked.Increment(ref _nextBridgeId);
        LiveBridges[_bridgeId] = this;
    }

    internal void SetTree(IAccessibilityTree? tree)
    {
        if (ReferenceEquals(_tree, tree)) return;
        if (_tree is not null) _tree.Changed -= OnTreeChanged;
        _tree = tree;
        if (_tree is not null) _tree.Changed += OnTreeChanged;
    }

    internal nint HandleWmGetObject(nuint wParam, nint lParam)
    {
        if (_disposed || _tree is null || (int)lParam != UiaRootObjectId)
        {
            return 0;
        }
        NodeComObj* root = CreateNodeProvider(_tree.RootId, isRoot: true);
        if (root == null) return 0;
        try
        {
            return Win32.UiaReturnRawElementProvider(_hwnd, wParam, lParam, (nint)root);
        }
        finally
        {
            ReleaseNode(root);
        }
    }

    internal nint CreateTestNodeProvider(int nodeId)
    {
        if (_tree is null) return 0;
        return (nint)CreateNodeProvider(nodeId, isRoot: nodeId == _tree.RootId);
    }

    internal static void ReleaseTestProvider(nint ptr)
    {
        if (ptr != 0) ReleaseNode((NodeComObj*)ptr);
    }

    private void OnTreeChanged(AccessibilityEvent e)
    {
        if (_disposed || _tree is null || _hwnd == 0) return;
        if (Win32.UiaClientsAreListening() == 0) return;

        NodeComObj* provider = CreateNodeProvider(e.NodeId, isRoot: e.NodeId == _tree.RootId);
        if (provider == null) return;
        try
        {
            switch (e.Kind)
            {
                case AccessibilityEventKind.FocusChanged:
                    Win32.UiaRaiseAutomationEvent((nint)provider, EventFocusChanged);
                    break;
                case AccessibilityEventKind.LiveRegionChanged:
                    Win32.UiaRaiseAutomationEvent((nint)provider, EventLiveRegionChanged);
                    break;
                case AccessibilityEventKind.StructureChanged:
                    int* rid = stackalloc int[2] { UiaAppendRuntimeId, e.NodeId };
                    Win32.UiaRaiseStructureChangedEvent((nint)provider, StructureChangeChildrenInvalidated, rid, 2);
                    break;
            }
        }
        finally
        {
            ReleaseNode(provider);
        }
    }

    private NodeComObj* CreateNodeProvider(int nodeId, bool isRoot)
    {
        if (_disposed) return null;
        var obj = (NodeComObj*)NativeMemory.Alloc((nuint)sizeof(NodeComObj));
        obj->SimpleVtbl = SimpleVtbl;
        obj->FragmentVtbl = FragmentVtbl;
        obj->RootVtbl = RootVtbl;
        obj->RefCount = 1;
        obj->NodeId = nodeId;
        obj->BridgeHandle = _bridgeId;
        obj->IsRoot = isRoot ? (byte)1 : (byte)0;
        return obj;
    }

    private PatternComObj* CreatePatternProvider(int nodeId, int patternId, nint* vtbl)
    {
        if (_disposed) return null;
        var obj = (PatternComObj*)NativeMemory.Alloc((nuint)sizeof(PatternComObj));
        obj->Vtbl = vtbl;
        obj->RefCount = 1;
        obj->NodeId = nodeId;
        obj->BridgeHandle = _bridgeId;
        obj->PatternId = patternId;
        return obj;
    }

    private static Win32UiaBridge? BridgeOf(nint handle)
    {
        return handle != 0 && LiveBridges.TryGetValue(handle, out Win32UiaBridge? b) && !b._disposed ? b : null;
    }

    internal static int ControlTypeFor(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button => 50000,
        AccessibilityRole.CheckBox => 50002,
        AccessibilityRole.Switch => 50002,
        AccessibilityRole.ComboBox => 50003,
        AccessibilityRole.TextInput => 50004,
        AccessibilityRole.TextArea => 50004,
        AccessibilityRole.Link => 50005,
        AccessibilityRole.Image => 50006,
        AccessibilityRole.ListItem => 50007,
        AccessibilityRole.List => 50008,
        AccessibilityRole.Menu => 50009,
        AccessibilityRole.MenuItem => 50011,
        AccessibilityRole.ProgressBar => 50012,
        AccessibilityRole.ScrollBar => 50014,
        AccessibilityRole.Slider => 50015,
        AccessibilityRole.TabList => 50018,
        AccessibilityRole.Tab => 50019,
        AccessibilityRole.Text => 50020,
        AccessibilityRole.Toolbar => 50021,
        AccessibilityRole.Tree => 50023,
        AccessibilityRole.TreeItem => 50024,
        AccessibilityRole.Group => 50026,
        AccessibilityRole.DataGrid => 50028,
        AccessibilityRole.Window => 50032,
        AccessibilityRole.Dialog => 50032,
        AccessibilityRole.Separator => 50038,
        _ => 50026,
    };

    private UiaRect ToScreenRect(Rect dip)
    {
        int dpi = Math.Max(96, _getDpi());
        float scale = dpi / 96f;
        int x0 = (int)MathF.Round(dip.X * scale);
        int y0 = (int)MathF.Round(dip.Y * scale);
        int w = (int)MathF.Round(dip.W * scale);
        int h = (int)MathF.Round(dip.H * scale);
        POINT pt = new() { X = x0, Y = y0 };
        if (_hwnd != 0) Win32.ClientToScreen(_hwnd, &pt);
        return new UiaRect { left = pt.X, top = pt.Y, width = Math.Max(0, w), height = Math.Max(0, h) };
    }

    // ── NodeComObj IUnknown helpers ──

    private static int NodeQueryInterface(NodeComObj* obj, Guid* riid, nint* ppv)
    {
        if (ppv == null) return E_POINTER;
        if (*riid == IID_IUnknown || *riid == IID_IRawElementProviderSimple)
        {
            *ppv = (nint)obj;
            Interlocked.Increment(ref obj->RefCount);
            return S_OK;
        }
        if (*riid == IID_IRawElementProviderFragment)
        {
            *ppv = (nint)((byte*)obj + sizeof(nint));
            Interlocked.Increment(ref obj->RefCount);
            return S_OK;
        }
        if (*riid == IID_IRawElementProviderFragmentRoot && obj->IsRoot != 0)
        {
            *ppv = (nint)((byte*)obj + 2 * sizeof(nint));
            Interlocked.Increment(ref obj->RefCount);
            return S_OK;
        }
        *ppv = 0;
        return E_NOINTERFACE;
    }

    private static uint AddRefNode(NodeComObj* obj) => (uint)Interlocked.Increment(ref obj->RefCount);

    private static uint ReleaseNode(NodeComObj* obj)
    {
        int r = Interlocked.Decrement(ref obj->RefCount);
        if (r == 0) NativeMemory.Free(obj);
        return (uint)r;
    }

    // ── IRawElementProviderSimple vtable ──

    private static nint* BuildSimpleVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(7 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<NodeComObj*, Guid*, nint*, int>)&SimpleQI;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<NodeComObj*, uint>)&SimpleAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<NodeComObj*, uint>)&SimpleRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<NodeComObj*, int*, int>)&SimpleGetProviderOptions;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<NodeComObj*, int, nint*, int>)&SimpleGetPatternProvider;
        v[5] = (nint)(delegate* unmanaged[Stdcall]<NodeComObj*, int, VARIANT*, int>)&SimpleGetPropertyValue;
        v[6] = (nint)(delegate* unmanaged[Stdcall]<NodeComObj*, nint*, int>)&SimpleGetHostRaw;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SimpleQI(NodeComObj* self, Guid* riid, nint* ppv) => NodeQueryInterface(self, riid, ppv);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint SimpleAddRef(NodeComObj* self) => AddRefNode(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint SimpleRelease(NodeComObj* self) => ReleaseNode(self);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SimpleGetProviderOptions(NodeComObj* self, int* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = ProviderOptionsServerSide | ProviderOptionsUseComThreading;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SimpleGetPatternProvider(NodeComObj* self, int patternId, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = 0;
        Win32UiaBridge? b = BridgeOf(self->BridgeHandle);
        AccessibilityNode? node = b?._tree?.GetNode(self->NodeId);
        if (b is null || node is null) return S_OK;

        if (patternId == PatternInvoke && (node.State & AccessibilityState.HasInvoke) != 0)
        {
            *pRetVal = (nint)b.CreatePatternProvider(self->NodeId, PatternInvoke, InvokeVtbl);
        }
        else if (patternId == PatternToggle && (node.State & AccessibilityState.HasToggle) != 0)
        {
            *pRetVal = (nint)b.CreatePatternProvider(self->NodeId, PatternToggle, ToggleVtbl);
        }
        else if (patternId == PatternValue && (node.State & AccessibilityState.HasValue) != 0)
        {
            *pRetVal = (nint)b.CreatePatternProvider(self->NodeId, PatternValue, ValueVtbl);
        }
        else if (patternId == PatternRangeValue && (node.State & AccessibilityState.HasRange) != 0)
        {
            *pRetVal = (nint)b.CreatePatternProvider(self->NodeId, PatternRangeValue, RangeVtbl);
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SimpleGetPropertyValue(NodeComObj* self, int propertyId, VARIANT* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = default;
        Win32UiaBridge? b = BridgeOf(self->BridgeHandle);
        AccessibilityNode? node = b?._tree?.GetNode(self->NodeId);
        if (node is null) return S_OK;

        switch (propertyId)
        {
            case PropControlType:
                *pRetVal = VARIANT.FromInt(ControlTypeFor(node.Role));
                break;
            case PropName:
                if (!string.IsNullOrEmpty(node.Name)) *pRetVal = VARIANT.FromString(node.Name);
                break;
            case PropAutomationId:
                if (!string.IsNullOrEmpty(node.AutomationId)) *pRetVal = VARIANT.FromString(node.AutomationId);
                break;
            case PropHelpText:
                if (!string.IsNullOrEmpty(node.Description)) *pRetVal = VARIANT.FromString(node.Description);
                break;
            case PropIsEnabled:
                *pRetVal = VARIANT.FromBool((node.State & AccessibilityState.Disabled) == 0);
                break;
            case PropIsKeyboardFocusable:
                *pRetVal = VARIANT.FromBool((node.State & AccessibilityState.Focusable) != 0);
                break;
            case PropHasKeyboardFocus:
                *pRetVal = VARIANT.FromBool((node.State & AccessibilityState.Focused) != 0);
                break;
            case PropIsPassword:
                *pRetVal = VARIANT.FromBool((node.State & AccessibilityState.Password) != 0);
                break;
            case PropIsOffscreen:
                *pRetVal = VARIANT.FromBool((node.State & AccessibilityState.Offscreen) != 0);
                break;
            case PropIsControlElement:
            case PropIsContentElement:
                *pRetVal = VARIANT.FromBool(true);
                break;
            case PropLiveSetting:
                *pRetVal = VARIANT.FromInt((int)node.LiveRegion);
                break;
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SimpleGetHostRaw(NodeComObj* self, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = 0;
        if (self->IsRoot != 0 && BridgeOf(self->BridgeHandle) is { _hwnd: not 0 } b)
        {
            return Win32.UiaHostProviderFromHwnd(b._hwnd, pRetVal);
        }
        return S_OK;
    }

    // ── IRawElementProviderFragment vtable (offset +sizeof(nint)) ──

    private static NodeComObj* FromFragment(void* fragPtr) => (NodeComObj*)((byte*)fragPtr - sizeof(nint));

    private static nint* BuildFragmentVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(9 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<void*, Guid*, nint*, int>)&FragQI;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<void*, uint>)&FragAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<void*, uint>)&FragRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<void*, int, nint*, int>)&FragNavigate;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<void*, nint*, int>)&FragGetRuntimeId;
        v[5] = (nint)(delegate* unmanaged[Stdcall]<void*, UiaRect*, int>)&FragGetBoundingRect;
        v[6] = (nint)(delegate* unmanaged[Stdcall]<void*, nint*, int>)&FragGetEmbeddedRoots;
        v[7] = (nint)(delegate* unmanaged[Stdcall]<void*, int>)&FragSetFocus;
        v[8] = (nint)(delegate* unmanaged[Stdcall]<void*, nint*, int>)&FragGetFragmentRoot;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragQI(void* self, Guid* riid, nint* ppv) => NodeQueryInterface(FromFragment(self), riid, ppv);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint FragAddRef(void* self) => AddRefNode(FromFragment(self));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint FragRelease(void* self) => ReleaseNode(FromFragment(self));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragNavigate(void* self, int direction, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = 0;
        NodeComObj* obj = FromFragment(self);
        Win32UiaBridge? b = BridgeOf(obj->BridgeHandle);
        IAccessibilityTree? tree = b?._tree;
        AccessibilityNode? node = tree?.GetNode(obj->NodeId);
        if (b is null || tree is null || node is null) return S_OK;

        int targetId = 0;
        switch (direction)
        {
            case NavParent:
                targetId = obj->IsRoot != 0 ? 0 : node.ParentId;
                break;
            case NavFirstChild:
                if (node.ChildIds.Length > 0) targetId = node.ChildIds[0];
                break;
            case NavLastChild:
                if (node.ChildIds.Length > 0) targetId = node.ChildIds[^1];
                break;
            case NavNextSibling:
            case NavPreviousSibling:
                if (obj->IsRoot == 0 && tree.GetNode(node.ParentId) is { } parent)
                {
                    int idx = Array.IndexOf(parent.ChildIds, node.Id);
                    int next = direction == NavNextSibling ? idx + 1 : idx - 1;
                    if (idx >= 0 && next >= 0 && next < parent.ChildIds.Length)
                    {
                        targetId = parent.ChildIds[next];
                    }
                }
                break;
        }

        if (targetId != 0)
        {
            NodeComObj* target = b.CreateNodeProvider(targetId, isRoot: targetId == tree.RootId);
            if (target != null)
            {
                *pRetVal = (nint)((byte*)target + sizeof(nint)); // IRawElementProviderFragment*
            }
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragGetRuntimeId(void* self, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        NodeComObj* obj = FromFragment(self);
        if (obj->IsRoot != 0)
        {
            *pRetVal = 0;
            return S_OK;
        }
        nint psa = Win32.SafeArrayCreateVector(VARIANT.VT_I4, 0, 2);
        if (psa == 0) return E_INVALIDARG;
        int i0 = 0, i1 = 1;
        int v0 = UiaAppendRuntimeId, v1 = obj->NodeId;
        Win32.SafeArrayPutElement(psa, &i0, &v0);
        Win32.SafeArrayPutElement(psa, &i1, &v1);
        *pRetVal = psa;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragGetBoundingRect(void* self, UiaRect* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = default;
        NodeComObj* obj = FromFragment(self);
        Win32UiaBridge? b = BridgeOf(obj->BridgeHandle);
        AccessibilityNode? node = b?._tree?.GetNode(obj->NodeId);
        if (b is not null && node is not null)
        {
            *pRetVal = b.ToScreenRect(node.BoundsDip);
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragGetEmbeddedRoots(void* self, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = 0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragSetFocus(void* self)
    {
        NodeComObj* obj = FromFragment(self);
        Win32UiaBridge? b = BridgeOf(obj->BridgeHandle);
        if (b?._tree is { } tree)
        {
            tree.PerformAction(obj->NodeId, AccessibilityAction.Focus);
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FragGetFragmentRoot(void* self, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = 0;
        NodeComObj* obj = FromFragment(self);
        Win32UiaBridge? b = BridgeOf(obj->BridgeHandle);
        if (b?._tree is { } tree)
        {
            NodeComObj* root = b.CreateNodeProvider(tree.RootId, isRoot: true);
            if (root != null)
            {
                *pRetVal = (nint)((byte*)root + 2 * sizeof(nint)); // IRawElementProviderFragmentRoot*
            }
        }
        return S_OK;
    }

    // ── IRawElementProviderFragmentRoot vtable (offset +2*sizeof(nint)) ──

    private static NodeComObj* FromRoot(void* rootPtr) => (NodeComObj*)((byte*)rootPtr - 2 * sizeof(nint));

    private static nint* BuildRootVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(5 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<void*, Guid*, nint*, int>)&RootQI;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<void*, uint>)&RootAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<void*, uint>)&RootRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<void*, double, double, nint*, int>)&RootElementFromPoint;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<void*, nint*, int>)&RootGetFocus;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RootQI(void* self, Guid* riid, nint* ppv) => NodeQueryInterface(FromRoot(self), riid, ppv);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint RootAddRef(void* self) => AddRefNode(FromRoot(self));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint RootRelease(void* self) => ReleaseNode(FromRoot(self));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RootElementFromPoint(void* self, double x, double y, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = 0;
        NodeComObj* obj = FromRoot(self);
        Win32UiaBridge? b = BridgeOf(obj->BridgeHandle);
        if (b?._tree is not { } tree) return S_OK;

        POINT pt = new() { X = (int)Math.Round(x), Y = (int)Math.Round(y) };
        if (b._hwnd != 0) Win32.ScreenToClient(b._hwnd, &pt);
        int dpi = Math.Max(96, b._getDpi());
        int hitId = tree.HitTest(Dpi.ToDipF(pt.X, dpi), Dpi.ToDipF(pt.Y, dpi));
        NodeComObj* target = b.CreateNodeProvider(hitId, isRoot: hitId == tree.RootId);
        if (target != null)
        {
            *pRetVal = (nint)((byte*)target + sizeof(nint)); // IRawElementProviderFragment*
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RootGetFocus(void* self, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        *pRetVal = 0;
        NodeComObj* obj = FromRoot(self);
        Win32UiaBridge? b = BridgeOf(obj->BridgeHandle);
        if (b?._tree is not { } tree) return S_OK;
        int focusId = tree.FocusedId;
        NodeComObj* target = b.CreateNodeProvider(focusId, isRoot: focusId == tree.RootId);
        if (target != null)
        {
            *pRetVal = (nint)((byte*)target + sizeof(nint)); // IRawElementProviderFragment*
        }
        return S_OK;
    }

    // ── Pattern Provider vtables (Invoke, Toggle, Value, RangeValue) ──

    private static int PatternQIImpl(PatternComObj* self, Guid* riid, nint* ppv)
    {
        if (ppv == null) return E_POINTER;
        bool match = *riid == IID_IUnknown
            || (self->PatternId == PatternInvoke && *riid == IID_IInvokeProvider)
            || (self->PatternId == PatternToggle && *riid == IID_IToggleProvider)
            || (self->PatternId == PatternValue && *riid == IID_IValueProvider)
            || (self->PatternId == PatternRangeValue && *riid == IID_IRangeValueProvider);
        if (match)
        {
            *ppv = (nint)self;
            Interlocked.Increment(ref self->RefCount);
            return S_OK;
        }
        *ppv = 0;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int PatternQI(PatternComObj* self, Guid* riid, nint* ppv) => PatternQIImpl(self, riid, ppv);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint PatternAddRef(PatternComObj* self) => (uint)Interlocked.Increment(ref self->RefCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint PatternRelease(PatternComObj* self)
    {
        int r = Interlocked.Decrement(ref self->RefCount);
        if (r == 0) NativeMemory.Free(self);
        return (uint)r;
    }

    private static nint* BuildInvokeVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(4 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, Guid*, nint*, int>)&PatternQI;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, int>)&InvokeCall;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int InvokeCall(PatternComObj* self)
    {
        try
        {
            Win32UiaBridge? b = BridgeOf(self->BridgeHandle);
            if (b?._tree is not { } tree) return UIA_E_ELEMENTNOTAVAILABLE;
            return tree.PerformAction(self->NodeId, AccessibilityAction.Click) ? S_OK : UIA_E_ELEMENTNOTENABLED;
        }
        catch { return unchecked((int)0x80004005); }
    }

    private static nint* BuildToggleVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(5 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, Guid*, nint*, int>)&PatternQI;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, int>)&ToggleCall;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, int*, int>)&ToggleGetState;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ToggleCall(PatternComObj* self)
    {
        try
        {
            Win32UiaBridge? b = BridgeOf(self->BridgeHandle);
            if (b?._tree is not { } tree) return UIA_E_ELEMENTNOTAVAILABLE;
            return tree.PerformAction(self->NodeId, AccessibilityAction.Toggle) ? S_OK : UIA_E_ELEMENTNOTENABLED;
        }
        catch { return unchecked((int)0x80004005); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ToggleGetState(PatternComObj* self, int* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = (node.State & AccessibilityState.Checked) != 0 ? 1 : 0;
        return S_OK;
    }

    private static nint* BuildValueVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(6 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, Guid*, nint*, int>)&PatternQI;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, char*, int>)&ValueSet;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, nint*, int>)&ValueGet;
        v[5] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, int*, int>)&ValueIsReadOnly;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ValueSet(PatternComObj* self, char* val)
    {
        try
        {
            Win32UiaBridge? b = BridgeOf(self->BridgeHandle);
            if (b?._tree is not { } tree) return UIA_E_ELEMENTNOTAVAILABLE;
            string text = val != null ? new string(val) : string.Empty;
            return tree.PerformAction(self->NodeId, AccessibilityAction.SetValue, stringArg: text) ? S_OK : UIA_E_ELEMENTNOTENABLED;
        }
        catch { return unchecked((int)0x80004005); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ValueGet(PatternComObj* self, nint* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        fixed (char* p = node.Value)
        {
            *pRetVal = Win32.SysAllocStringLen(p, (uint)node.Value.Length);
        }
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int ValueIsReadOnly(PatternComObj* self, int* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = (node.State & (AccessibilityState.ReadOnly | AccessibilityState.Disabled)) != 0 ? 1 : 0;
        return S_OK;
    }

    private static nint* BuildRangeVtbl()
    {
        nint* v = (nint*)NativeMemory.Alloc((nuint)(10 * sizeof(nint)));
        v[0] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, Guid*, nint*, int>)&PatternQI;
        v[1] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternAddRef;
        v[2] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, uint>)&PatternRelease;
        v[3] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, double, int>)&RangeSet;
        v[4] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, double*, int>)&RangeGet;
        v[5] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, int*, int>)&RangeIsReadOnly;
        v[6] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, double*, int>)&RangeMax;
        v[7] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, double*, int>)&RangeMin;
        v[8] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, double*, int>)&RangeLargeChange;
        v[9] = (nint)(delegate* unmanaged[Stdcall]<PatternComObj*, double*, int>)&RangeSmallChange;
        return v;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeSet(PatternComObj* self, double val)
    {
        try
        {
            Win32UiaBridge? b = BridgeOf(self->BridgeHandle);
            if (b?._tree is not { } tree) return UIA_E_ELEMENTNOTAVAILABLE;
            return tree.PerformAction(self->NodeId, AccessibilityAction.SetNumericValue, numericArg: val) ? S_OK : UIA_E_ELEMENTNOTENABLED;
        }
        catch { return unchecked((int)0x80004005); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeGet(PatternComObj* self, double* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = node.NumericValue ?? 0.0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeIsReadOnly(PatternComObj* self, int* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = (node.State & (AccessibilityState.ReadOnly | AccessibilityState.Disabled)) != 0 ? 1 : 0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeMax(PatternComObj* self, double* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = node.MaxValue ?? 100.0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeMin(PatternComObj* self, double* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = node.MinValue ?? 0.0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeLargeChange(PatternComObj* self, double* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = (node.StepValue ?? 1.0) * 5.0;
        return S_OK;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RangeSmallChange(PatternComObj* self, double* pRetVal)
    {
        if (pRetVal == null) return E_POINTER;
        AccessibilityNode? node = BridgeOf(self->BridgeHandle)?._tree?.GetNode(self->NodeId);
        if (node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *pRetVal = node.StepValue ?? 1.0;
        return S_OK;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LiveBridges.TryRemove(_bridgeId, out _);
        if (_tree is not null)
        {
            _tree.Changed -= OnTreeChanged;
            _tree = null;
        }
    }
}
