// Platform-agnostic accessibility tree contract bridged to native OS accessibility APIs:
// Windows UI Automation (UIA), macOS NSAccessibility, and Linux AT-SPI2.

using System;
using Luno.Core;

namespace Luno.Platform;

/// <summary>Semantic UI role mapped to native platform accessibility roles (UIA ControlType, AXRole, AT-SPI Role).</summary>
public enum AccessibilityRole : byte
{
    Unknown = 0,
    Window = 1,
    Group = 2,
    Text = 3,
    Button = 4,
    CheckBox = 5,
    Switch = 6,
    TextInput = 7,
    TextArea = 8,
    Slider = 9,
    ProgressBar = 10,
    TabList = 11,
    Tab = 12,
    List = 13,
    ListItem = 14,
    Tree = 15,
    TreeItem = 16,
    DataGrid = 17,
    Menu = 18,
    MenuItem = 19,
    Dialog = 20,
    ComboBox = 21,
    Image = 22,
    Link = 23,
    ScrollBar = 24,
    Separator = 25,
    Toolbar = 26,
}

/// <summary>Accessibility state flags reported to assistive technologies.</summary>
[Flags]
public enum AccessibilityState : uint
{
    None = 0,
    Disabled = 1 << 0,
    Focused = 1 << 1,
    Focusable = 1 << 2,
    Checked = 1 << 3,
    Expanded = 1 << 4,
    Selected = 1 << 5,
    ReadOnly = 1 << 6,
    Password = 1 << 7,
    Modal = 1 << 8,
    Offscreen = 1 << 9,
    HasToggle = 1 << 10,
    HasExpand = 1 << 11,
    HasInvoke = 1 << 12,
    HasValue = 1 << 13,
    HasRange = 1 << 14,
}

/// <summary>Politeness level for dynamic announcements (e.g. toasts or status updates).</summary>
public enum AccessibilityLiveRegion : byte
{
    Off = 0,
    Polite = 1,
    Assertive = 2,
}

/// <summary>Actions that assistive technologies or UI automation tools can invoke on a node.</summary>
public enum AccessibilityAction : byte
{
    Click = 0,
    Focus = 1,
    Toggle = 2,
    Expand = 3,
    Collapse = 4,
    Increment = 5,
    Decrement = 6,
    SetValue = 7,
    SetNumericValue = 8,
}

/// <summary>Kinds of change notifications emitted by an <see cref="IAccessibilityTree"/>.</summary>
public enum AccessibilityEventKind : byte
{
    StructureChanged = 0,
    FocusChanged = 1,
    NameChanged = 2,
    ValueChanged = 3,
    StateChanged = 4,
    LiveRegionChanged = 5,
}

/// <summary>An accessibility notification raised when a node's focus, structure, value, or state changes.</summary>
public readonly record struct AccessibilityEvent(AccessibilityEventKind Kind, int NodeId);

/// <summary>Immutable snapshot of a single semantic node in the accessibility tree.</summary>
public sealed class AccessibilityNode
{
    public int Id { get; init; }
    public int ParentId { get; init; }
    public int[] ChildIds { get; init; } = [];
    public AccessibilityRole Role { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string AutomationId { get; init; } = string.Empty;
    public Rect BoundsDip { get; init; }
    public AccessibilityState State { get; init; }
    public AccessibilityLiveRegion LiveRegion { get; init; }
    public double? NumericValue { get; init; }
    public double? MinValue { get; init; }
    public double? MaxValue { get; init; }
    public double? StepValue { get; init; }
}

/// <summary>Live accessibility tree exposed by <c>Luno.Ui</c> and consumed by native platform bridges.</summary>
public interface IAccessibilityTree
{
    /// <summary>Stable identifier of the root window accessibility node.</summary>
    int RootId { get; }

    /// <summary>Identifier of the currently focused accessible node, or <see cref="RootId"/> when none.</summary>
    int FocusedId { get; }

    /// <summary>Returns the current semantic snapshot of <paramref name="id"/>, or <see langword="null"/> if detached.</summary>
    AccessibilityNode? GetNode(int id);

    /// <summary>Returns the deepest accessible node ID containing (<paramref name="xDip"/>, <paramref name="yDip"/>), or <see cref="RootId"/>.</summary>
    int HitTest(double xDip, double yDip);

    /// <summary>Executes an assistive technology action on <paramref name="id"/>. Returns true if handled.</summary>
    bool PerformAction(int id, AccessibilityAction action, string? stringArg = null, double? numericArg = null);

    /// <summary>Raised on the main thread when structure, focus, name, value, state, or live region changes.</summary>
    event Action<AccessibilityEvent>? Changed;
}
