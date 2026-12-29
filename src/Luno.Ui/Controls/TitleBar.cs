// Framework-styled custom window title bar for frameless windows:
// theme-unified chrome, draggable empty area, double-click maximize/restore,
// flexible leading/center/trailing slots, and crisp vector-drawn window caption buttons.

using System;
using System.Numerics;
using Luno.Core;
using Luno.Platform;
using Luno.Reactive;
using Luno.Scene;

namespace Luno.Ui;

public static partial class Views
{
    /// <summary>
    /// Creates a theme-unified custom window title bar with drag-to-move, double-click maximize/restore,
    /// customizable leading/center/trailing content slots, and crisp caption buttons.
    /// </summary>
    public static Element TitleBar(
        string? title = null,
        Element? leading = null,
        Element? center = null,
        Element? trailing = null,
        Action? onDragMove = null,
        Action? onMinimize = null,
        Action? onToggleMaximize = null,
        Action? onClose = null,
        IReader<bool>? isMaximized = null,
        IReader<bool>? isActive = null,
        bool showMinimize = true,
        bool showMaximize = true,
        bool showClose = true,
        float height = 40f,
        bool border = true)
    {
        Element DragSpacer()
        {
            Element sp = Spacer();
            sp.AlignSelf(Align.Stretch);
            AttachDragBehavior(sp, onDragMove, onToggleMaximize);
            return sp;
        }

        Element leftSlot = Row().Gap(8f).Padding(0f, 12f).AlignSelf(Align.Stretch).NoShrink();
        if (leading is not null)
        {
            leftSlot.Add(leading);
        }
        if (!string.IsNullOrEmpty(title))
        {
            Element titleLabel = Label(title)
                .FontSize(12.5f)
                .SemiBold()
                .NoWrap()
                .MaxLines(1, ellipsis: true);
            if (isActive is not null)
            {
                titleLabel.ThemeStyle((el, t) => el.Color(isActive.Get() ? t.Text : t.TextMuted));
            }
            leftSlot.Add(titleLabel);
        }
        AttachDragBehavior(leftSlot, onDragMove, onToggleMaximize);

        Element rightSlot = Row().Gap(0f).AlignSelf(Align.Stretch).NoShrink();
        if (trailing is not null)
        {
            rightSlot.Add(Row(trailing).Gap(6f).Padding(0f, 8f).AlignSelf(Align.Stretch).NoShrink());
        }

        if (showMinimize && onMinimize is not null)
        {
            rightSlot.Add(CaptionButton(CaptionGlyph.Minimize, "最小化", onMinimize, height, isMaximized, isActive, isClose: false));
        }
        if (showMaximize && onToggleMaximize is not null)
        {
            rightSlot.Add(CaptionButton(CaptionGlyph.Maximize, "最大化 / 还原", onToggleMaximize, height, isMaximized, isActive, isClose: false));
        }
        if (showClose && onClose is not null)
        {
            rightSlot.Add(CaptionButton(CaptionGlyph.Close, "关闭", onClose, height, isMaximized, isActive, isClose: true));
        }

        Element bar = center is not null
            ? Row(leftSlot, DragSpacer(), center, DragSpacer(), rightSlot)
            : Row(leftSlot, DragSpacer(), rightSlot);

        bar.Height(height)
           .NoShrink()
           .AlignItems(Align.Center)
           .Overflow(Overflow.Hidden)
           .ThemeStyle((el, t) =>
           {
               el.Background(t.CardBackground);
           });

        if (border)
        {
            return Column(bar, Divider()).NoShrink();
        }
        return bar;
    }

    private static void AttachDragBehavior(Element el, Action? onDragMove, Action? onToggleMaximize)
    {
        if (onDragMove is null && onToggleMaximize is null) return;
        el.OnPointerDown(e =>
        {
            if (e.Clicks >= 2 && onToggleMaximize is not null)
            {
                onToggleMaximize();
                e.Handled = true;
            }
            else if (e.Clicks == 1 && onDragMove is not null)
            {
                onDragMove();
                e.Handled = true;
            }
        });
    }

    private enum CaptionGlyph : byte
    {
        Minimize = 0,
        Maximize = 1,
        Close = 2,
    }

    private static Element CaptionButton(
        CaptionGlyph glyph,
        string tooltip,
        Action onClick,
        float height,
        IReader<bool>? isMaximized,
        IReader<bool>? isActive,
        bool isClose)
    {
        Color closeHover = new(196, 43, 28, 255);
        Color closePressed = new(168, 34, 21, 255);

        Element btn = new Element(ElementKind.Box)
            .Size(46f, height)
            .NoShrink()
            .Cursor(Cursor.Pointer)
            .AccessibleRole(AccessibilityRole.Button, leaf: true)
            .AccessibleName(tooltip)
            .Transition(AnimationSpec.Fast, TransitionProperties.Colors)
            .OnClick(onClick);

        btn.ThemeStyle((el, t) =>
        {
            _ = isMaximized?.Get();
            _ = isActive?.Get();
            el.Background(Color.Transparent)
              .Hover(h => h.Background = isClose ? closeHover : t.SurfaceHover)
              .Pressed(p => p.Background = isClose ? closePressed : t.SurfacePressed);
            el.MarkPaintDirty();
        });

        btn.OnCustomPaint((scene, node, scale, opacity) =>
        {
            Rect r = node.LayoutRect;
            if (r.W <= 0f || r.H <= 0f) return;

            Theme th = node.Tree?.Theme.Peek() ?? Theme.Dark;
            bool active = isActive?.Peek() ?? true;
            Color fg = isClose && (node.IsHovered || node.IsPressed)
                ? Color.White
                : (active ? th.Text : th.TextMuted);

            float cx = (r.X + r.W * 0.5f) * scale;
            float cy = (r.Y + r.H * 0.5f) * scale;
            float stroke = MathF.Max(1f, MathF.Round(1.1f * scale));

            switch (glyph)
            {
                case CaptionGlyph.Minimize:
                {
                    float w = 10f * scale;
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(MathF.Round(cx - w * 0.5f), MathF.Round(cy), MathF.Round(w), stroke),
                        Color = fg,
                        Opacity = opacity,
                    });
                    break;
                }
                case CaptionGlyph.Maximize:
                {
                    bool maximized = isMaximized?.Peek() ?? false;
                    if (!maximized)
                    {
                        float s = MathF.Round(10f * scale);
                        scene.Ops.Add(new Op
                        {
                            Kind = OpKind.Fill,
                            Rect = new Rect(MathF.Round(cx - s * 0.5f), MathF.Round(cy - s * 0.5f), s, s),
                            Radii = new Vector4(1.2f * scale),
                            Color = Color.Transparent,
                            Border = new Vector4(stroke),
                            BorderColor = fg,
                            Opacity = opacity,
                        });
                    }
                    else
                    {
                        // Restore double-square glyph (back top-right L-corner + front square)
                        float s = MathF.Round(8f * scale);
                        float off = MathF.Round(2f * scale);
                        float fx = MathF.Round(cx - s * 0.5f - off * 0.5f);
                        float fy = MathF.Round(cy - s * 0.5f + off * 0.5f);
                        // Back square top bar & right bar
                        scene.Ops.Add(new Op
                        {
                            Kind = OpKind.Fill,
                            Rect = new Rect(fx + off, fy - off, s, stroke),
                            Color = fg,
                            Opacity = opacity,
                        });
                        scene.Ops.Add(new Op
                        {
                            Kind = OpKind.Fill,
                            Rect = new Rect(fx + off + s - stroke, fy - off, stroke, s),
                            Color = fg,
                            Opacity = opacity,
                        });
                        // Front square outline
                        scene.Ops.Add(new Op
                        {
                            Kind = OpKind.Fill,
                            Rect = new Rect(fx, fy, s, s),
                            Radii = new Vector4(1f * scale),
                            Color = Color.Transparent,
                            Border = new Vector4(stroke),
                            BorderColor = fg,
                            Opacity = opacity,
                        });
                    }
                    break;
                }
                case CaptionGlyph.Close:
                {
                    float len = 12.2f * scale;
                    float halfL = len * 0.5f;
                    float halfT = stroke * 0.5f;
                    var cap = new Vector4(halfT);
                    const float cos45 = 0.70710677f;
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(-halfL, -halfT, len, stroke),
                        Radii = cap,
                        Color = fg,
                        Transform = Luno.Scene.Scene.Matrix(cos45, cos45, -cos45, cos45, cx, cy),
                        Opacity = opacity,
                    });
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(-halfL, -halfT, len, stroke),
                        Radii = cap,
                        Color = fg,
                        Transform = Luno.Scene.Scene.Matrix(cos45, -cos45, cos45, cos45, cx, cy),
                        Opacity = opacity,
                    });
                    break;
                }
            }
        }, volatilePaint: false);

        return btn;
    }
}
