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
    private readonly List<Element> _children = [];
    private readonly List<Action<UiTree>> _pendingAttachments = [];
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
    }

    internal int GridColumns { get; init; }
    internal bool IsStack { get; init; }
    public ElementKind Kind { get; }
    public string? Tag { get; set; }
    public Element? Parent { get; private set; }
    public IReadOnlyList<Element> Children => _children;

    public Style Style { get; } = new();
    public Style? HoverStyle { get; private set; }
    public Style? PressedStyle { get; private set; }
    public Style? FocusedStyle { get; private set; }
    public Style? DisabledStyle { get; private set; }
    public Style? EnterStyle { get; private set; }
    public Style? ExitStyle { get; private set; }

    internal bool IsExiting { get; private set; }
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

    // Intrinsic text size cache for ComputeMinContentSize (unwrapped, no ellipsis).
    internal string? CachedIntrinsicTextString;
    internal TextStyle CachedIntrinsicTextStyle;
    internal (float Width, float Height) CachedIntrinsicTextSize;

    // Optional minimum-content size override used by proportional containers (e.g. SplitView).
    internal float? MinContentWidthOverride;
    internal float? MinContentHeightOverride;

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
            InvalidateTextCache();
            MarkLayoutDirty();
            _tree?.NotifyAccessibility(AccessibilityEventKind.NameChanged, AccessibilityId);
        }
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
        _children.Add(child);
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
        if (!_children.Remove(child))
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
        if (_children.Count == 0) return;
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
        _children.Clear();
        for (int i = 0; i < desired.Count; i++)
        {
            Element child = desired[i];
            if (child.Parent != this)
            {
                if (child.Parent is not null) child.Parent.Remove(child);
                child.Parent = this;
                if (_tree is not null) child.AttachToTree(_tree);
            }
            _children.Add(child);
        }
        MarkLayoutDirty();
    }

    internal void AttachToTree(UiTree tree)
    {
        if (_tree == tree) return;
        _tree = tree;
        tree.RegisterElement(this);
        if (_pendingAttachments.Count > 0)
        {
            foreach (Action<UiTree> attach in _pendingAttachments)
            {
                attach(tree);
            }
            _pendingAttachments.Clear();
        }
        for (int i = 0; i < _children.Count; i++)
        {
            _children[i].AttachToTree(tree);
        }
        MarkLayoutDirty();
    }

    internal void DetachFromTree()
    {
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
        for (int i = 0; i < _children.Count; i++)
        {
            _children[i].DetachFromTree();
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
        Element? p = Parent;
        while (p is not null)
        {
            p.HasMeasureCache = false;
            p.HasArrangeCache = false;
            if ((p.Dirty & (DirtyFlags.SubtreeLayout | DirtyFlags.SubtreePaint)) == (DirtyFlags.SubtreeLayout | DirtyFlags.SubtreePaint))
            {
                break;
            }
            p.Dirty |= DirtyFlags.SubtreeLayout | DirtyFlags.SubtreePaint;
            p = p.Parent;
        }
        _tree?.NotifyDirty();
    }

    public void MarkPaintDirty()
    {
        MarkPaintDirtyFromLayout();
        _tree?.NotifyDirty();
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
        _pendingAttachments.Add(tree =>
        {
            OwnedScope ??= tree.CreateChildOwner(Parent?.OwnedScope);
            OwnedScope.Run(() => setup(OwnedScope));
        });
    }

    // ---- Fluent layout & style helpers ----

    public Element WithTag(string tag) { Tag = tag; return this; }
    public Element Direction(Direction dir) { Style.Direction = dir; MarkLayoutDirty(); return this; }
    public Element AlignItems(Align align) { Style.AlignItems = align; MarkLayoutDirty(); return this; }
    public Element AlignSelf(Align align) { Style.AlignSelf = align; MarkLayoutDirty(); return this; }
    public Element Justify(Justify justify) { Style.JustifyContent = justify; MarkLayoutDirty(); return this; }
    public Element Gap(float gap) { Style.Gap = gap; MarkLayoutDirty(); return this; }
    public Element Padding(float all) { Style.Padding = Edges.All(all); MarkLayoutDirty(); return this; }
    public Element Padding(float vertical, float horizontal) { Style.Padding = Edges.Symmetric(vertical, horizontal); MarkLayoutDirty(); return this; }
    public Element Padding(Edges edges) { Style.Padding = edges; MarkLayoutDirty(); return this; }
    public Element Margin(float all) { Style.Margin = Edges.All(all); MarkLayoutDirty(); return this; }
    public Element Margin(float vertical, float horizontal) { Style.Margin = Edges.Symmetric(vertical, horizontal); MarkLayoutDirty(); return this; }
    public Element Margin(Edges edges) { Style.Margin = edges; MarkLayoutDirty(); return this; }
    public Element Size(float width, float height) { Style.Width = width; Style.Height = height; MarkLayoutDirty(); return this; }
    public Element Width(float width) { Style.Width = width; MarkLayoutDirty(); return this; }
    public Element Height(float height) { Style.Height = height; MarkLayoutDirty(); return this; }
    public Element MinWidth(float width) { Style.MinWidth = width; MarkLayoutDirty(); return this; }
    public Element MaxWidth(float width) { Style.MaxWidth = width; MarkLayoutDirty(); return this; }
    public Element MinHeight(float height) { Style.MinHeight = height; MarkLayoutDirty(); return this; }
    public Element MaxHeight(float height) { Style.MaxHeight = height; MarkLayoutDirty(); return this; }
    public Element FlexGrow(float grow = 1f) { Style.FlexGrow = grow; MarkLayoutDirty(); return this; }
    public Element FlexShrink(float shrink) { Style.FlexShrink = shrink; MarkLayoutDirty(); return this; }
    public Element Grow(float grow = 1f) => FlexGrow(grow);
    public Element Shrink(float shrink = 1f) => FlexShrink(shrink);
    public Element NoShrink() => FlexShrink(0f);
    /// <summary>Forbids ellipsis truncation / shrinking on this control and automatically enforces window minimum size so its full content stays visible.</summary>
    public Element NoEllipsis(bool prevent = true)
    {
        Style.NoEllipsis = prevent;
        MarkLayoutDirty();
        return this;
    }
    public Element Wrap(bool wrap = true) { Style.FlexWrap = wrap; MarkLayoutDirty(); return this; }
    public Element Absolute(float? left = null, float? top = null, float? right = null, float? bottom = null)
    {
        Style.Position = PositionMode.Absolute;
        Style.Left = left;
        Style.Top = top;
        Style.Right = right;
        Style.Bottom = bottom;
        MarkLayoutDirty();
        return this;
    }
    public Element ZIndex(int zIndex) { Style.ZIndex = zIndex; MarkPaintDirty(); return this; }
    public Element BackdropBlur(float radiusDip) { Style.BackdropBlur = radiusDip; MarkPaintDirty(); return this; }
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

    public Element Background(Color color) { Style.Background = color; Style.Gradient = null; MarkPaintDirty(); return this; }
    public Element Gradient(Color start, Color end, float angleDegrees = 135f, bool oklab = true)
    {
        Style.Gradient = new GradientFill(start, end, angleDegrees, oklab);
        MarkPaintDirty();
        return this;
    }
    public Element Border(float width, Color color)
    {
        bool widthChanged = Style.BorderWidth != width;
        Style.BorderWidth = width;
        Style.BorderColor = color;
        if (widthChanged) MarkLayoutDirty();
        else MarkPaintDirty();
        return this;
    }
    public Element Radius(float radius, bool continuous = true) { Style.Radius = CornerRadius.All(radius, continuous); MarkPaintDirty(); return this; }
    public Element Radius(CornerRadius radius) { Style.Radius = radius; MarkPaintDirty(); return this; }
    public Element Shadow(float offsetX, float offsetY, float blur, Color color, float spread = 0f, bool inset = false)
    {
        Style.Shadow = new BoxShadow(offsetX, offsetY, blur, spread, color, inset);
        MarkPaintDirty();
        return this;
    }
    public Element ClearShadow() { Style.Shadow = null; MarkPaintDirty(); return this; }
    public Element Opacity(float opacity) { Style.Opacity = opacity; MarkPaintDirty(); return this; }
    public Element Translate(float x, float y) { Style.TranslateX = x; Style.TranslateY = y; MarkPaintDirty(); return this; }
    public Element Scale(float scale) { Style.Scale = scale; MarkPaintDirty(); return this; }
    public Element Transition(StyleTransition transition) { Style.Transition = transition; MarkPaintDirty(); return this; }
    public Element Transition(AnimationSpec spec, TransitionProperties properties = TransitionProperties.All)
    {
        Style.Transition = new StyleTransition(spec, properties);
        MarkPaintDirty();
        return this;
    }
    public Element Enter(Action<Style> configure)
    {
        EnterStyle ??= new Style();
        configure(EnterStyle);
        MarkPaintDirty();
        return this;
    }
    public Element Exit(Action<Style> configure)
    {
        ExitStyle ??= new Style();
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

    public Element FontFamily(string family) { Style.FontFamily = family; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element FontSize(float size) { Style.FontSize = size; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element FontWeight(FontWeight weight) { Style.FontWeight = weight; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element Bold() => FontWeight(Text.FontWeight.Bold);
    public Element SemiBold() => FontWeight(Text.FontWeight.SemiBold);
    public Element Medium() => FontWeight(Text.FontWeight.Medium);
    public Element Regular() => FontWeight(Text.FontWeight.Regular);
    public Element Light() => FontWeight(Text.FontWeight.Light);
    public Element Italic(bool italic = true) { Style.Italic = italic; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element LineHeight(float lineHeight) { Style.LineHeight = lineHeight; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element Color(Color color) { Style.TextColor = color; MarkPaintDirty(); return this; }
    public Element TextAlign(TextAlign align) { Style.TextAlign = align; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element MaxLines(int maxLines, bool ellipsis = true) { Style.MaxLines = maxLines; Style.Ellipsis = ellipsis; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    /// <summary>Enables (default) or disables automatic text wrapping when text exceeds its container width.</summary>
    public Element WordWrap(bool wrap = true) { Style.NoWrap = !wrap; InvalidateTextCache(); MarkLayoutDirty(); return this; }
    public Element NoWrap(bool noWrap = true) { Style.NoWrap = noWrap; InvalidateTextCache(); MarkLayoutDirty(); return this; }

    public Element Hover(Action<Style> configure)
    {
        HoverStyle ??= new Style();
        configure(HoverStyle);
        IsInteractive = true;
        MarkPaintDirty();
        return this;
    }

    public Element Pressed(Action<Style> configure)
    {
        PressedStyle ??= new Style();
        configure(PressedStyle);
        IsInteractive = true;
        MarkPaintDirty();
        return this;
    }

    public Element Focused(Action<Style> configure)
    {
        FocusedStyle ??= new Style();
        configure(FocusedStyle);
        IsFocusable = true;
        IsInteractive = true;
        MarkPaintDirty();
        return this;
    }

    public Element DisabledStyleWith(Action<Style> configure)
    {
        DisabledStyle ??= new Style();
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

    /// <summary>Binds this element's text content to a reactive expression.</summary>
    public Element BindText(Func<string> getter)
    {
        RunInScope(_ =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                if (_tree is { } tree) UiBuildScope.Run(tree, Context, () => TextContent = getter());
                else TextContent = getter();
            });
        });
        return this;
    }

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
    public Element Muted() => ThemeStyle(static (el, t) => el.Color(t.TextMuted));

    /// <summary>Sets text color reactively to the active theme's accent color.</summary>
    public Element Accent() => ThemeStyle(static (el, t) => el.Color(t.Accent));

    /// <summary>Sets background (and optional subtle border) reactively to the active theme's surface tokens.</summary>
    public Element Surface(bool border = true) => ThemeStyle((el, t) =>
    {
        el.Background(t.Surface);
        if (border) el.Border(1f, t.BorderSubtle);
    });

    /// <summary>Binds disabled state to a reactive boolean expression.</summary>
    public Element BindDisabled(Func<bool> getter)
    {
        RunInScope(_ =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                if (_tree is { } tree) UiBuildScope.Run(tree, Context, () => Disabled(getter()));
                else Disabled(getter());
            });
        });
        return this;
    }

    /// <summary>Binds disabled state directly to a boolean <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.</summary>
    public Element BindDisabled(IReader<bool> reader) => BindDisabled(reader.Get);

    /// <summary>Binds visibility to a reactive boolean expression.</summary>
    public Element BindVisible(Func<bool> getter)
    {
        RunInScope(_ =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                if (_tree is { } tree) UiBuildScope.Run(tree, Context, () => Visible(getter()));
                else Visible(getter());
            });
        });
        return this;
    }

    /// <summary>Binds visibility directly to a boolean <see cref="Signal{T}"/> or <see cref="Memo{T}"/>.</summary>
    public Element BindVisible(IReader<bool> reader) => BindVisible(reader.Get);
}
