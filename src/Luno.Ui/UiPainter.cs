// Paints a laid-out Element tree into a Luno.Scene.Scene in device pixels.

using System;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

internal sealed class UiPainter(TextSystem textSystem, LayoutEngine layout)
{
    public void Paint(
        Scene.Scene scene,
        Element root,
        float viewportWidthDip,
        float viewportHeightDip,
        float scale,
        Color clearColor,
        InheritedText rootText)
    {
        int widthPx = Math.Max(1, (int)MathF.Round(viewportWidthDip * scale));
        int heightPx = Math.Max(1, (int)MathF.Round(viewportHeightDip * scale));
        scene.Reset(widthPx, heightPx, clearColor);
        scene.Scale = scale;
        scene.Background = clearColor;

        PaintElement(scene, root, scale, parentOpacity: 1f, rootText);
    }

    private void PaintElement(Scene.Scene scene, Element el, float scale, float parentOpacity, InheritedText inherited)
    {
        el.Dirty &= ~(DirtyFlags.Paint | DirtyFlags.SubtreePaint);
        if (!el.IsVisible) return;

        Style baseStyle = el.Style;
        Style? focusOverlay = !el.IsDisabled && el.IsFocused ? el.FocusedStyle : null;
        Style? stateOverlay = el.IsDisabled
            ? el.DisabledStyle
            : el.IsPressed
                ? el.PressedStyle
                : el.IsHovered
                    ? el.HoverStyle
                    : null;

        float localOpacity = stateOverlay?.Opacity ?? focusOverlay?.Opacity ?? baseStyle.Opacity ?? (el.IsDisabled ? 0.52f : 1f);
        float opacity = Math.Clamp(parentOpacity * localOpacity, 0f, 1f);
        if (opacity <= 0.001f) return;

        InheritedText textProps = inherited.Resolve(baseStyle);
        if (focusOverlay is not null) textProps = textProps.Resolve(focusOverlay);
        if (stateOverlay is not null) textProps = textProps.Resolve(stateOverlay);

        Rect dipRect = el.LayoutRect;
        if (dipRect.W <= 0f || dipRect.H <= 0f) return;

        var pxRect = new Rect(dipRect.X * scale, dipRect.Y * scale, dipRect.W * scale, dipRect.H * scale);
        CornerRadius radius = stateOverlay?.Radius ?? focusOverlay?.Radius ?? baseStyle.Radius ?? CornerRadius.Zero;
        Vector4 radiiPx = radius.ToVector4(scale);

        // 1. Box shadow (outer)
        BoxShadow? shadow = stateOverlay?.Shadow ?? focusOverlay?.Shadow ?? baseStyle.Shadow;
        if (shadow is { Inset: false } sh && sh.Color.A > 0)
        {
            float spreadPx = sh.Spread * scale;
            var shadowRect = new Rect(
                pxRect.X + sh.OffsetX * scale - spreadPx,
                pxRect.Y + sh.OffsetY * scale - spreadPx,
                pxRect.W + spreadPx * 2f,
                pxRect.H + spreadPx * 2f);
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Shadow,
                Rect = shadowRect,
                Radii = radiiPx,
                Blur = sh.Blur * scale,
                Color = sh.Color,
                Cast = pxRect,
                CastRadii = radiiPx,
                Continuous = radius.Continuous,
                Opacity = opacity,
            });
        }

        // 2. Background fill and/or border
        Color bg = stateOverlay?.Background ?? focusOverlay?.Background ?? baseStyle.Background ?? default;
        GradientFill? grad = stateOverlay?.Gradient ?? focusOverlay?.Gradient ?? baseStyle.Gradient;
        float borderW = stateOverlay?.BorderWidth ?? focusOverlay?.BorderWidth ?? baseStyle.BorderWidth ?? 0f;
        Color borderColor = stateOverlay?.BorderColor ?? focusOverlay?.BorderColor ?? baseStyle.BorderColor ?? default;

        bool hasFill = grad.HasValue || bg.A > 0;
        bool hasBorder = borderW > 0f && borderColor.A > 0;

        if (hasFill || hasBorder)
        {
            var op = new Op
            {
                Kind = OpKind.Fill,
                Rect = pxRect,
                Radii = radiiPx,
                Continuous = radius.Continuous,
                Color = hasFill ? (grad?.Start ?? bg) : default,
                Border = hasBorder ? new Vector4(borderW * scale) : default,
                BorderColor = hasBorder ? borderColor : default,
                Opacity = opacity,
            };

            if (grad is { } g)
            {
                op.Paint = g.Oklab ? Luno.Scene.Paint.Oklab : Luno.Scene.Paint.Linear;
                op.Color = g.Start;
                op.Color2 = g.End;
                op.Gradient = ComputeLinearGradientEndpoints(pxRect, g.AngleDegrees);
            }

            scene.Ops.Add(op);
        }

        // 3. Inset shadow (inside box)
        if (shadow is { Inset: true } insetSh && insetSh.Color.A > 0)
        {
            float spreadPx = insetSh.Spread * scale;
            var holeRect = new Rect(
                pxRect.X + insetSh.OffsetX * scale + spreadPx,
                pxRect.Y + insetSh.OffsetY * scale + spreadPx,
                MathF.Max(0f, pxRect.W - spreadPx * 2f),
                MathF.Max(0f, pxRect.H - spreadPx * 2f));
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Shadow,
                Rect = holeRect,
                Radii = radiiPx,
                Blur = insetSh.Blur * scale,
                Color = insetSh.Color,
                Cast = pxRect,
                CastRadii = radiiPx,
                Inset = true,
                Continuous = radius.Continuous,
                Opacity = opacity,
            });
        }

        // 4. Optional clip
        Overflow overflow = baseStyle.Overflow ?? Overflow.Visible;
        bool clipped = overflow is Overflow.Hidden or Overflow.Scroll;
        if (clipped)
        {
            scene.Ops.Add(new Op
            {
                Kind = OpKind.PushClip,
                Rect = pxRect,
                Radii = radiiPx,
                Continuous = radius.Continuous,
            });
        }

        // 5. Text content, custom paint, or children
        if (el.Kind == ElementKind.Text && !string.IsNullOrEmpty(el.TextContent))
        {
            Edges pad = baseStyle.Padding ?? Edges.Zero;
            float bw = baseStyle.BorderWidth ?? 0f;
            float textX = dipRect.X + pad.Left + bw;
            float textY = dipRect.Y + pad.Top + bw;
            float innerW = MathF.Max(0f, dipRect.W - pad.Horizontal - bw * 2f);

            TextLayout tl = layout.EnsureTextLayout(el, textProps, baseStyle, innerW);
            Color c = textProps.Color;
            if (opacity < 0.999f)
            {
                c = new Color(c.R, c.G, c.B, (byte)Math.Clamp((int)MathF.Round(c.A * opacity), 0, 255));
            }
            textSystem.Paint(scene, tl, textX, textY, scale, c);
        }
        else
        {
            for (int i = 0; i < el.Children.Count; i++)
            {
                PaintElement(scene, el.Children[i], scale, opacity, textProps);
            }
        }

        el.CustomPaintHandler?.Invoke(scene, el, scale, opacity);

        // 6. Scrollbar thumb overlay for scrollable containers
        if (overflow == Overflow.Scroll)
        {
            Edges pad = baseStyle.Padding ?? Edges.Zero;
            float bw = baseStyle.BorderWidth ?? 0f;
            float viewH = MathF.Max(1f, dipRect.H - pad.Vertical - bw * 2f);
            if (el.ScrollContentHeight > viewH + 1f)
            {
                float ratio = Math.Clamp(viewH / el.ScrollContentHeight, 0.1f, 1f);
                float trackH = MathF.Max(12f, dipRect.H - 8f);
                float thumbH = MathF.Max(22f, trackH * ratio);
                float maxScroll = MathF.Max(1f, el.ScrollContentHeight - viewH);
                float progress = Math.Clamp(el.ScrollY / maxScroll, 0f, 1f);
                float thumbY = dipRect.Y + 4f + (trackH - thumbH) * progress;
                float thumbW = 5f;
                float thumbX = dipRect.X + dipRect.W - thumbW - 3f;
                scene.Ops.Add(new Op
                {
                    Kind = OpKind.Fill,
                    Rect = new Rect(thumbX * scale, thumbY * scale, thumbW * scale, thumbH * scale),
                    Radii = new Vector4(thumbW * 0.5f * scale),
                    Color = new Color(150, 165, 195, 110),
                    Opacity = opacity,
                });
            }
        }

        if (clipped)
        {
            scene.Ops.Add(new Op { Kind = OpKind.PopClip });
        }
    }

    private static Vector4 ComputeLinearGradientEndpoints(Rect r, float angleDeg)
    {
        float rad = angleDeg * (MathF.PI / 180f);
        float dx = MathF.Sin(rad);
        float dy = -MathF.Cos(rad);
        float cx = r.X + r.W * 0.5f;
        float cy = r.Y + r.H * 0.5f;
        float halfLen = MathF.Abs(r.W * 0.5f * dx) + MathF.Abs(r.H * 0.5f * dy);
        return new Vector4(
            cx - dx * halfLen,
            cy - dy * halfLen,
            cx + dx * halfLen,
            cy + dy * halfLen);
    }
}
