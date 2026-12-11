// Retained UI tree root: owns the Reactive root Owner, theme signal, layout/paint
// pipeline, and front-to-back pointer hit-testing. Headless-testable without a window.

using System;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Text;

namespace Luno.Ui;

/// <summary>
/// Manages a retained <see cref="Element"/> tree, fine-grained <see cref="Luno.Reactive"/>
/// subscriptions, layout, painting to <see cref="Scene.Scene"/>, and pointer interaction.
/// </summary>
public sealed class UiTree : IDisposable
{
    private readonly Owner _rootOwner;
    private readonly TextSystem _textSystem;
    private readonly bool _ownsTextSystem;
    private readonly LayoutEngine _layout;
    private readonly UiPainter _painter;

    private float _laidWidth = -1f;
    private float _laidHeight = -1f;
    private bool _needsFrame = true;

    private Element? _hovered;
    private Element? _pressed;
    private float _pointerX;
    private float _pointerY;
    private bool _hasPointer;

    public Signal<Theme> Theme { get; }
    public Element Root { get; }

    /// <summary>Raised when layout or paint state becomes dirty so a host can schedule a frame.</summary>
    public event Action? DirtyChanged;

    public bool NeedsFrame => _needsFrame || Root.Dirty != DirtyFlags.None;

    public UiTree(Func<Element> buildView, ITextEngine? textEngine = null, Theme? initialTheme = null, Signal<Theme>? themeSignal = null)
        : this(buildView, new TextSystem(textEngine ?? new StubTextEngine()), ownsTextSystem: true, initialTheme, themeSignal)
    {
    }

    public UiTree(Func<Element> buildView, TextSystem textSystem, bool ownsTextSystem = false, Theme? initialTheme = null, Signal<Theme>? themeSignal = null)
    {
        _textSystem = textSystem;
        _ownsTextSystem = ownsTextSystem;
        _layout = new LayoutEngine(textSystem);
        _painter = new UiPainter(textSystem, _layout);
        _rootOwner = Reactive.Reactive.NewRoot();
        Theme = themeSignal ?? Reactive.Reactive.NewSignal(initialTheme ?? Luno.Ui.Theme.Dark);

        Element root = null!;
        UiBuildScope.Run(this, () =>
        {
            _rootOwner.Run(() =>
            {
                root = buildView();
            });
        });

        Root = root ?? throw new InvalidOperationException("View builder must return a non-null root Element.");
        Root.AttachToTree(this);

        // Repaint whenever the theme signal switches.
        _rootOwner.Run(() =>
        {
            Reactive.Reactive.NewEffect(() =>
            {
                _ = Theme.Get();
                Root.MarkPaintDirty();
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
        if (_hovered == el) _hovered = null;
        if (_pressed == el) _pressed = null;
    }

    public void Layout(float widthDip, float heightDip)
    {
        if (widthDip <= 0f || heightDip <= 0f) return;
        bool resized = MathF.Abs(widthDip - _laidWidth) > 0.01f || MathF.Abs(heightDip - _laidHeight) > 0.01f;
        if (!resized && (Root.Dirty & (DirtyFlags.Layout | DirtyFlags.SubtreeLayout)) == 0)
        {
            return;
        }
        _laidWidth = widthDip;
        _laidHeight = heightDip;
        Theme t = Theme.Peek();
        InheritedText rootText = InheritedText.Default with { Color = t.Text };
        _layout.Layout(Root, widthDip, heightDip, rootText);
        if (_hasPointer)
        {
            UpdateHover(_pointerX, _pointerY);
        }
    }

    public void Paint(Scene.Scene scene, float widthDip, float heightDip, float scale)
    {
        Layout(widthDip, heightDip);
        Theme t = Theme.Peek();
        InheritedText rootText = InheritedText.Default with { Color = t.Text };
        _painter.Paint(scene, Root, widthDip, heightDip, scale, t.WindowBackground, rootText);
        _needsFrame = false;
    }

    /// <summary>Processes a platform <see cref="SurfaceEvent"/> (pointer hover, press, release, click).</summary>
    public bool DispatchEvent(SurfaceEvent e)
    {
        switch (e.Kind)
        {
            case SurfaceEventKind.PointerMove:
                _hasPointer = true;
                _pointerX = (float)e.X;
                _pointerY = (float)e.Y;
                UpdateHover(_pointerX, _pointerY);
                return false;

            case SurfaceEventKind.PointerLeave:
                _hasPointer = false;
                SetHovered(null);
                return false;

            case SurfaceEventKind.PointerDown:
                _hasPointer = true;
                _pointerX = (float)e.X;
                _pointerY = (float)e.Y;
                UpdateHover(_pointerX, _pointerY);
                if (e.Button == 0 && _hovered is { IsDisabled: false } target)
                {
                    SetPressed(target);
                    var pe = MakePointerEvent(target, e);
                    target.PointerDownHandler?.Invoke(pe);
                    return pe.Handled;
                }
                return false;

            case SurfaceEventKind.PointerUp:
                _hasPointer = true;
                _pointerX = (float)e.X;
                _pointerY = (float)e.Y;
                UpdateHover(_pointerX, _pointerY);
                if (e.Button == 0 && _pressed is { } pressed)
                {
                    SetPressed(null);
                    var pe = MakePointerEvent(pressed, e);
                    pressed.PointerUpHandler?.Invoke(pe);
                    if (!pressed.IsDisabled && ContainsPoint(pressed.LayoutRect, _pointerX, _pointerY))
                    {
                        pressed.ClickHandler?.Invoke();
                    }
                    return true;
                }
                return false;

            case SurfaceEventKind.PointerCancel:
                SetPressed(null);
                return false;

            default:
                return false;
        }
    }

    /// <summary>Finds the first element in the tree with matching <see cref="Element.Tag"/>.</summary>
    public Element? FindByTag(string tag) => FindByTag(Root, tag);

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

    /// <summary>Hit-tests front-to-back and returns the topmost interactive element at (x, y) DIPs.</summary>
    public Element? HitTest(float x, float y) => HitTestNode(Root, x, y);

    private static Element? HitTestNode(Element node, float x, float y)
    {
        if (!node.IsVisible) return null;
        bool inside = ContainsPoint(node.LayoutRect, x, y);
        if ((node.Style.Overflow ?? Overflow.Visible) == Overflow.Hidden && !inside)
        {
            return null;
        }

        // Front-to-back: later children paint on top of earlier ones.
        for (int i = node.Children.Count - 1; i >= 0; i--)
        {
            Element? hit = HitTestNode(node.Children[i], x, y);
            if (hit is not null) return hit;
        }

        if (inside && node.IsInteractive)
        {
            return node;
        }
        return null;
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
    }

    private void SetPressed(Element? next)
    {
        if (_pressed == next) return;
        if (_pressed is { } prev)
        {
            prev.IsPressed = false;
            prev.MarkPaintDirty();
        }
        _pressed = next;
        if (next is not null)
        {
            next.IsPressed = true;
            next.MarkPaintDirty();
        }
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

    internal static void Run(UiTree tree, Action action)
    {
        UiTree? prev = _current;
        _current = tree;
        try
        {
            action();
        }
        finally
        {
            _current = prev;
        }
    }
}
