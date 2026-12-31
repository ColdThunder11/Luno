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

        bool isMac = OperatingSystem.IsMacOS();

        Element leftSlot = Row().Gap(8f).Padding(0f, 12f).AlignSelf(Align.Stretch).AlignItems(Align.Center).NoShrink();
        if (isMac)
        {
            bool hasAnyMacButton = (showClose && onClose is not null)
                || (showMinimize && onMinimize is not null)
                || (showMaximize && onToggleMaximize is not null);
            if (hasAnyMacButton)
            {
                Signal<bool> groupHovered = State(false);
                Element trafficLights = Row()
                    .Gap(6f)
                    .AlignItems(Align.Center)
                    .AlignSelf(Align.Stretch)
                    .NoShrink()
                    .OnPointerDown(e => e.Handled = true)
                    .OnPointerEnter(() => groupHovered.Set(true))
                    .OnPointerLeave(() => groupHovered.Set(false));

                if (showClose && onClose is not null)
                {
                    trafficLights.Add(MacTrafficLightButton(CaptionGlyph.Close, "关闭", onClose, isMaximized, isActive, groupHovered));
                }
                if (showMinimize && onMinimize is not null)
                {
                    trafficLights.Add(MacTrafficLightButton(CaptionGlyph.Minimize, "最小化", onMinimize, isMaximized, isActive, groupHovered));
                }
                if (showMaximize && onToggleMaximize is not null)
                {
                    trafficLights.Add(MacTrafficLightButton(CaptionGlyph.Maximize, "缩放", onToggleMaximize, isMaximized, isActive, groupHovered));
                }
                leftSlot.Add(trafficLights);
            }
        }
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

        Element rightSlot = Row().Gap(0f).AlignSelf(Align.Stretch).AlignItems(Align.Center).NoShrink();
        if (trailing is not null)
        {
            rightSlot.Add(Row(trailing).Gap(6f).Padding(0f, isMac ? 10f : 8f).AlignSelf(Align.Stretch).AlignItems(Align.Center).NoShrink());
        }

        if (!isMac)
        {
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
               el.Background(t.WindowBackground);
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

    private static Element MacTrafficLightButton(
        CaptionGlyph glyph,
        string tooltip,
        Action onClick,
        IReader<bool>? isMaximized,
        IReader<bool>? isActive,
        Signal<bool> groupHovered)
    {
        (Color normal, Color pressed, Color iconColor) = glyph switch
        {
            CaptionGlyph.Close => (new Color(255, 95, 87, 255), new Color(224, 68, 62, 255), new Color(77, 0, 0, 220)),
            CaptionGlyph.Minimize => (new Color(254, 188, 46, 255), new Color(216, 158, 36, 255), new Color(153, 87, 0, 220)),
            _ => (new Color(40, 200, 64, 255), new Color(26, 171, 41, 255), new Color(0, 101, 0, 220)),
        };

        Element btn = new Element(ElementKind.Box)
            .Size(14f, 20f)
            .NoShrink()
            .Cursor(Cursor.Pointer)
            .AccessibleRole(AccessibilityRole.Button, leaf: true)
            .AccessibleName(tooltip)
            .OnPointerDown(e => e.Handled = true)
            .OnClick(onClick);

        btn.ThemeStyle((el, t) =>
        {
            _ = t;
            _ = isMaximized?.Get();
            _ = isActive?.Get();
            _ = groupHovered.Get();
            el.MarkPaintDirty();
        });

        btn.OnCustomPaint((scene, node, scale, opacity) =>
        {
            Rect r = node.LayoutRect;
            if (r.W <= 0f || r.H <= 0f) return;

            Theme th = node.Tree?.Theme.Peek() ?? Theme.Dark;
            bool active = isActive?.Peek() ?? true;
            bool hovered = groupHovered.Peek() || node.IsHovered;
            bool showColor = active || hovered;

            float d = 12f * scale;
            float cx = (r.X + r.W * 0.5f) * scale;
            float cy = (r.Y + r.H * 0.5f) * scale;
            float radius = d * 0.5f;

            Color fill = !showColor
                ? (th.IsDark ? new Color(255, 255, 255, 38) : new Color(0, 0, 0, 32))
                : (node.IsPressed ? pressed : normal);
            Color borderColor = showColor
                ? new Color(0, 0, 0, 38)
                : (th.IsDark ? new Color(255, 255, 255, 24) : new Color(0, 0, 0, 24));

            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(cx - radius, cy - radius, d, d),
                Radii = new Vector4(radius),
                Color = fill,
                Border = new Vector4(MathF.Max(0.75f, 0.5f * scale)),
                BorderColor = borderColor,
                Opacity = opacity,
            });

            if (!hovered) return;

            float stroke = MathF.Max(1.1f, 1.25f * scale);
            float halfT = stroke * 0.5f;
            var cap = new Vector4(halfT);

            switch (glyph)
            {
                case CaptionGlyph.Close:
                {
                    float len = 6.6f * scale;
                    float halfL = len * 0.5f;
                    const float cos45 = 0.70710677f;
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(-halfL, -halfT, len, stroke),
                        Radii = cap,
                        Color = iconColor,
                        Transform = Luno.Scene.Scene.Matrix(cos45, cos45, -cos45, cos45, cx, cy),
                        Opacity = opacity,
                    });
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(-halfL, -halfT, len, stroke),
                        Radii = cap,
                        Color = iconColor,
                        Transform = Luno.Scene.Scene.Matrix(cos45, -cos45, cos45, cos45, cx, cy),
                        Opacity = opacity,
                    });
                    break;
                }
                case CaptionGlyph.Minimize:
                {
                    float len = 6.8f * scale;
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(cx - len * 0.5f, cy - halfT, len, stroke),
                        Radii = cap,
                        Color = iconColor,
                        Opacity = opacity,
                    });
                    break;
                }
                case CaptionGlyph.Maximize:
                {
                    float len = 6.6f * scale;
                    // Crisp macOS '+' / zoom glyph
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(cx - len * 0.5f, cy - halfT, len, stroke),
                        Radii = cap,
                        Color = iconColor,
                        Opacity = opacity,
                    });
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill,
                        Rect = new Rect(cx - halfT, cy - len * 0.5f, stroke, len),
                        Radii = cap,
                        Color = iconColor,
                        Opacity = opacity,
                    });
                    break;
                }
            }
        }, volatilePaint: false);

        return btn;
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
