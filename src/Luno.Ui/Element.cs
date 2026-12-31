// Retained UI element tree node with fine-grained Luno.Reactive bindings.
// View functions run once to construct a retained Element
// tree, while signals drive targeted layout/paint updates via Reactive.Effect.

using System;
using System.Collections.Generic;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

public enum ElementKind : byte
{
    Box = 0,
    Text = 1,
    Spacer = 2,
}

[Flags]
internal enum DirtyFlags : byte
{
    None = 0,
    Layout = 1 << 0,
    Paint = 1 << 1,
    SubtreeLayout = 1 << 2,
    SubtreePaint = 1 << 3,
}

public sealed class PointerEvent
{
    public float X;
    public float Y;
    public float LocalX;
    public float LocalY;
    public int Button;
    public int Clicks;
    public Modifiers Mods;
    public bool Handled;
}

public sealed class KeyEvent
{
    public Key Key;
    public Key PhysicalKey;
    public Modifiers Mods;
    public bool Repeat;
    public bool Handled;
}

/// <summary>
/// A retained UI element. Properties can be configured statically via fluent
/// methods or bound reactively to <see cref="Signal{T}"/> / <see cref="Memo{T}"/>
/// values so changes update only this node without rebuilding the view tree.
/// </summary>
public sealed partial class Element
{
    private static readonly Element[] EmptyChildren = [];
    private List<Element>? _children;
    private List<Action<UiTree>>? _pendingAttachments;
    internal readonly ViewContext? Context = UiBuildScope.Context;
    internal TextInputController? InputController;
    private UiTree? _tree;
    private string _text = string.Empty;

    internal DirtyFlags Dirty = DirtyFlags.Layout | DirtyFlags.Paint;
    internal Owner? OwnedScope;
    internal ElementTransitionState? TransitionState;

    // Cached text layout for Text elements (invalidated when text/style/width changes).
    internal TextLayout? CachedTextLayout;
    internal string? CachedTextString;
    internal TextStyle CachedTextStyle;
    internal TextAlign CachedTextAlign;
    internal int CachedMaxLines;
    internal bool CachedEllipsis;
    internal bool CachedNoWrap;
    internal float CachedMaxWidth = -1f;

    public Element(ElementKind kind = ElementKind.Box)
    {
        Kind = kind;
        Style = new Style { Owner = this };
    }

    internal int GridColumns { get; init; }
    internal bool IsStack { get; init; }
    public ElementKind Kind { get; }
    public string? Tag { get; set; }
    public Element? Parent { get; private set; }
    public IReadOnlyList<Element> Children => (IReadOnlyList<Element>?)_children ?? EmptyChildren;

    public Style Style { get; }
    public Style? HoverStyle { get; private set; }
    public Style? PressedStyle { get; private set; }
    public Style? FocusedStyle { get; private set; }
    public Style? DisabledStyle { get; private set; }
    public Style? EnterStyle { get; private set; }
    public Style? ExitStyle { get; private set; }

    internal bool IsExiting { get; private set; }
    internal bool IsSuspended { get; private set; }
    internal Action? ExitCompleteCallback { get; private set; }

    /// <summary>Computed bounding box in window DIP coordinates after layout.</summary>
    public Rect LayoutRect { get; internal set; }

    /// <summary>Last measured size in DIPs.</summary>
    public (float Width, float Height) MeasuredSize { get; internal set; }

    // Subtree layout cache (invalidated whenever Layout or SubtreeLayout dirty flags are set).
    internal bool HasMeasureCache;
    internal float CachedAvailW;
    internal float CachedAvailH;
    internal InheritedText CachedMeasureText;
    internal bool HasArrangeCache;
    internal Rect CachedArrangeRect;
    internal InheritedText CachedArrangeText;
    internal bool HasMinSizeCache;
    internal bool CachedMinSizeForceFull;
    internal InheritedText CachedMinSizeText;
    internal (float Width, float Height) CachedMinSize;
    internal bool CachedMinSizeHasNoEllipsis;

    // Intrinsic text size cache for ComputeMinContentSize (unwrapped, no ellipsis).
    internal string? CachedIntrinsicTextString;
    internal TextStyle CachedIntrinsicTextStyle;
    internal (float Width, float Height) CachedIntrinsicTextSize;

    // Optional minimum-content size override used by proportional containers (e.g. SplitView).
    private float? _minContentWidthOverride;
    private float? _minContentHeightOverride;
    internal float? MinContentWidthOverride
    {
        get => _minContentWidthOverride;
        set { if (_minContentWidthOverride != value) { _minContentWidthOverride = value; InvalidateMinSizeCache(); } }
    }
    internal float? MinContentHeightOverride
    {
        get => _minContentHeightOverride;
        set { if (_minContentHeightOverride != value) { _minContentHeightOverride = value; InvalidateMinSizeCache(); } }
    }

    private void InvalidateMinSizeCache()
    {
        HasMinSizeCache = false;
        Element? p = Parent;
        while (p is not null && p.HasMinSizeCache)
        {
            p.HasMinSizeCache = false;
            p = p.Parent;
        }
    }

    // Subtree Scene.Kept paint cache (records this element's op range in the previous painted Scene).
    internal ulong PaintCacheFrame;
    internal int PaintCacheOpStart;
    internal int PaintCacheOpCount;
    internal bool PaintCacheHasDynamic;
    internal Rect PaintCacheLayoutRect;
    internal float PaintCacheOpacity;
    internal float PaintCacheOffX;
    internal float PaintCacheOffY;
    internal InheritedText PaintCacheText;
    internal bool PaintCacheHasClip;
    internal Rect PaintCacheClipDip;
    internal bool PaintCacheClipsFlow;
    internal bool VolatileCustomPaint;

    /// <summary>Scroll state in DIPs for containers with <see cref="Overflow.Scroll"/>.</summary>
    public float ScrollX { get; internal set; }
    public float ScrollY { get; internal set; }
    public float ScrollContentWidth { get; internal set; }
    public float ScrollContentHeight { get; internal set; }

    public bool IsHovered { get; internal set; }
    public bool IsPressed { get; internal set; }
    public bool IsFocused { get; internal set; }
    public bool IsDisabled { get; private set; }

    /// <summary>Whether this element can receive hover/press/click interaction.</summary>
    public bool IsInteractive { get; set; }

    /// <summary>When true, pointer and drop hit-testing pass straight through this element and its subtree.</summary>
    public bool HitTestTransparent { get; set; }
    /// <summary>When true, an element placed in OverlayRoot (e.g. toast/tooltip) does not block global shortcuts or trap Tab focus.</summary>
    internal bool NonBlockingOverlay;

    public Element PassThroughPointer(bool transparent = true)
    {
        HitTestTransparent = transparent;
        return this;
    }

    /// <summary>Whether this element can hold keyboard focus and participate in Tab traversal.</summary>
    public bool IsFocusable { get; set; }

    /// <summary>Whether focusing this element activates system IME input.</summary>
    public bool AcceptsTextInput { get; set; }

    /// <summary>Whether this text input masks characters and suppresses IME candidate popups.</summary>
    public bool IsPassword { get; set; }

    public Action? ClickHandler { get; private set; }
    public Action<PointerEvent>? PointerDownHandler { get; private set; }
    public Action<PointerEvent>? SecondaryClickHandler { get; private set; }
    public Action<PointerEvent>? PointerMoveHandler { get; private set; }
    public Action<PointerEvent>? PointerUpHandler { get; private set; }
    public Action? PointerEnterHandler { get; private set; }
    public Action? PointerLeaveHandler { get; private set; }
    public Action<KeyEvent>? KeyDownHandler { get; private set; }
    public Action<KeyEvent>? KeyUpHandler { get; private set; }
    public Action<string>? TextInputHandler { get; private set; }
    public Action<string, int>? TextCompositionHandler { get; private set; }
    public Action<bool>? FocusChangedHandler { get; private set; }
    public Action<Scene.Scene, Element, float, float>? CustomPaintHandler { get; private set; }
    public Func<Rect>? GetCaretRectHandler { get; private set; }
    public Func<float, float, bool>? ScrollWheelHandler { get; set; }
    public Func<(float ContentHeight, float ViewHeight, float ScrollY)>? ScrollbarMetricsProvider { get; set; }
    public Action<float>? ScrollToYHandler { get; set; }
    internal Action<float, float>? Arranging;
    internal Action? CaptureEnded;
    internal Action<Element, PointerEvent>? ItemPressed;
    internal bool IsScrollbarHovered { get; set; }
    internal bool IsScrollbarDragging { get; set; }

    public string TextContent
    {
        get => _text;
        set
        {
            value ??= string.Empty;
            if (_text == value) return;
            _text = value;
            if (TryPaintOnlyTextUpdate(value))
            {
                _tree?.NotifyAccessibility(AccessibilityEventKind.NameChanged, AccessibilityId);
                return;
            }
            InvalidateTextCache();
            MarkLayoutDirty();
            _tree?.NotifyAccessibility(AccessibilityEventKind.NameChanged, AccessibilityId);
        }
    }

    private bool TryPaintOnlyTextUpdate(string value)
    {
        if (Kind != ElementKind.Text
            || _tree is null
            || !HasMeasureCache
            || !HasArrangeCache
            || CachedTextLayout is null
            || (Dirty & DirtyFlags.Layout) != 0
            || (Style.NoEllipsis ?? false)
            || (Style.FlexShrink ?? 1f) == 0f
            || CachedMinSizeForceFull)
        {
            return false;
        }

        Edges pad = Style.Padding ?? Edges.Zero;
        float border = (Style.BorderWidth ?? 0f) * 2f;
        float chromeW = pad.Horizontal + border;
        float chromeH = pad.Vertical + border;

        // Ensure cached text layout matches the arranged paint width so UiPainter reuses nextTl directly.
        if (CachedMaxWidth > 0f)
        {
            float paintInnerW = MathF.Max(1f, LayoutRect.W - chromeW);
            if (MathF.Abs(CachedMaxWidth - paintInnerW) >= 0.25f)
            {
                return false;
            }
        }

        TextLayout nextTl = _tree.TextSystem.Layout(
            value,
            in CachedTextStyle,
            CachedMaxWidth,
            CachedTextAlign,
            CachedMaxLines,
            CachedEllipsis,
            noWrap: CachedNoWrap);

        float newH = ClampOptionalBounds(Style.Height ?? (nextTl.Height + chromeH), Style.MinHeight, Style.MaxHeight);
        if (MathF.Abs(newH - MeasuredSize.Height) >= 0.01f)
        {
            return false;
        }

        float newW = ClampOptionalBounds(Style.Width ?? (nextTl.Width + chromeW), Style.MinWidth, Style.MaxWidth);
        bool sameWidth = MathF.Abs(newW - MeasuredSize.Width) < 0.01f;
        if (!sameWidth && !IsWidthLockedByParent(chromeW))
        {
            return false;
        }

        CachedTextLayout = nextTl;
        CachedTextString = value;
        CachedIntrinsicTextString = null;
        MarkPaintDirty();
        return true;
    }

    private bool IsWidthLockedByParent(float chromeW)
    {
        if (Style.Position == PositionMode.Absolute || Parent is not { } p) return false;
        if (CachedMaxWidth <= 0f) return false;
        if (MathF.Abs(CachedMaxWidth - MathF.Max(1f, LayoutRect.W - chromeW)) >= 0.25f) return false;

        // Case 1: FlexGrow child with MinWidth <= 0 inside a bounded single-line Row (e.g. status bar).
        if ((Style.FlexGrow ?? 0f) > 0f
            && Style.MinWidth is <= 0f
            && (p.Style.Direction ?? Luno.Ui.Direction.Column) == Luno.Ui.Direction.Row
            && !p.IsStack
            && p.GridColumns == 0
            && !(p.Style.FlexWrap ?? false)
            && (p.Style.Overflow ?? Luno.Ui.Overflow.Visible) != Luno.Ui.Overflow.Scroll
            && p.CachedAvailW < 5e5f)
        {
            return true;
        }

        // Case 2: Stretched child in a Column whose own width is fixed, Grid-assigned, or Row-grow locked.
        if ((p.Style.Direction ?? Luno.Ui.Direction.Column) == Luno.Ui.Direction.Column
            && !p.IsStack
            && p.GridColumns == 0
            && (p.Style.AlignItems ?? Align.Stretch) == Align.Stretch
            && (Style.AlignSelf ?? Align.Stretch) == Align.Stretch)
        {
            if (p.Style.Width.HasValue) return true;
            if (p.Parent is { GridColumns: > 0 } g && g.CachedAvailW < 5e5f) return true;
            if ((p.Style.FlexGrow ?? 0f) > 0f
                && p.Style.MinWidth is <= 0f
                && p.Parent is { } gp
                && (gp.Style.Direction ?? Luno.Ui.Direction.Column) == Luno.Ui.Direction.Row
                && !gp.IsStack
                && gp.GridColumns == 0
                && !(gp.Style.FlexWrap ?? false)
                && (gp.Style.Overflow ?? Luno.Ui.Overflow.Visible) != Luno.Ui.Overflow.Scroll
                && gp.CachedAvailW < 5e5f)
            {
                return true;
            }
        }
        return false;
    }

    private static float ClampOptionalBounds(float value, float? min, float? max)
    {
        if (min is { } lo && value < lo) value = lo;
        if (max is { } hi && value > hi) value = hi;
        return MathF.Max(0f, value);
    }

    public UiTree? Tree => _tree;

    internal bool IsVisible => Style.Visible ?? true;

    public Element Add(Element child)
    {
        if (child.Parent is not null)
        {
            child.Parent.Remove(child);
        }
        child.Parent = this;
        (_children ??= new List<Element>(4)).Add(child);
        if (_tree is not null)
        {
            child.AttachToTree(_tree);
            _tree.NotifyAccessibility(AccessibilityEventKind.StructureChanged, AccessibilityId);
        }
        MarkLayoutDirty();
        return this;
    }

    public Element AddRange(params ReadOnlySpan<Element?> children)
    {
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] is { } child)
            {
                Add(child);
            }
        }
        return this;
    }

    public bool Remove(Element child)
    {
        if (_children is null || !_children.Remove(child))
        {
            return false;
        }
        child.Parent = null;
        child.DetachFromTree();
        MarkLayoutDirty();
        return true;
    }

    public void ClearChildren()
    {
        if (_children is null || _children.Count == 0) return;
        for (int i = _children.Count - 1; i >= 0; i--)
        {
            Element child = _children[i];
            child.Parent = null;
            child.DetachFromTree();
        }
        _children.Clear();
        MarkLayoutDirty();
    }

    /// <summary>Updates child order in place, attaching newly added nodes without detaching surviving ones.</summary>
    internal void SyncChildOrder(IReadOnlyList<Element> desired)
    {
        int count = desired.Count;
        int curCount = _children?.Count ?? 0;
        if (curCount == count)
        {
            if (count == 0) return;
            bool identical = true;
            for (int i = 0; i < count; i++)
            {
                if (!ReferenceEquals(_children![i], desired[i]))
                {
                    identical = false;
                    break;
                }
            }
            if (identical) return;
        }

        if (count == 0)
        {
            _children?.Clear();
            MarkLayoutDirty();
            return;
        }

        List<Element> children = _children ??= new List<Element>(count);
        children.Clear();
        if (children.Capacity < count) children.Capacity = count;
        for (int i = 0; i < count; i++)
        {
            Element child = desired[i];
            if (child.Parent != this)
            {
                if (child.Parent is not null) child.Parent.Remove(child);
                child.Parent = this;
                if (_tree is not null) child.AttachToTree(_tree);
            }
            children.Add(child);
        }
        MarkLayoutDirty();
    }

    /// <summary>Detaches a child from this container while keeping its reactive <see cref="OwnedScope"/> and caches alive (for LRU KeepAlive).</summary>
    internal bool SuspendChild(Element child)
    {
        if (_children is null || !_children.Remove(child)) return false;
        child.Parent = null;
        child.SuspendSubtree();
        MarkLayoutDirty();
        return true;
    }

    /// <summary>Re-attaches a previously suspended child without rebuilding its subtree or reactive bindings.</summary>
    internal void ResumeChild(Element child)
    {
        if (child.Parent is not null && !ReferenceEquals(child.Parent, this))
        {
            child.Parent.Remove(child);
        }
        child.Parent = this;
        (_children ??= new List<Element>(4)).Add(child);
        if (_tree is not null)
        {
            child.ResumeSubtree(_tree);
            _tree.NotifyAccessibility(AccessibilityEventKind.StructureChanged, AccessibilityId);
        }
        MarkLayoutDirty();
    }

    private void SuspendSubtree()
    {
        IsSuspended = true;
        if (_tree is not null)
        {
            TransitionState?.Detach(_tree);
            _tree.UnregisterElement(this);
            _tree.OnElementDetached(this);
        }
        IsHovered = false;
        IsPressed = false;
        IsFocused = false;
        PaintCacheFrame = 0;
        if (_children is { } children)
        {
            for (int i = 0; i < children.Count; i++)
            {
                children[i].SuspendSubtree();
            }
        }
    }

    private void ResumeSubtree(UiTree tree)
    {
        IsSuspended = false;
        if (_tree != tree)
        {
            AttachToTree(tree);
            return;
        }
        tree.RegisterElement(this);
        PaintCacheFrame = 0;
        Dirty |= DirtyFlags.Paint;
        if (_children is { } children)
        {
            for (int i = 0; i < children.Count; i++)
            {
                children[i].ResumeSubtree(tree);
            }
        }
    }

    internal void AttachToTree(UiTree tree)
    {
        if (_tree == tree) return;
        _tree = tree;
        tree.RegisterElement(this);
        if (_pendingAttachments is { Count: > 0 } pending)
        {
            _pendingAttachments = null;
            for (int i = 0; i < pending.Count; i++)
            {
                pending[i](tree);
            }
        }
        if (_children is { } children)
        {
            for (int i = 0; i < children.Count; i++)
            {
                children[i].AttachToTree(tree);
            }
        }
        MarkLayoutDirty();
    }

    internal void DetachFromTree()
    {
        IsSuspended = false;
        if (_tree is not null)
        {
            TransitionState?.Detach(_tree);
            _tree.UnregisterElement(this);
            _tree.OnElementDetached(this);
        }
        _tree = null;
        IsHovered = false;
        IsPressed = false;
        IsFocused = false;
        PaintCacheFrame = 0;
        OwnedScope?.Dispose();
        OwnedScope = null;
        if (_children is { } children)
        {
            for (int i = 0; i < children.Count; i++)
            {
                children[i].DetachFromTree();
            }
        }
    }

    internal void InvalidateTextCache()
    {
        CachedTextLayout = null;
        CachedTextString = null;
        CachedMaxWidth = -1f;
        CachedIntrinsicTextString = null;
    }

    public void MarkLayoutDirty()
    {
        Dirty |= DirtyFlags.Layout | DirtyFlags.Paint;
        HasMeasureCache = false;
        HasArrangeCache = false;
        HasMinSizeCache = false;
        Element? p = Parent;
        while (p is not null)
        {
            p.HasMeasureCache = false;
            p.HasArrangeCache = false;
            p.HasMinSizeCache = false;
            if ((p.Dirty & (DirtyFlags.SubtreeLayout | DirtyFlags.SubtreePaint)) == (DirtyFlags.SubtreeLayout | DirtyFlags.SubtreePaint))
            {
                break;
            }
            p.Dirty |= DirtyFlags.SubtreeLayout | DirtyFlags.SubtreePaint;
            p = p.Parent;
        }
        if (!IsSuspended) _tree?.NotifyDirty();
    }

    public void MarkPaintDirty()
    {
        MarkPaintDirtyFromLayout();
        if (!IsSuspended) _tree?.NotifyDirty();
    }

    internal void MarkPaintDirtyFromLayout()
    {
        Dirty |= DirtyFlags.Paint;
        Element? p = Parent;
        while (p is not null)
        {
            if ((p.Dirty & DirtyFlags.SubtreePaint) != 0)
            {
                break;
            }
            p.Dirty |= DirtyFlags.SubtreePaint;
            p = p.Parent;
        }
    }

    internal void RunInScope(Action<Owner> setup)
    {
        if (_tree is not null)
        {
            OwnedScope ??= _tree.CreateChildOwner(Parent?.OwnedScope);
            OwnedScope.Run(() => setup(OwnedScope));
            return;
        }
        (_pendingAttachments ??= new List<Action<UiTree>>(2)).Add(tree =>
        {
            OwnedScope ??= tree.CreateChildOwner(Parent?.OwnedScope);
            OwnedScope.Run(() => setup(OwnedScope));
        });
    }

    // ---- Fluent layout & style helpers ----

    public Element WithTag(string tag) { Tag = tag; return this; }
    public Element Direction(Direction dir) { if (Style.Direction == dir) return this; Style.Direction = dir; MarkLayoutDirty(); return this; }
    public Element AlignItems(Align align) { if (Style.AlignItems == align) return this; Style.AlignItems = align; MarkLayoutDirty(); return this; }
    public Element AlignSelf(Align align) { if (Style.AlignSelf == align) return this; Style.AlignSelf = align; MarkLayoutDirty(); return this; }
    public Element Justify(Justify justify) { if (Style.JustifyContent == justify) return this; Style.JustifyContent = justify; MarkLayoutDirty(); return this; }
    public Element Gap(float gap) { if (Style.Gap == gap) return this; Style.Gap = gap; MarkLayoutDirty(); return this; }
    public Element Padding(float all) => Padding(Edges.All(all));
    public Element Padding(float vertical, float horizontal) => Padding(Edges.Symmetric(vertical, horizontal));
    public Element Padding(Edges edges) { if (Style.Padding == edges) return this; Style.Padding = edges; MarkLayoutDirty(); return this; }
    public Element Margin(float all) => Margin(Edges.All(all));
    public Element Margin(float vertical, float horizontal) => Margin(Edges.Symmetric(vertical, horizontal));
    public Element Margin(Edges edges) { if (Style.Margin == edges) return this; Style.Margin = edges; MarkLayoutDirty(); return this; }
    public Element Size(float width, float height) { if (Style.Width == width && Style.Height == height) return this; Style.Width = width; Style.Height = height; MarkLayoutDirty(); return this; }
    public Element Width(float width) { if (Style.Width == width) return this; Style.Width = width; MarkLayoutDirty(); return this; }
    public Element Height(float height) { if (Style.Height == height) return this; Style.Height = height; MarkLayoutDirty(); return this; }
    public Element MinWidth(float width) { if (Style.MinWidth == width) return this; Style.MinWidth = width; MarkLayoutDirty(); return this; }
    public Element MaxWidth(float width) { if (Style.MaxWidth == width) return this; Style.MaxWidth = width; MarkLayoutDirty(); return this; }
    public Element MinHeight(float height) { if (Style.MinHeight == height) return this; Style.MinHeight = height; MarkLayoutDirty(); return this; }
    public Element MaxHeight(float height) { if (Style.MaxHeight == height) return this; Style.MaxHeight = height; MarkLayoutDirty(); return this; }
    public Element FlexGrow(float grow = 1f) { if (Style.FlexGrow == grow) return this; Style.FlexGrow = grow; MarkLayoutDirty(); return this; }
    public Element FlexShrink(float shrink) { if (Style.FlexShrink == shrink) return this; Style.FlexShrink = shrink; MarkLayoutDirty(); return this; }
    public Element Grow(float grow = 1f) => FlexGrow(grow);
    public Element Shrink(float shrink = 1f) => FlexShrink(shrink);
    public Element NoShrink() => FlexShrink(0f);
    /// <summary>Forbids ellipsis truncation / shrinking on this control and automatically enforces window minimum size so its full content stays visible.</summary>
    public Element NoEllipsis(bool prevent = true)
    {
        if (Style.NoEllipsis == prevent) return this;
        Style.NoEllipsis = prevent;
        MarkLayoutDirty();
        return this;
    }
    public Element Wrap(bool wrap = true) { if (Style.FlexWrap == wrap) return this; Style.FlexWrap = wrap; MarkLayoutDirty(); return this; }
    public Element Absolute(float? left = null, float? top = null, float? right = null, float? bottom = null)
    {
        if (Style.Position == PositionMode.Absolute
            && Style.Left == left
            && Style.Top == top
            && Style.Right == right
            && Style.Bottom == bottom)
        {
            return this;
        }
        Style.Position = PositionMode.Absolute;
        Style.Left = left;
        Style.Top = top;
        Style.Right = right;
        Style.Bottom = bottom;
        MarkLayoutDirty();
        return this;
    }
    public Element ZIndex(int zIndex) { if (Style.ZIndex == zIndex) return this; Style.ZIndex = zIndex; MarkPaintDirty(); return this; }
    public Element BackdropBlur(float radiusDip) { if (Style.BackdropBlur == radiusDip) return this; Style.BackdropBlur = radiusDip; MarkPaintDirty(); return this; }
    public Element Overflow(Overflow overflow)
    {
        if (Style.Overflow != overflow)
        {
            Style.Overflow = overflow;
            MarkLayoutDirty();
        }
        return this;
    }
    public Element Visible(bool visible) { if (Style.Visible != visible) { Style.Visible = visible; MarkLayoutDirty(); } return this; }

    public Element Background(Color color)
    {
        if (Style.HasExplicitBackground(color) && Style.Gradient is null) return this;
        Style.Background = color;
        Style.Gradient = null;
        MarkPaintDirty();
        return this;
    }
    internal Element BackgroundToken(ThemeColor token)
    {
        if (Style.SetBackgroundToken(token)) MarkPaintDirty();
        return this;
    }
    public Element Gradient(Color start, Color end, float angleDegrees = 135f, bool oklab = true)
    {
        var g = new GradientFill(start, end, angleDegrees, oklab);
        if (Style.Gradient == g) return this;
        Style.Gradient = g;
        MarkPaintDirty();
        return this;
    }
    public Element Border(float width, Color color)
    {
        bool widthChanged = Style.BorderWidth != width;
        bool colorChanged = !Style.HasExplicitBorderColor(color);
        if (!widthChanged && !colorChanged) return this;
        Style.BorderWidth = width;
        Style.BorderColor = color;
        if (widthChanged) MarkLayoutDirty();
        else MarkPaintDirty();
        return this;
    }
    internal Element BorderToken(float width, ThemeColor token)
    {
        bool widthChanged = Style.BorderWidth != width;
        Style.BorderWidth = width;
        bool colorChanged = Style.SetBorderColorToken(token);
        if (widthChanged) MarkLayoutDirty();
        else if (colorChanged) MarkPaintDirty();
        return this;
    }
    public Element Radius(float radius, bool continuous = true) => Radius(CornerRadius.All(radius, continuous));
    public Element Radius(CornerRadius radius) { if (Style.Radius == radius) return this; Style.Radius = radius; MarkPaintDirty(); return this; }
    public Element Shadow(float offsetX, float offsetY, float blur, Color color, float spread = 0f, bool inset = false)
    {
        var shadow = new BoxShadow(offsetX, offsetY, blur, spread, color, inset);
        if (Style.HasExplicitShadow(shadow)) return this;
        Style.Shadow = shadow;
        MarkPaintDirty();
        return this;
    }
    internal Element ShadowToken(float offsetX, float offsetY, float blur, ThemeColor token, float spread = 0f, bool inset = false)
    {
        if (Style.SetShadowToken(offsetX, offsetY, blur, token, spread, inset)) MarkPaintDirty();
        return this;
    }
    public Element ClearShadow() { if (Style.Shadow is null) return this; Style.Shadow = null; MarkPaintDirty(); return this; }
    public Element Opacity(float opacity) { if (Style.Opacity == opacity) return this; Style.Opacity = opacity; MarkPaintDirty(); return this; }
    public Element Translate(float x, float y) { if (Style.TranslateX == x && Style.TranslateY == y) return this; Style.TranslateX = x; Style.TranslateY = y; MarkPaintDirty(); return this; }
    public Element Scale(float scale) { if (Style.Scale == scale) return this; Style.Scale = scale; MarkPaintDirty(); return this; }
    public Element Transition(StyleTransition transition) { if (Style.Transition == transition) return this; Style.Transition = transition; MarkPaintDirty(); return this; }
    public Element Transition(AnimationSpec spec, TransitionProperties properties = TransitionProperties.All) =>
        Transition(new StyleTransition(spec, properties));
    public Element Enter(Action<Style> configure)
    {
        EnterStyle ??= new Style { Owner = this };
        configure(EnterStyle);
        MarkPaintDirty();
        return this;
    }
    public Element Exit(Action<Style> configure)
    {
        ExitStyle ??= new Style { Owner = this };
        configure(ExitStyle);
        MarkPaintDirty();
        return this;
    }

    internal void BeginExit(Action onComplete)
    {
        IsExiting = true;
        IsHovered = false;
        IsPressed = false;
        IsFocused = false;
        PaintCacheFrame = 0;
        ExitCompleteCallback = onComplete;
        MarkLayoutDirty();
    }

    internal void CompleteExit()
    {
        Action? cb = ExitCompleteCallback;
        ExitCompleteCallback = null;
        IsExiting = false;
        cb?.Invoke();
    }
    public Element Cursor(Cursor cursor) { Style.Cursor = cursor; return this; }
    public Element Focusable(bool focusable = true) { IsFocusable = focusable; IsInteractive = true; return this; }
    public Element Scrollable() { Style.Overflow = Luno.Ui.Overflow.Scroll; MarkLayoutDirty(); return this; }

    public bool ScrollBy(float dx, float dy)
    {
        Edges pad = Style.Padding ?? Edges.Zero;
        float border = (Style.BorderWidth ?? 0f) * 2f;
        float viewW = MathF.Max(0f, LayoutRect.W - pad.Horizontal - border);
        float viewH = MathF.Max(0f, LayoutRect.H - pad.Vertical - border);
        float maxX = MathF.Max(0f, ScrollContentWidth - viewW);
        float maxY = MathF.Max(0f, ScrollContentHeight - viewH);
        float nextX = Math.Clamp(ScrollX + dx, 0f, maxX);
        float nextY = Math.Clamp(ScrollY + dy, 0f, maxY);
        if (MathF.Abs(nextX - ScrollX) < 0.01f && MathF.Abs(nextY - ScrollY) < 0.01f)
        {
            return false;
        }
        ScrollX = nextX;
        ScrollY = nextY;
        MarkLayoutDirty();
        return true;
    }

    internal bool TryGetVerticalScrollbar(
        out Rect hitRect,
        out Rect thumbRect,
        out float trackTop,
        out float thumbRange,
        out float maxScroll,
        out float scrollY)
    {
        hitRect = default;
        thumbRect = default;
        trackTop = 0f;
        thumbRange = 0f;
        maxScroll = 0f;
        scrollY = 0f;

        Rect r = LayoutRect;
        if (r.W < 18f || r.H < 24f) return false;

        float contentH;
        float viewH;
        if (ScrollbarMetricsProvider is { } provider)
        {
            (contentH, viewH, scrollY) = provider();
        }
        else if ((Style.Overflow ?? Luno.Ui.Overflow.Visible) == Luno.Ui.Overflow.Scroll)
        {
            Edges pad = Style.Padding ?? Edges.Zero;
            float border = (Style.BorderWidth ?? 0f) * 2f;
            viewH = MathF.Max(1f, r.H - pad.Vertical - border);
            contentH = ScrollContentHeight;
            scrollY = ScrollY;
        }
        else
        {
            return false;
        }

        if (contentH <= viewH + 1f) return false;

        float ratio = Math.Clamp(viewH / contentH, 0.08f, 1f);
        float trackH = MathF.Max(12f, r.H - 8f);
        float thumbH = Math.Min(trackH, MathF.Max(26f, trackH * ratio));
        maxScroll = MathF.Max(1f, contentH - viewH);
        thumbRange = MathF.Max(1f, trackH - thumbH);
        trackTop = r.Y + 4f;
        float progress = Math.Clamp(scrollY / maxScroll, 0f, 1f);
        float thumbY = trackTop + thumbRange * progress;

        bool active = IsScrollbarHovered || IsScrollbarDragging;
        float thumbW = active ? 7f : 5.5f;
        float thumbX = r.X + r.W - thumbW - 3f;
        thumbRect = new Rect(thumbX, thumbY, thumbW, thumbH);

        const float hitW = 18f;
        hitRect = new Rect(r.X + r.W - hitW, r.Y, hitW, r.H);
        return true;
    }

    internal void SetScrollY(float nextY)
    {
        if (ScrollToYHandler is { } handler)
        {
            handler(nextY);
            return;
        }
        Edges pad = Style.Padding ?? Edges.Zero;
        float border = (Style.BorderWidth ?? 0f) * 2f;
        float viewH = MathF.Max(1f, LayoutRect.H - pad.Vertical - border);
        float maxY = MathF.Max(0f, ScrollContentHeight - viewH);
        float clamped = Math.Clamp(nextY, 0f, maxY);
        if (MathF.Abs(clamped - ScrollY) < 0.01f) return;
        ScrollY = clamped;
        MarkLayoutDirty();
    }

    public Element FontFamily(string family) { if (Style.FontFamily == family) return this; Style.FontFamily = family; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element FontSize(float size) { if (Style.FontSize == size) return this; Style.FontSize = size; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element FontWeight(FontWeight weight) { if (Style.FontWeight == weight) return this; Style.FontWeight = weight; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element Bold() => FontWeight(Text.FontWeight.Bold);
    public Element SemiBold() => FontWeight(Text.FontWeight.SemiBold);
    public Element Medium() => FontWeight(Text.FontWeight.Medium);
    public Element Regular() => FontWeight(Text.FontWeight.Regular);
    public Element Light() => FontWeight(Text.FontWeight.Light);
    public Element Italic(bool italic = true) { if (Style.Italic == italic) return this; Style.Italic = italic; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element LineHeight(float lineHeight) { if (Style.LineHeight == lineHeight) return this; Style.LineHeight = lineHeight; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element Color(Color color) { if (Style.HasExplicitTextColor(color)) return this; Style.TextColor = color; MarkPaintDirty(); return this; }
    internal Element TextColorToken(ThemeColor token) { if (Style.SetTextColorToken(token)) MarkPaintDirty(); return this; }
    public Element TextAlign(TextAlign align) { if (Style.TextAlign == align) return this; Style.TextAlign = align; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element MaxLines(int maxLines, bool ellipsis = true) { if (Style.MaxLines == maxLines && Style.Ellipsis == ellipsis) return this; Style.MaxLines = maxLines; Style.Ellipsis = ellipsis; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    /// <summary>Enables (default) or disables automatic text wrapping when text exceeds its container width.</summary>
    public Element WordWrap(bool wrap = true) => NoWrap(!wrap);
    public Element NoWrap(bool noWrap = true) { if (Style.NoWrap == noWrap) return this; Style.NoWrap = noWrap; InvalidateTextCache(); MarkLayoutDirty(); return this; }

    public Element Hover(Action<Style> configure)
    {
        HoverStyle ??= new Style { Owner = this };
        configure(HoverStyle);
        IsInteractive = true;
        MarkPaintDirty();
        return this;
    }

    public Element Pressed(Action<Style> configure)
    {
        PressedStyle ??= new Style { Owner = this };
        configure(PressedStyle);
        IsInteractive = true;
        MarkPaintDirty();
        return this;
    }

    public Element Focused(Action<Style> configure)
    {
        FocusedStyle ??= new Style { Owner = this };
        configure(FocusedStyle);
        IsFocusable = true;
        IsInteractive = true;
        MarkPaintDirty();
        return this;
    }

    public Element DisabledStyleWith(Action<Style> configure)
    {
        DisabledStyle ??= new Style { Owner = this };
        configure(DisabledStyle);
        MarkPaintDirty();
        return this;
    }

    public Element Disabled(bool disabled = true)
    {
        if (IsDisabled == disabled) return this;
        IsDisabled = disabled;
        if (disabled)
        {
            IsHovered = false;
            IsPressed = false;
        }
        MarkPaintDirty();
        return this;
    }

    // ---- Events ----

    public Element OnClick(Action handler)
    {
        ClickHandler = handler;
        IsInteractive = true;
        return this;
    }

    public Element OnPointerDown(Action<PointerEvent> handler)
    {
        PointerDownHandler = handler;
        IsInteractive = true;
        return this;
    }

    /// <summary>Handles right-click (secondary button) on this element or bubbling from its descendants. Set <see cref="PointerEvent.Handled"/> to stop propagation.</summary>
    public Element OnSecondaryClick(Action<PointerEvent> handler)
    {
        SecondaryClickHandler = handler;
        IsInteractive = true;
        return this;
    }

    /// <summary>Shows a floating context menu when this element (or an unhandled descendant) is right-clicked.</summary>
    public Element OnContextMenu(Func<MenuItem[]?> itemsProvider) =>
        OnSecondaryClick(e =>
        {
            if (_tree is null) return;
            MenuItem[]? items = itemsProvider();
            if (items is { Length: > 0 })
            {
                Overlays.ShowContextMenu(_tree, e.X, e.Y, items);
                e.Handled = true;
            }
        });

    public Element OnPointerMove(Action<PointerEvent> handler)
    {
        PointerMoveHandler = handler;
        IsInteractive = true;
        return this;
    }

    public Element OnPointerUp(Action<PointerEvent> handler)
    {
        PointerUpHandler = handler;
        IsInteractive = true;
        return this;
    }

    public Element OnPointerEnter(Action handler)
    {
        PointerEnterHandler = handler;
        IsInteractive = true;
        return this;
    }

    public Element OnPointerLeave(Action handler)
    {
        PointerLeaveHandler = handler;
        IsInteractive = true;
        return this;
    }

    public Element OnKeyDown(Action<KeyEvent> handler)
    {
        KeyDownHandler = handler;
        IsFocusable = true;
        IsInteractive = true;
        return this;
    }

    public Element OnKeyUp(Action<KeyEvent> handler)
    {
        KeyUpHandler = handler;
        IsFocusable = true;
        IsInteractive = true;
        return this;
    }

    public Element OnTextInput(Action<string> handler)
    {
        TextInputHandler = handler;
        AcceptsTextInput = true;
        IsFocusable = true;
        IsInteractive = true;
        return this;
    }

    public Element OnTextComposition(Action<string, int> handler)
    {
        TextCompositionHandler = handler;
        AcceptsTextInput = true;
        IsFocusable = true;
        IsInteractive = true;
        return this;
    }

    public Element OnFocusChanged(Action<bool> handler)
    {
        FocusChangedHandler = handler;
        return this;
    }

    public Element OnCustomPaint(Action<Scene.Scene, Element, float, float> handler) =>
        OnCustomPaint(handler, volatilePaint: true);

    public Element OnCustomPaint(Action<Scene.Scene, Element, float, float> handler, bool volatilePaint)
    {
        CustomPaintHandler = handler;
        VolatileCustomPaint = volatilePaint;
        MarkPaintDirty();
        return this;
    }

    public Element WithCaretRect(Func<Rect> handler)
    {
        GetCaretRectHandler = handler;
        return this;
    }

    /// <summary>Intercepts mouse-wheel scroll deltas (in DIPs) for custom-painted scrollable widgets; return true if handled.</summary>
    public Element OnScrollWheel(Func<float, float, bool> handler)
    {
        ScrollWheelHandler = handler;
        return this;
    }

    /// <summary>Binds custom vertical scrollbar metrics and thumb-drag seek handler for custom-painted scrollable widgets.</summary>
    public Element WithCustomVerticalScroll(
        Func<(float ContentHeight, float ViewHeight, float ScrollY)> metricsProvider,
        Action<float> scrollToY)
    {
        ScrollbarMetricsProvider = metricsProvider;
        ScrollToYHandler = scrollToY;
        MarkPaintDirty();
        return this;
    }

    // ---- Fine-grained Luno.Reactive bindings ----

    /// <summary>Binds a single derived value via <see cref="Reactive.Reactive.Bind{T}"/> so equal updates short-circuit without invoking <paramref name="apply"/>.</summary>
    internal Element BindValue<T>(Func<T> getter, Action<Element, T> apply)
    {
        RunInScope(_ =>
        {
            Reactive.Reactive.Bind(
                () => _tree is { } tree ? UiBuildScope.Run(tree, Context, getter) : getter(),
                v => apply(this, v));
        });
        return this;
    }

    /// <summary>Binds this element's text content to a reactive expression.</summary>
    public Element BindText(Func<string> getter) =>
        BindValue(getter, static (el, text) => el.TextContent = text);

    /// <summary>Binds this element's text content directly to a <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.</summary>
    public Element BindText<T>(IReader<T> reader, Func<T, string>? format = null) =>
        BindText(() => format is not null ? format(reader.Get()) : reader.Get()?.ToString() ?? string.Empty);

    /// <summary>Runs <paramref name="updater"/> whenever any signal it reads changes.</summary>
    public Element BindStyle(Action<Element> updater)
    {
        RunInScope(_ =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                if (_tree is { } tree) UiBuildScope.Run(tree, Context, () => updater(this));
                else updater(this);
            });
        });
        return this;
    }

    /// <summary>Binds styling to the active <see cref="UiTree.Theme"/> signal.</summary>
    public Element ThemeStyle(Action<Element, Theme> apply) =>
        BindStyle(el => apply(el, el.Tree?.Theme.Get() ?? Theme.Dark));

    /// <summary>Sets text color reactively to the active theme's muted text color.</summary>
    public Element Muted() => TextColorToken(ThemeColor.TextMuted);

    /// <summary>Sets text color reactively to the active theme's accent color.</summary>
    public Element Accent() => TextColorToken(ThemeColor.Accent);

    /// <summary>Sets background (and optional subtle border) reactively to the active theme's surface tokens.</summary>
    public Element Surface(bool border = true)
    {
        BackgroundToken(ThemeColor.Surface);
        if (border) BorderToken(1f, ThemeColor.BorderSubtle);
        return this;
    }

    /// <summary>Binds disabled state to a reactive boolean expression.</summary>
    public Element BindDisabled(Func<bool> getter) =>
        BindValue(getter, static (el, disabled) => el.Disabled(disabled));

    /// <summary>Binds disabled state directly to a boolean <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.</summary>
    public Element BindDisabled(IReader<bool> reader) => BindDisabled(reader.Get);

    /// <summary>Binds visibility to a reactive boolean expression.</summary>
    public Element BindVisible(Func<bool> getter) =>
        BindValue(getter, static (el, visible) => el.Visible(visible));

    /// <summary>Binds visibility directly to a boolean <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.</summary>
    public Element BindVisible(IReader<bool> reader) => BindVisible(reader.Get);
}
