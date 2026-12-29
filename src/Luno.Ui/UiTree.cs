// Retained UI tree root: owns the Reactive root Owner, theme signal, clipboard,
// layout/paint pipeline, focus/keyboard/IME dispatch, scroll & pointer hit-testing.
// 100% headless-testable without a window.

using System;
using System.Buffers;
using System.Collections.Generic;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

/// <summary>
/// Manages a retained <see cref="Element"/> tree, fine-grained <see cref="Luno.Reactive"/>
/// subscriptions, layout, painting to <see cref="Scene.Scene"/>, focus, keyboard/IME, and pointer interaction.
/// </summary>
public sealed class UiTree : IDisposable
{
    private readonly Owner _rootOwner;
    private readonly TextSystem _textSystem;
    private readonly bool _ownsTextSystem;
    private readonly LayoutEngine _layout;
    private readonly UiPainter _painter;
    private readonly UiAccessibilityTree _accessibility;
    private readonly List<Element> _focusScratch = [];

    private float _laidWidth = -1f;
    private float _laidHeight = -1f;
    private bool _needsFrame = true;

    private Element? _hovered;
    private Element? _pressed;
    private Element? _focused;
    private Element? _scrollbarHovered;
    private Element? _scrollbarDragging;
    private float _scrollbarGrabOffset;
    private float _pointerX;
    private float _pointerY;
    private bool _hasPointer;
    private Cursor _activeCursor = Cursor.Default;
    private TextInputState _lastTextInputState = TextInputState.Inactive;

    public Signal<Theme> Theme { get; }
    public Element Root { get; }
    /// <summary>Viewport-sized layer painted above <see cref="Root"/> for dialogs, menus, tooltips, and toasts.</summary>
    public Element OverlayRoot { get; }
    public IClipboard Clipboard { get; set; }
    public Element? Focused => _focused;
    public IAccessibilityTree Accessibility => _accessibility;
    internal UiAccessibilityTree AccessibilityInternal => _accessibility;
    public FocusManager FocusManager { get; }
    public CommandManager Commands { get; } = new();
    public DragDropManager DragDrop { get; }
    public Element? PointerCapture => _pressed;
    public void CapturePointer(Element target)
    {
        if (target.Tree == this && !target.IsDisabled && target.IsVisible) SetPressed(target);
    }
    public void ReleasePointer(Element target)
    {
        if (_pressed == target) SetPressed(null);
    }
    public FrameClock Clock { get; } = new();
    public bool ReduceMotion { get; set; }
    public bool HasActiveAnimations => Clock.HasActiveAnimations;
    public double? NextWakeDelaySeconds => Clock.NextWakeDelaySeconds;
    public float ViewportWidth => _laidWidth > 0f ? _laidWidth : 0f;
    public float ViewportHeight => _laidHeight > 0f ? _laidHeight : 0f;

    /// <summary>Optional handler invoked on right-click (Button 1) when an element or app wants to show a context menu.</summary>
    public event Action<Element?, float, float>? SecondaryClick;

    public TextSystem TextSystem => _textSystem;
    internal LayoutEngine LayoutEngine => _layout;
    internal ulong LayoutVersion => _layout.LayoutVersion;
    internal UiPainter Painter => _painter;

    /// <summary>Raised when layout or paint state becomes dirty so a host can schedule a frame.</summary>
    public event Action? DirtyChanged;

    /// <summary>Raised when the pointer cursor shape over the tree changes.</summary>
    public event Action<Cursor>? CursorChanged;

    /// <summary>Raised when IME activation or active caret position changes.</summary>
    public event Action<TextInputState>? TextInputChanged;

    public bool NeedsFrame => _needsFrame || Root.Dirty != DirtyFlags.None;

    public UiTree(
        Func<Element> buildView,
        ITextEngine? textEngine = null,
        Theme? initialTheme = null,
        Signal<Theme>? themeSignal = null,
        IClipboard? clipboard = null)
        : this(buildView, new TextSystem(textEngine ?? new StubTextEngine()), ownsTextSystem: true, initialTheme, themeSignal, clipboard)
    {
    }

    public UiTree(
        Func<Element> buildView,
        TextSystem textSystem,
        bool ownsTextSystem = false,
        Theme? initialTheme = null,
        Signal<Theme>? themeSignal = null,
        IClipboard? clipboard = null)
    {
        FocusManager = new(this);
        DragDrop = new(this);
        _accessibility = new UiAccessibilityTree(this);
        _textSystem = textSystem;
        _ownsTextSystem = ownsTextSystem;
        _layout = new LayoutEngine(textSystem);
        _painter = new UiPainter(textSystem, _layout);
        _rootOwner = Reactive.Reactive.NewRoot();
        Theme = themeSignal ?? Reactive.Reactive.NewSignal(initialTheme ?? Luno.Ui.Theme.Dark);
        Clipboard = clipboard ?? new MemoryClipboard();
        Clock.WakeRequested += NotifyDirty;

        Element root = null!;
        UiBuildScope.Run(this, null, () =>
        {
            _rootOwner.Run(() =>
            {
                root = buildView();
            });
        });

        OverlayRoot = new Element(ElementKind.Box);
        OverlayRoot.AttachToTree(this);
        Root = root ?? throw new InvalidOperationException("View builder must return a non-null root Element.");
        Root.AttachToTree(this);

        // Repaint whenever the theme signal switches.
        _rootOwner.Run(() =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                _ = Theme.Get();
                Root.MarkPaintDirty();
                OverlayRoot.MarkPaintDirty();
            });
        });
    }

    internal Owner CreateChildOwner(Owner? parent = null)
    {
        Owner host = parent ?? _rootOwner;
        Owner child = null!;
        host.Run(() => child = Reactive.Reactive.NewOwner());
        return child;
    }

    internal void RegisterElement(Element el) => _accessibility.Register(el);
    internal void UnregisterElement(Element el) => _accessibility.Unregister(el);
    internal void NotifyAccessibility(AccessibilityEventKind kind, int nodeId) => _accessibility.Raise(kind, nodeId);

    internal void NotifyDirty()
    {
        if (!_needsFrame)
        {
            _needsFrame = true;
            DirtyChanged?.Invoke();
        }
    }

    internal void OnElementDetached(Element el)
    {
        if (_scrollbarDragging == el) EndScrollbarDrag();
        if (_scrollbarHovered == el) SetScrollbarHovered(null);
        if (_hovered == el)
        {
            _hovered = null;
            UpdateCursor();
        }
        if (_pressed == el) SetPressed(null);
        if (_focused == el)
        {
            _focused = null;
            el.IsFocused = false;
            el.FocusChangedHandler?.Invoke(false);
            SyncTextInputState(force: true);
            _accessibility.Raise(AccessibilityEventKind.FocusChanged, _accessibility.FocusedId);
        }
    }

    public void Focus(Element? target)
    {
        if (target?.Tree != this || target is { IsDisabled: true } or { IsFocusable: false } or { IsVisible: false })
        {
            target = null;
        }
        if (_focused == target)
        {
            SyncTextInputState();
            return;
        }
        if (_focused is { } prev)
        {
            _focused = null;
            prev.IsFocused = false;
            prev.MarkPaintDirty();
            prev.FocusChangedHandler?.Invoke(false);
        }
        // A blur handler can commit an edit and replace the item under the pointer.
        if (target?.Tree != this) target = null;
        _focused = target;
        if (target is not null)
        {
            target.IsFocused = true;
            target.MarkPaintDirty();
            target.FocusChangedHandler?.Invoke(true);
        }
        SyncTextInputState(force: true);
        _accessibility.Raise(AccessibilityEventKind.FocusChanged, _accessibility.FocusedId);
    }

    public void FocusNext(bool reverse = false)
    {
        List<Element> list = _focusScratch;
        list.Clear();
        // Trap Tab focus inside OverlayRoot whenever a blocking modal/popup overlay is active!
        if (HasBlockingOverlay())
        {
            CollectFocusable(OverlayRoot, list);
        }
        if (list.Count == 0)
        {
            CollectFocusable(Root, list);
        }
        if (list.Count == 0)
        {
            Focus(null);
            return;
        }
        int idx = _focused is null ? -1 : list.IndexOf(_focused);
        int next = idx < 0
            ? (reverse ? list.Count - 1 : 0)
            : (idx + (reverse ? -1 : 1) + list.Count) % list.Count;
        Element target = list[next];
        list.Clear();
        Focus(target);
    }

    internal void SyncTextInputState(bool force = false)
    {
        TextInputState state = TextInputState.Inactive;
        if (_focused is { AcceptsTextInput: true, IsDisabled: false, IsVisible: true } el)
        {
            Rect caret = el.GetCaretRectHandler is not null
                ? el.GetCaretRectHandler()
                : new Rect(el.LayoutRect.X + 8f, el.LayoutRect.Y + 6f, 1f, MathF.Max(16f, el.LayoutRect.H - 12f));
            state = new TextInputState(active: true, caret: caret, secure: el.IsPassword);
        }

        bool changed = force
            || state.Active != _lastTextInputState.Active
            || state.Secure != _lastTextInputState.Secure
            || MathF.Abs(state.Caret.X - _lastTextInputState.Caret.X) > 0.5f
            || MathF.Abs(state.Caret.Y - _lastTextInputState.Caret.Y) > 0.5f
            || MathF.Abs(state.Caret.H - _lastTextInputState.Caret.H) > 0.5f;

        if (changed)
        {
            _lastTextInputState = state;
            TextInputChanged?.Invoke(state);
        }
    }

    public void Layout(float widthDip, float heightDip)
    {
        if (widthDip <= 0f || heightDip <= 0f) return;
        bool resized = MathF.Abs(widthDip - _laidWidth) > 0.01f || MathF.Abs(heightDip - _laidHeight) > 0.01f;
        bool rootDirty = (Root.Dirty & (DirtyFlags.Layout | DirtyFlags.SubtreeLayout)) != 0;
        bool overlayDirty = (OverlayRoot.Dirty & (DirtyFlags.Layout | DirtyFlags.SubtreeLayout)) != 0;
        if (!resized && !rootDirty && !overlayDirty)
        {
            return;
        }
        _laidWidth = widthDip;
        _laidHeight = heightDip;
        Theme t = Theme.Peek();
        InheritedText rootText = InheritedText.Default with { Color = t.Text };
        if (resized || rootDirty)
        {
            _layout.Layout(Root, widthDip, heightDip, rootText);
        }
        if (resized || overlayDirty || OverlayRoot.Children.Count > 0)
        {
            _layout.Layout(OverlayRoot, widthDip, heightDip, rootText);
        }
        if (_hasPointer)
        {
            UpdateHover(_pointerX, _pointerY);
        }
        SyncTextInputState();
    }

    /// <summary>Computes the minimum content size (in DIPs) required to display all non-ellipsizable and fixed flow controls without truncation or overlap.</summary>
    public (float Width, float Height) ComputeMinContentSize(out bool hasNoEllipsis)
    {
        Theme t = Theme.Peek();
        InheritedText rootText = InheritedText.Default with { Color = t.Text };
        return _layout.ComputeMinContentSize(Root, rootText, out hasNoEllipsis);
    }

    /// <summary>Computes the minimum content size (in DIPs) required by the current tree.</summary>
    public (float Width, float Height) ComputeMinContentSize() => ComputeMinContentSize(out _);

    /// <summary>Advances active animations and due timers to current clock time.</summary>
    public bool Tick() => Clock.Tick();

    /// <summary>Advances the animation clock deterministically by <paramref name="deltaSeconds"/> (for tests).</summary>
    public bool AdvanceTime(double deltaSeconds) => Clock.Advance(deltaSeconds);

    public void Paint(Scene.Scene scene, float widthDip, float heightDip, float scale)
    {
        Layout(widthDip, heightDip);
        Theme t = Theme.Peek();
        InheritedText rootText = InheritedText.Default with { Color = t.Text };
        _painter.Paint(scene, Root, OverlayRoot, widthDip, heightDip, scale, t.WindowBackground, rootText, t);
        _needsFrame = false;
        SyncTextInputState();
    }

    /// <summary>Processes a platform <see cref="SurfaceEvent"/> (pointer, scroll, keyboard, IME, blur).</summary>
    public bool DispatchEvent(SurfaceEvent e)
    {
        switch (e.Kind)
        {
            case SurfaceEventKind.PointerMove:
                _hasPointer = true;
                _pointerX = (float)e.X;
                _pointerY = (float)e.Y;
                if (_scrollbarDragging is { } scrollDrag)
                {
                    DragScrollbarTo(scrollDrag, _pointerY);
                    return true;
                }
                if (DragDrop.Move(_pointerX, _pointerY, e.Mods)) return true;
                if (_pressed is { IsDisabled: false } dragTarget)
                {
                    var pe = MakePointerEvent(dragTarget, e);
                    dragTarget.PointerMoveHandler?.Invoke(pe);
                    // While dragging/capturing a control, never hover unrelated sibling controls.
                    bool stillOver = ContainsPoint(dragTarget.LayoutRect, _pointerX, _pointerY);
                    SetHovered(stillOver ? dragTarget : null);
                    return true;
                }
                UpdateScrollbarHover(_pointerX, _pointerY);
                UpdateHover(_pointerX, _pointerY);
                return false;

            case SurfaceEventKind.PointerLeave:
                _hasPointer = false;
                SetScrollbarHovered(null);
                SetHovered(null);
                return false;

            case SurfaceEventKind.PointerDown:
                _hasPointer = true;
                _pointerX = (float)e.X;
                _pointerY = (float)e.Y;
                UpdateScrollbarHover(_pointerX, _pointerY);
                UpdateHover(_pointerX, _pointerY);
                if (e.Button == 0)
                {
                    if (TryBeginScrollbarDrag(_pointerX, _pointerY))
                    {
                        return true;
                    }

                    Element? focusTarget = FindFocusableAncestor(_hovered);
                    Focus(focusTarget);

                    if (_hovered is { IsDisabled: false } target)
                    {
                        SetPressed(target);
                        var pe = MakePointerEvent(target, e);
                        DragDrop.Arm(target, pe);
                        for (var parent = target.Parent; parent != null; parent = parent.Parent)
                        {
                            if (parent.ItemPressed == null) continue;
                            parent.ItemPressed(target, pe);
                            break;
                        }
                        target.PointerDownHandler?.Invoke(pe);
                        SyncTextInputState();
                        return pe.Handled;
                    }
                }
                else if (e.Button == 1)
                {
                    if (DispatchSecondaryClick(e))
                    {
                        return true;
                    }
                    SecondaryClick?.Invoke(_hovered, _pointerX, _pointerY);
                    return true;
                }
                return false;

            case SurfaceEventKind.PointerUp:
                _hasPointer = true;
                _pointerX = (float)e.X;
                _pointerY = (float)e.Y;
                if (e.Button == 0 && _scrollbarDragging is not null)
                {
                    EndScrollbarDrag();
                    UpdateScrollbarHover(_pointerX, _pointerY);
                    UpdateHover(_pointerX, _pointerY);
                    return true;
                }
                UpdateScrollbarHover(_pointerX, _pointerY);
                UpdateHover(_pointerX, _pointerY);
                if (e.Button == 0 && DragDrop.Finish(_pointerX, _pointerY, e.Mods))
                {
                    SetPressed(null);
                    return true;
                }
                if (e.Button == 0 && _pressed is { } pressed)
                {
                    SetPressed(null);
                    var pe = MakePointerEvent(pressed, e);
                    pressed.PointerUpHandler?.Invoke(pe);
                    if (!pressed.IsDisabled && ContainsPoint(pressed.LayoutRect, _pointerX, _pointerY))
                    {
                        pressed.ClickHandler?.Invoke();
                    }
                    SyncTextInputState();
                    return true;
                }
                return false;

            case SurfaceEventKind.PointerCancel:
                DragDrop.Cancel();
                EndScrollbarDrag();
                SetPressed(null);
                return false;

            case SurfaceEventKind.PointerScroll:
                return HandleScroll((float)e.X, (float)e.Y, (float)e.DX, (float)e.DY);

            case SurfaceEventKind.KeyPressed:
                if (e.Key == Key.Escape && DragDrop.Active)
                {
                    DragDrop.Cancel();
                    SetPressed(null);
                    return true;
                }
                return HandleKeyDown(e);

            case SurfaceEventKind.KeyReleased:
                return HandleKeyUp(e);

            case SurfaceEventKind.TextInput:
                if (_focused is { IsDisabled: false, TextInputHandler: { } onText } && !string.IsNullOrEmpty(e.Text))
                {
                    onText(e.Text);
                    SyncTextInputState();
                    return true;
                }
                return false;

            case SurfaceEventKind.TextComposition:
                if (_focused is { IsDisabled: false, TextCompositionHandler: { } onComp })
                {
                    onComp(e.Text ?? string.Empty, e.Caret);
                    SyncTextInputState();
                    return true;
                }
                return false;

            case SurfaceEventKind.Blur:
                DragDrop.Cancel();
                EndScrollbarDrag();
                SetScrollbarHovered(null);
                SetPressed(null);
                if (_focused is { TextCompositionHandler: { } clearComp })
                {
                    clearComp(string.Empty, 0);
                }
                return false;

            default:
                return false;
        }
    }

    private bool HandleKeyDown(SurfaceEvent e)
    {
        var ke = new KeyEvent
        {
            Key = e.Key,
            PhysicalKey = e.PhysicalKey,
            Mods = e.Mods,
            Repeat = e.Repeat,
        };

        var shortcut = new Shortcut(e.Key == Key.Unknown ? e.PhysicalKey : e.Key, e.Mods);
        Element? cur = _focused;
        while (cur is not null)
        {
            if (!cur.IsDisabled && cur.KeyDownHandler is { } handler)
            {
                handler(ke);
                if (ke.Handled)
                {
                    SyncTextInputState();
                    return true;
                }
            }
            if (!cur.IsDisabled && !e.Repeat && cur.Shortcuts?.Execute(shortcut) == true) return true;
            cur = cur.Parent;
        }
        if (!e.Repeat && !HasBlockingOverlay() && Commands.Execute(shortcut)) return true;

        // Default Tab / Shift+Tab focus traversal
        if (e.Key == Key.Tab && (e.Mods & (Modifiers.Ctrl | Modifiers.Alt | Modifiers.Super)) == 0)
        {
            FocusNext(reverse: (e.Mods & Modifiers.Shift) != 0);
            return true;
        }

        // Default Enter / Space activation for focused non-text interactive controls (buttons, checkboxes)
        if (_focused is { AcceptsTextInput: false, IsDisabled: false, ClickHandler: { } click }
            && e.Key is Key.Enter or Key.Space
            && !e.Repeat)
        {
            click();
            return true;
        }

        return false;
    }

    private bool HasBlockingOverlay()
    {
        for (int i = 0; i < OverlayRoot.Children.Count; i++)
        {
            Element child = OverlayRoot.Children[i];
            if (child.IsVisible && !child.IsExiting && !child.NonBlockingOverlay)
            {
                return true;
            }
        }
        return false;
    }

    private bool HandleKeyUp(SurfaceEvent e)
    {
        var ke = new KeyEvent
        {
            Key = e.Key,
            PhysicalKey = e.PhysicalKey,
            Mods = e.Mods,
            Repeat = false,
        };
        Element? cur = _focused;
        while (cur is not null)
        {
            if (!cur.IsDisabled && cur.KeyUpHandler is { } handler)
            {
                handler(ke);
                if (ke.Handled) return true;
            }
            cur = cur.Parent;
        }
        return false;
    }

    internal bool HandleScroll(float x, float y, float dx, float dy)
    {
        Element? node = HitTestOverlayAny(x, y) ?? HitTestAny(Root, x, y);
        while (node is not null)
        {
            if (node.ScrollWheelHandler is { } custom && custom(dx, dy))
            {
                return true;
            }
            if ((node.Style.Overflow ?? Overflow.Visible) == Overflow.Scroll && node.ScrollBy(dx, dy))
            {
                return true;
            }
            node = node.Parent;
        }
        return false;
    }

    /// <summary>Finds the first element in the tree (including overlays) with matching <see cref="Element.Tag"/>.</summary>
    public Element? FindByTag(string tag) => FindByTag(OverlayRoot, tag) ?? FindByTag(Root, tag);

    private static Element? FindByTag(Element node, string tag)
    {
        if (node.Tag == tag) return node;
        for (int i = 0; i < node.Children.Count; i++)
        {
            Element? found = FindByTag(node.Children[i], tag);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>Hit-tests front-to-back (overlays first, respecting ZIndex) and returns the topmost interactive element at (x, y) DIPs.</summary>
    public Element? HitTest(float x, float y) =>
        (OverlayRoot.Children.Count > 0 ? HitTestNode(OverlayRoot, x, y) : null) ?? HitTestNode(Root, x, y);

    private static Element? HitTestNode(Element node, float x, float y)
    {
        if (!node.IsVisible || node.IsExiting || node.HitTestTransparent) return null;
        bool inside = ContainsPoint(node.LayoutRect, x, y);
        Overflow ov = node.Style.Overflow ?? Overflow.Visible;
        if (ov is Overflow.Hidden or Overflow.Scroll && !inside)
        {
            return null;
        }

        // Front-to-back respecting ZIndex.
        if (node.Children.Count > 0)
        {
            if (!UiPainter.HasCustomZIndex(node.Children))
            {
                for (int i = node.Children.Count - 1; i >= 0; i--)
                {
                    Element? hit = HitTestNode(node.Children[i], x, y);
                    if (hit is not null) return hit;
                }
            }
            else
            {
                Element? hit = HitTestOrderedChildren(node.Children, x, y);
                if (hit is not null) return hit;
            }
        }

        if (inside && node.IsInteractive)
        {
            return node;
        }
        return null;
    }

    private static Element? HitTestOrderedChildren(IReadOnlyList<Element> children, float x, float y)
    {
        int n = children.Count;
        int[]? rented = n > 32 ? ArrayPool<int>.Shared.Rent(n) : null;
        Span<int> order = rented is not null ? rented.AsSpan(0, n) : stackalloc int[n];
        try
        {
            UiPainter.FillSortedChildOrder(children, order);
            for (int i = n - 1; i >= 0; i--)
            {
                Element? hit = HitTestNode(children[order[i]], x, y);
                if (hit is not null) return hit;
            }
            return null;
        }
        finally
        {
            if (rented is not null) ArrayPool<int>.Shared.Return(rented);
        }
    }

    private bool DispatchSecondaryClick(SurfaceEvent e)
    {
        Element? target = HitTestOverlayForSecondaryClick(_pointerX, _pointerY)
            ?? (HasBlockingOverlay() ? null : HitTestAny(Root, _pointerX, _pointerY));
        for (Element? cur = target; cur is not null; cur = cur.Parent)
        {
            if (cur.IsDisabled || cur.SecondaryClickHandler is not { } handler) continue;
            var pe = MakePointerEvent(cur, e);
            handler(pe);
            if (pe.Handled) return true;
        }
        return false;
    }

    private Element? HitTestOverlayForSecondaryClick(float x, float y)
    {
        for (int i = OverlayRoot.Children.Count - 1; i >= 0; i--)
        {
            Element child = OverlayRoot.Children[i];
            if (child.NonBlockingOverlay) continue;
            if (HitTestAny(child, x, y) is { } hit) return hit;
        }
        return null;
    }

    internal Element? DropHit(float x, float y) =>
        HitTestOverlayAny(x, y) ?? HitTestAny(Root, x, y);

    private Element? HitTestOverlayAny(float x, float y)
    {
        for (int i = OverlayRoot.Children.Count - 1; i >= 0; i--)
        {
            Element? hit = HitTestAny(OverlayRoot.Children[i], x, y);
            if (hit is not null) return hit;
        }
        return null;
    }

    private static Element? HitTestAny(Element node, float x, float y)
    {
        if (!node.IsVisible || node.IsExiting || node.HitTestTransparent) return null;
        bool inside = ContainsPoint(node.LayoutRect, x, y);
        Overflow ov = node.Style.Overflow ?? Overflow.Visible;
        if (ov is Overflow.Hidden or Overflow.Scroll && !inside)
        {
            return null;
        }
        for (int i = node.Children.Count - 1; i >= 0; i--)
        {
            Element? hit = HitTestAny(node.Children[i], x, y);
            if (hit is not null) return hit;
        }
        return inside ? node : null;
    }

    private static Element? FindFocusableAncestor(Element? el)
    {
        Element? cur = el;
        while (cur is not null)
        {
            if (cur.IsFocusable && !cur.IsDisabled && cur.IsVisible) return cur;
            cur = cur.Parent;
        }
        return null;
    }

    private static void CollectFocusable(Element node, List<Element> list)
    {
        if (!node.IsVisible || node.IsDisabled || node.IsExiting) return;
        if (node.IsFocusable) list.Add(node);
        for (int i = 0; i < node.Children.Count; i++)
        {
            CollectFocusable(node.Children[i], list);
        }
    }

    private void UpdateHover(float x, float y)
    {
        Element? hit = HitTest(x, y);
        if (hit is { IsDisabled: true })
        {
            hit = null;
        }
        SetHovered(hit);
    }

    private void SetHovered(Element? next)
    {
        if (_hovered == next) return;
        if (_hovered is { } prev)
        {
            prev.IsHovered = false;
            prev.MarkPaintDirty();
            prev.PointerLeaveHandler?.Invoke();
        }
        _hovered = next;
        if (next is not null)
        {
            next.IsHovered = true;
            next.MarkPaintDirty();
            next.PointerEnterHandler?.Invoke();
        }
        UpdateCursor();
    }

    private void UpdateCursor()
    {
        Cursor desired = Cursor.Default;
        if (_scrollbarDragging is null && _scrollbarHovered is null)
        {
            Element? cur = _pressed ?? _hovered;
            while (cur is not null)
            {
                if (cur.Style.Cursor is { } c)
                {
                    desired = c;
                    break;
                }
                cur = cur.Parent;
            }
        }
        if (desired != _activeCursor)
        {
            _activeCursor = desired;
            CursorChanged?.Invoke(desired);
        }
    }

    private void UpdateScrollbarHover(float x, float y) =>
        SetScrollbarHovered(FindScrollbarHit(x, y));

    private void SetScrollbarHovered(Element? next)
    {
        if (_scrollbarHovered == next) return;
        if (_scrollbarHovered is { } prev)
        {
            prev.IsScrollbarHovered = false;
            prev.MarkPaintDirty();
        }
        _scrollbarHovered = next;
        if (next is not null)
        {
            next.IsScrollbarHovered = true;
            next.MarkPaintDirty();
        }
        UpdateCursor();
    }

    private Element? FindScrollbarHit(float x, float y)
    {
        Element? node = HitTestOverlayAny(x, y) ?? HitTestAny(Root, x, y);
        while (node is not null)
        {
            if (!node.IsDisabled &&
                node.TryGetVerticalScrollbar(out Rect hitRect, out _, out _, out _, out _, out _) &&
                ContainsPoint(hitRect, x, y))
            {
                return node;
            }
            node = node.Parent;
        }
        return null;
    }

    private bool TryBeginScrollbarDrag(float x, float y)
    {
        Element? target = FindScrollbarHit(x, y);
        if (target is null) return false;
        if (!target.TryGetVerticalScrollbar(out _, out Rect thumb, out _, out _, out _, out _)) return false;

        _scrollbarDragging = target;
        target.IsScrollbarDragging = true;
        target.MarkPaintDirty();

        if (y >= thumb.Y && y <= thumb.Y + thumb.H)
        {
            _scrollbarGrabOffset = y - thumb.Y;
        }
        else
        {
            // Clicked on the track outside the thumb: jump thumb center to pointer and allow immediate drag.
            _scrollbarGrabOffset = thumb.H * 0.5f;
            DragScrollbarTo(target, y);
        }
        UpdateCursor();
        return true;
    }

    private void DragScrollbarTo(Element el, float pointerY)
    {
        if (!el.TryGetVerticalScrollbar(out _, out _, out float trackTop, out float thumbRange, out float maxScroll, out _))
        {
            return;
        }
        float desiredThumbTop = pointerY - _scrollbarGrabOffset;
        float progress = Math.Clamp((desiredThumbTop - trackTop) / thumbRange, 0f, 1f);
        el.SetScrollY(progress * maxScroll);
    }

    private void EndScrollbarDrag()
    {
        if (_scrollbarDragging is not { } prev) return;
        prev.IsScrollbarDragging = false;
        prev.MarkPaintDirty();
        _scrollbarDragging = null;
        UpdateCursor();
    }

    private void SetPressed(Element? next)
    {
        if (_pressed == next) return;
        if (_pressed is { } prev)
        {
            prev.IsPressed = false;
            prev.CaptureEnded?.Invoke();
            prev.MarkPaintDirty();
        }
        _pressed = next;
        if (next is not null)
        {
            next.IsPressed = true;
            next.MarkPaintDirty();
        }
        UpdateCursor();
    }

    private static bool ContainsPoint(Rect r, float x, float y) =>
        x >= r.X && y >= r.Y && x < r.X + r.W && y < r.Y + r.H;

    private static PointerEvent MakePointerEvent(Element target, SurfaceEvent e) => new()
    {
        X = (float)e.X,
        Y = (float)e.Y,
        LocalX = (float)e.X - target.LayoutRect.X,
        LocalY = (float)e.Y - target.LayoutRect.Y,
        Button = e.Button,
        Clicks = e.Clicks,
        Mods = e.Mods,
    };

    public void Dispose()
    {
        Clock.WakeRequested -= NotifyDirty;
        DragDrop.Cancel();
        Clock.Clear();
        OverlayRoot.DetachFromTree();
        Root.DetachFromTree();
        _rootOwner.Dispose();
        if (_ownsTextSystem)
        {
            _textSystem.Dispose();
        }
    }
}

/// <summary>Ambient scope tracking the active <see cref="UiTree"/> during view construction.</summary>
internal static class UiBuildScope
{
    [ThreadStatic]
    private static UiTree? _current;

    internal static UiTree? Current => _current;

    [ThreadStatic]
    internal static ViewContext? Context;

    internal static void Run(UiTree tree, ViewContext? context, Action action)
    {
        UiTree? prev = _current;
        var previousContext = Context;
        Context = context;
        _current = tree;
        try
        {
            action();
        }
        finally
        {
            Context = previousContext;
            _current = prev;
        }
    }

    internal static T Run<T>(UiTree tree, ViewContext? context, Func<T> func)
    {
        UiTree? prev = _current;
        var previousContext = Context;
        Context = context;
        _current = tree;
        try
        {
            return func();
        }
        finally
        {
            Context = previousContext;
            _current = prev;
        }
    }
}
