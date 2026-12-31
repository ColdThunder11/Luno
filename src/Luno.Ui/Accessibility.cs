// Retained accessibility semantics and IAccessibilityTree implementation for Luno.Ui.
// Bridges Luno's Element tree cleanly to Windows UI Automation and macOS NSAccessibility.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;

namespace Luno.Ui;

internal sealed class AccessibilityProps
{
    public AccessibilityRole? Role;
    public string? Name;
    public Func<string>? NameGetter;
    public string? Description;
    public string? Value;
    public Func<string>? ValueGetter;
    public Action<string>? SetValueHandler;
    public string? AutomationId;
    public Func<bool>? CheckedGetter;
    public Action? ToggleHandler;
    public Func<bool>? ExpandedGetter;
    public Action<bool>? SetExpandedHandler;
    public Func<bool>? SelectedGetter;
    public Func<double>? NumericGetter;
    public Action<double>? SetNumericHandler;
    public double MinValue;
    public double MaxValue = 100.0;
    public double StepValue = 1.0;
    public bool HasRange;
    public AccessibilityLiveRegion LiveRegion;
    public bool IsModal;
    public bool Hidden;
    public bool LeafControl;
}

public sealed partial class Element
{
    private static int _nextA11yId = 1; // 1 is reserved for the root window node
    internal readonly int AccessibilityId = Interlocked.Increment(ref _nextA11yId);
    internal AccessibilityProps? A11y;

    private AccessibilityProps EnsureA11y() => A11y ??= new AccessibilityProps();

    public Element AccessibleRole(AccessibilityRole role, bool leaf = false)
    {
        AccessibilityProps a = EnsureA11y();
        a.Role = role;
        if (leaf) a.LeafControl = true;
        _tree?.NotifyAccessibility(AccessibilityEventKind.StructureChanged, AccessibilityId);
        return this;
    }

    public Element AccessibleName(string name)
    {
        EnsureA11y().Name = name ?? string.Empty;
        _tree?.NotifyAccessibility(AccessibilityEventKind.NameChanged, AccessibilityId);
        return this;
    }

    public Element AccessibleName(Func<string> getter)
    {
        AccessibilityProps a = EnsureA11y();
        a.NameGetter = getter;
        _tree?.AccessibilityInternal.RefreshWatchers(this);
        return this;
    }

    public Element AccessibleName(IReader<string> reader) => AccessibleName(reader.Get);

    public Element AccessibleDescription(string description)
    {
        EnsureA11y().Description = description ?? string.Empty;
        return this;
    }

    public Element AccessibleValue(string value)
    {
        EnsureA11y().Value = value ?? string.Empty;
        _tree?.NotifyAccessibility(AccessibilityEventKind.ValueChanged, AccessibilityId);
        return this;
    }

    public Element AccessibleValue(Func<string> getter, Action<string>? setter = null)
    {
        AccessibilityProps a = EnsureA11y();
        a.ValueGetter = getter;
        a.SetValueHandler = setter;
        _tree?.AccessibilityInternal.RefreshWatchers(this);
        return this;
    }

    public Element AccessibleValue(IReader<string> reader) => AccessibleValue(reader.Get);

    public Element AccessibleChecked(Func<bool> getter, Action? toggle = null)
    {
        AccessibilityProps a = EnsureA11y();
        a.CheckedGetter = getter;
        a.ToggleHandler = toggle;
        _tree?.AccessibilityInternal.RefreshWatchers(this);
        return this;
    }

    public Element AccessibleExpanded(Func<bool> getter, Action<bool>? setExpanded = null)
    {
        AccessibilityProps a = EnsureA11y();
        a.ExpandedGetter = getter;
        a.SetExpandedHandler = setExpanded;
        _tree?.AccessibilityInternal.RefreshWatchers(this);
        return this;
    }

    public Element AccessibleSelected(Func<bool> getter)
    {
        AccessibilityProps a = EnsureA11y();
        a.SelectedGetter = getter;
        _tree?.AccessibilityInternal.RefreshWatchers(this);
        return this;
    }

    public Element AccessibleRange(Func<double> value, double min, double max, double step = 1.0, Action<double>? setValue = null)
    {
        AccessibilityProps a = EnsureA11y();
        a.HasRange = true;
        a.NumericGetter = value;
        a.MinValue = min;
        a.MaxValue = max;
        a.StepValue = step;
        a.SetNumericHandler = setValue;
        _tree?.AccessibilityInternal.RefreshWatchers(this);
        return this;
    }

    public Element AccessibleLive(AccessibilityLiveRegion live)
    {
        EnsureA11y().LiveRegion = live;
        _tree?.NotifyAccessibility(AccessibilityEventKind.LiveRegionChanged, AccessibilityId);
        return this;
    }

    public Element AccessibleModal(bool modal = true)
    {
        EnsureA11y().IsModal = modal;
        return this;
    }

    public Element AccessibleHidden(bool hidden = true)
    {
        EnsureA11y().Hidden = hidden;
        _tree?.NotifyAccessibility(AccessibilityEventKind.StructureChanged, AccessibilityId);
        return this;
    }

    public Element AutomationId(string id)
    {
        EnsureA11y().AutomationId = id ?? string.Empty;
        return this;
    }
}

/// <summary>Live <see cref="IAccessibilityTree"/> backed by a <see cref="UiTree"/>.</summary>
internal sealed class UiAccessibilityTree(UiTree tree) : IAccessibilityTree
{
    public const int WindowRootId = 1;

    private readonly Dictionary<int, Element> _byId = [];
    private Dictionary<int, Owner>? _watcherOwners;
    private Action<AccessibilityEvent>? _changed;
    private string _windowTitle = "Luno";

    public int RootId => WindowRootId;

    public string WindowTitle
    {
        get => _windowTitle;
        set
        {
            value ??= string.Empty;
            if (_windowTitle == value) return;
            _windowTitle = value;
            Raise(AccessibilityEventKind.NameChanged, WindowRootId);
        }
    }

    public int FocusedId
    {
        get
        {
            Element? focused = tree.Focused;
            while (focused is not null)
            {
                if (IsExposed(focused)) return focused.AccessibilityId;
                focused = focused.Parent;
            }
            return WindowRootId;
        }
    }

    public event Action<AccessibilityEvent>? Changed
    {
        add
        {
            bool wasEmpty = _changed is null;
            _changed += value;
            if (wasEmpty && _changed is not null)
            {
                ActivateAllWatchers();
            }
        }
        remove
        {
            _changed -= value;
            if (_changed is null)
            {
                DisposeAllWatchers();
            }
        }
    }

    internal void Register(Element el)
    {
        _byId[el.AccessibilityId] = el;
        if (_changed is not null)
        {
            AttachWatchers(el);
        }
    }

    internal void Unregister(Element el)
    {
        _byId.Remove(el.AccessibilityId);
        DisposeWatchers(el.AccessibilityId);
    }

    internal void RefreshWatchers(Element el)
    {
        if (_changed is null || !_byId.ContainsKey(el.AccessibilityId)) return;
        DisposeWatchers(el.AccessibilityId);
        AttachWatchers(el);
    }

    internal void Raise(AccessibilityEventKind kind, int nodeId) =>
        _changed?.Invoke(new AccessibilityEvent(kind, nodeId));

    private void ActivateAllWatchers()
    {
        foreach (Element el in _byId.Values)
        {
            AttachWatchers(el);
        }
    }

    private void DisposeAllWatchers()
    {
        if (_watcherOwners is null) return;
        foreach (Owner owner in _watcherOwners.Values)
        {
            owner.Dispose();
        }
        _watcherOwners.Clear();
    }

    private void DisposeWatchers(int id)
    {
        if (_watcherOwners is not null && _watcherOwners.Remove(id, out Owner? owner))
        {
            owner.Dispose();
        }
    }

    private void AttachWatchers(Element el)
    {
        AccessibilityProps? a = el.A11y;
        if (a is null) return;
        if (a.NameGetter is null && a.ValueGetter is null && a.CheckedGetter is null
            && a.ExpandedGetter is null && a.SelectedGetter is null && a.NumericGetter is null)
        {
            return;
        }

        DisposeWatchers(el.AccessibilityId);
        Owner scope = tree.CreateChildOwner();
        (_watcherOwners ??= [])[el.AccessibilityId] = scope;
        int id = el.AccessibilityId;

        scope.Run(() =>
        {
            if (a.NameGetter is { } ng)
            {
                bool seeded = false;
                Reactive.Reactive.Bind(() => ng() ?? string.Empty, v =>
                {
                    a.Name = v;
                    if (!seeded) { seeded = true; return; }
                    Raise(AccessibilityEventKind.NameChanged, id);
                });
            }
            if (a.ValueGetter is { } vg)
            {
                bool seeded = false;
                Reactive.Reactive.Bind(() => vg() ?? string.Empty, v =>
                {
                    a.Value = v;
                    if (!seeded) { seeded = true; return; }
                    Raise(AccessibilityEventKind.ValueChanged, id);
                });
            }
            if (a.CheckedGetter is { } cg)
            {
                bool seeded = false;
                Reactive.Reactive.Bind(cg, _ =>
                {
                    if (!seeded) { seeded = true; return; }
                    Raise(AccessibilityEventKind.StateChanged, id);
                });
            }
            if (a.ExpandedGetter is { } eg)
            {
                bool seeded = false;
                Reactive.Reactive.Bind(eg, _ =>
                {
                    if (!seeded) { seeded = true; return; }
                    Raise(AccessibilityEventKind.StateChanged, id);
                });
            }
            if (a.SelectedGetter is { } sg)
            {
                bool seeded = false;
                Reactive.Reactive.Bind(sg, _ =>
                {
                    if (!seeded) { seeded = true; return; }
                    Raise(AccessibilityEventKind.StateChanged, id);
                });
            }
            if (a.NumericGetter is { } numg)
            {
                bool seeded = false;
                Reactive.Reactive.Bind(numg, _ =>
                {
                    if (!seeded) { seeded = true; return; }
                    Raise(AccessibilityEventKind.ValueChanged, id);
                });
            }
        });
    }

    public AccessibilityNode? GetNode(int id)
    {
        if (id == WindowRootId)
        {
            var children = new List<int>();
            CollectExposedChildren(tree.Root, children);
            CollectExposedChildren(tree.OverlayRoot, children);
            return new AccessibilityNode
            {
                Id = WindowRootId,
                ParentId = 0,
                ChildIds = [.. children],
                Role = AccessibilityRole.Window,
                Name = _windowTitle,
                BoundsDip = new Rect(0f, 0f, tree.ViewportWidth, tree.ViewportHeight),
                State = tree.Focused is null ? AccessibilityState.Focused : AccessibilityState.None,
            };
        }

        if (!_byId.TryGetValue(id, out Element? el) || !IsEffectivelyVisible(el) || !IsExposed(el))
        {
            return null;
        }

        return BuildNode(el);
    }

    public int HitTest(double xDip, double yDip)
    {
        float x = (float)xDip;
        float y = (float)yDip;

        int hitOverlay = HitTestSubtree(tree.OverlayRoot, x, y);
        if (hitOverlay != 0) return hitOverlay;

        int hitRoot = HitTestSubtree(tree.Root, x, y);
        return hitRoot != 0 ? hitRoot : WindowRootId;
    }

    public bool PerformAction(int id, AccessibilityAction action, string? stringArg = null, double? numericArg = null)
    {
        if (id == WindowRootId) return false;
        if (!_byId.TryGetValue(id, out Element? el) || el.IsDisabled || !IsEffectivelyVisible(el))
        {
            return false;
        }

        AccessibilityProps? a = el.A11y;
        switch (action)
        {
            case AccessibilityAction.Focus:
                if (!el.IsFocusable) return false;
                tree.Focus(el);
                return true;

            case AccessibilityAction.Click:
                if (el.ClickHandler is { } click)
                {
                    click();
                    return true;
                }
                if (a?.ToggleHandler is { } toggleAsClick)
                {
                    toggleAsClick();
                    return true;
                }
                return false;

            case AccessibilityAction.Toggle:
                if (a?.ToggleHandler is { } toggle)
                {
                    toggle();
                    return true;
                }
                if (el.ClickHandler is { } clickToggle && a?.CheckedGetter is not null)
                {
                    clickToggle();
                    return true;
                }
                return false;

            case AccessibilityAction.Expand:
                if (a?.SetExpandedHandler is { } expand)
                {
                    expand(true);
                    return true;
                }
                return false;

            case AccessibilityAction.Collapse:
                if (a?.SetExpandedHandler is { } collapse)
                {
                    collapse(false);
                    return true;
                }
                return false;

            case AccessibilityAction.SetValue:
                if (a?.SetValueHandler is { } setVal)
                {
                    setVal(stringArg ?? string.Empty);
                    return true;
                }
                return false;

            case AccessibilityAction.SetNumericValue:
                if (a is { HasRange: true, SetNumericHandler: { } setNum } && numericArg.HasValue)
                {
                    setNum(Math.Clamp(numericArg.Value, a.MinValue, a.MaxValue));
                    return true;
                }
                return false;

            case AccessibilityAction.Increment:
                if (a is { HasRange: true, NumericGetter: { } getInc, SetNumericHandler: { } setInc })
                {
                    double cur = Reactive.Reactive.Untrack(getInc);
                    setInc(Math.Clamp(cur + a.StepValue, a.MinValue, a.MaxValue));
                    return true;
                }
                return false;

            case AccessibilityAction.Decrement:
                if (a is { HasRange: true, NumericGetter: { } getDec, SetNumericHandler: { } setDec })
                {
                    double cur = Reactive.Reactive.Untrack(getDec);
                    setDec(Math.Clamp(cur - a.StepValue, a.MinValue, a.MaxValue));
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    private AccessibilityNode BuildNode(Element el)
    {
        AccessibilityProps? a = el.A11y;
        AccessibilityRole role = ResolveRole(el);
        bool leaf = IsLeafControl(el, role);

        var childIds = new List<int>();
        if (!leaf)
        {
            for (int i = 0; i < el.Children.Count; i++)
            {
                CollectExposedChildren(el.Children[i], childIds);
            }
        }

        string name = ResolveName(el, leaf);
        string value = ResolveValue(el);

        AccessibilityState state = AccessibilityState.None;
        if (el.IsDisabled) state |= AccessibilityState.Disabled;
        if (el.IsFocused) state |= AccessibilityState.Focused;
        if (el.IsFocusable) state |= AccessibilityState.Focusable;
        if (el.IsPassword) state |= AccessibilityState.Password;
        if (a?.IsModal == true || role == AccessibilityRole.Dialog) state |= AccessibilityState.Modal;
        if (el.ClickHandler is not null || role is AccessibilityRole.Button or AccessibilityRole.Link or AccessibilityRole.Tab or AccessibilityRole.MenuItem)
        {
            state |= AccessibilityState.HasInvoke;
        }
        if (a?.CheckedGetter is { } chk)
        {
            state |= AccessibilityState.HasToggle;
            if (Reactive.Reactive.Untrack(chk)) state |= AccessibilityState.Checked;
        }
        if (a?.ExpandedGetter is { } exp)
        {
            state |= AccessibilityState.HasExpand;
            if (Reactive.Reactive.Untrack(exp)) state |= AccessibilityState.Expanded;
        }
        if (a?.SelectedGetter is { } sel && Reactive.Reactive.Untrack(sel))
        {
            state |= AccessibilityState.Selected;
        }
        if (a?.SetValueHandler is not null || role is AccessibilityRole.TextInput or AccessibilityRole.TextArea)
        {
            state |= AccessibilityState.HasValue;
            if (a?.SetValueHandler is null) state |= AccessibilityState.ReadOnly;
        }

        double? numVal = null, minVal = null, maxVal = null, stepVal = null;
        if (a is { HasRange: true, NumericGetter: { } numGet })
        {
            state |= AccessibilityState.HasRange;
            if (a.SetNumericHandler is null) state |= AccessibilityState.ReadOnly;
            numVal = Reactive.Reactive.Untrack(numGet);
            minVal = a.MinValue;
            maxVal = a.MaxValue;
            stepVal = a.StepValue;
        }

        Rect bounds = el.LayoutRect;
        if (bounds.W <= 0f || bounds.H <= 0f
            || bounds.X + bounds.W <= 0f || bounds.Y + bounds.H <= 0f
            || bounds.X >= tree.ViewportWidth || bounds.Y >= tree.ViewportHeight)
        {
            state |= AccessibilityState.Offscreen;
        }

        return new AccessibilityNode
        {
            Id = el.AccessibilityId,
            ParentId = FindExposedParentId(el),
            ChildIds = [.. childIds],
            Role = role,
            Name = name,
            Description = a?.Description ?? string.Empty,
            Value = value,
            AutomationId = !string.IsNullOrEmpty(a?.AutomationId) ? a.AutomationId : (el.Tag ?? string.Empty),
            BoundsDip = bounds,
            State = state,
            LiveRegion = a?.LiveRegion ?? AccessibilityLiveRegion.Off,
            NumericValue = numVal,
            MinValue = minVal,
            MaxValue = maxVal,
            StepValue = stepVal,
        };
    }

    private int FindExposedParentId(Element el)
    {
        Element? p = el.Parent;
        while (p is not null && p != tree.Root && p != tree.OverlayRoot)
        {
            if (IsExposed(p)) return p.AccessibilityId;
            p = p.Parent;
        }
        return WindowRootId;
    }

    private void CollectExposedChildren(Element el, List<int> dest)
    {
        if (!el.IsVisible || el.IsExiting || el.A11y?.Hidden == true) return;

        if (el != tree.Root && el != tree.OverlayRoot && IsExposed(el))
        {
            dest.Add(el.AccessibilityId);
            return;
        }

        for (int i = 0; i < el.Children.Count; i++)
        {
            CollectExposedChildren(el.Children[i], dest);
        }
    }

    private int HitTestSubtree(Element el, float x, float y)
    {
        if (!el.IsVisible || el.IsExiting || el.A11y?.Hidden == true) return 0;

        bool isRootContainer = el == tree.Root || el == tree.OverlayRoot;
        bool clipped = !isRootContainer && (el.Style.Overflow ?? Overflow.Visible) != Overflow.Visible;
        if (clipped && !Contains(el.LayoutRect, x, y))
        {
            return 0;
        }

        bool exposed = !isRootContainer && IsExposed(el);
        AccessibilityRole role = exposed ? ResolveRole(el) : AccessibilityRole.Unknown;
        bool leaf = exposed && IsLeafControl(el, role);

        if (!leaf)
        {
            for (int i = el.Children.Count - 1; i >= 0; i--)
            {
                int childHit = HitTestSubtree(el.Children[i], x, y);
                if (childHit != 0) return childHit;
            }
        }

        if (exposed && Contains(el.LayoutRect, x, y))
        {
            return el.AccessibilityId;
        }
        return 0;
    }

    private static bool IsEffectivelyVisible(Element el)
    {
        Element? cur = el;
        while (cur is not null)
        {
            if (!cur.IsVisible || cur.IsExiting || cur.A11y?.Hidden == true) return false;
            cur = cur.Parent;
        }
        return true;
    }

    private static bool IsExposed(Element el)
    {
        if (el.A11y?.Hidden == true) return false;
        if (el.A11y is { } a)
        {
            if (a.Role.HasValue || !string.IsNullOrEmpty(a.Name) || a.NameGetter is not null
                || a.LiveRegion != AccessibilityLiveRegion.Off || !string.IsNullOrEmpty(a.AutomationId)
                || a.CheckedGetter is not null || a.HasRange || a.SetValueHandler is not null)
            {
                return true;
            }
        }
        if (el.Kind == ElementKind.Text && !string.IsNullOrWhiteSpace(el.TextContent)) return true;
        if (el.IsFocusable || el.ClickHandler is not null || el.AcceptsTextInput) return true;
        return false;
    }

    private static AccessibilityRole ResolveRole(Element el)
    {
        if (el.A11y?.Role is { } explicitRole) return explicitRole;
        if (el.AcceptsTextInput) return AccessibilityRole.TextInput;
        if (el.A11y?.CheckedGetter is not null) return AccessibilityRole.CheckBox;
        if (el.A11y?.HasRange == true) return el.A11y.SetNumericHandler is not null ? AccessibilityRole.Slider : AccessibilityRole.ProgressBar;
        if (el.ClickHandler is not null) return AccessibilityRole.Button;
        if (el.Kind == ElementKind.Text) return AccessibilityRole.Text;
        return AccessibilityRole.Group;
    }

    private static bool IsLeafControl(Element el, AccessibilityRole role)
    {
        if (el.A11y?.LeafControl == true) return true;
        return role is AccessibilityRole.Button or AccessibilityRole.CheckBox or AccessibilityRole.Switch
            or AccessibilityRole.TextInput or AccessibilityRole.TextArea or AccessibilityRole.Slider
            or AccessibilityRole.ProgressBar or AccessibilityRole.Tab or AccessibilityRole.Link
            or AccessibilityRole.Text or AccessibilityRole.Image;
    }

    private static string ResolveName(Element el, bool leaf)
    {
        if (el.A11y?.NameGetter is { } ng) return Reactive.Reactive.Untrack(ng) ?? string.Empty;
        if (!string.IsNullOrEmpty(el.A11y?.Name)) return el.A11y.Name;
        if (el.Kind == ElementKind.Text) return el.TextContent;
        if (leaf)
        {
            var sb = new StringBuilder();
            CollectDescendantText(el, sb);
            return sb.ToString().Trim();
        }
        return string.Empty;
    }

    private static string ResolveValue(Element el)
    {
        if (el.IsPassword) return string.Empty;
        if (el.A11y?.ValueGetter is { } vg) return Reactive.Reactive.Untrack(vg) ?? string.Empty;
        if (el.A11y?.Value is { } v) return v;
        if (el.A11y is { HasRange: true, NumericGetter: { } ng })
        {
            return Reactive.Reactive.Untrack(ng).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
        return string.Empty;
    }

    private static void CollectDescendantText(Element el, StringBuilder sb)
    {
        if (!el.IsVisible || el.A11y?.Hidden == true) return;
        if (el.Kind == ElementKind.Text && !string.IsNullOrWhiteSpace(el.TextContent))
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(el.TextContent.Trim());
        }
        for (int i = 0; i < el.Children.Count; i++)
        {
            CollectDescendantText(el.Children[i], sb);
        }
    }

    private static bool Contains(in Rect r, float x, float y) =>
        x >= r.X && x <= r.X + r.W && y >= r.Y && y <= r.Y + r.H;
}
