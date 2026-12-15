// Paints a laid-out Element tree into a Luno.Scene.Scene in device pixels.

using System;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

internal sealed class UiPainter(TextSystem textSystem, LayoutEngine layout)
{
    internal int CulledElements { get; private set; }

    public void Paint(
        Scene.Scene scene,
        Element root,
        Element? overlayRoot,
        float viewportWidthDip,
        float viewportHeightDip,
        float scale,
        Color clearColor,
        InheritedText rootText)
    {
        CulledElements = 0;
        int widthPx = Math.Max(1, (int)MathF.Round(viewportWidthDip * scale));
        int heightPx = Math.Max(1, (int)MathF.Round(viewportHeightDip * scale));
        scene.Reset(widthPx, heightPx, clearColor);
        scene.Scale = scale;
        scene.Background = clearColor;

        PaintElement(scene, root, scale, parentOpacity: 1f, offsetX: 0f, offsetY: 0f, rootText, clipDip: null, parentClipsFlow: false);
        if (overlayRoot is not null && overlayRoot.Children.Count > 0)
        {
            PaintElement(scene, overlayRoot, scale, parentOpacity: 1f, offsetX: 0f, offsetY: 0f, rootText, clipDip: null, parentClipsFlow: false);
        }
    }

    private void PaintElement(Scene.Scene scene, Element el, float scale, float parentOpacity, float offsetX, float offsetY, InheritedText inherited, Rect? clipDip, bool parentClipsFlow)
    {
        el.Dirty &= ~(DirtyFlags.Paint | DirtyFlags.SubtreePaint);
        if (!el.IsVisible) return;

        // Early viewport culling for elements completely outside an enclosing clip/scroll container.
        if (clipDip is { } clip && !el.IsExiting && el.TransitionState is null && el.Style.Position != PositionMode.Absolute)
        {
            bool canCull = el.Children.Count == 0
                || (el.Style.Overflow ?? Overflow.Visible) != Overflow.Visible
                || parentClipsFlow;
            if (canCull && (el.Style.TranslateX ?? 0f) == 0f && (el.Style.TranslateY ?? 0f) == 0f && (el.Style.Scale ?? 1f) == 1f)
            {
                Rect r = el.LayoutRect;
                float margin = 2f;
                if (el.Style.Shadow is { Inset: false } cullShadow)
                {
                    margin += cullShadow.Blur * 3f + MathF.Max(MathF.Abs(cullShadow.OffsetX), MathF.Abs(cullShadow.OffsetY)) + MathF.Max(0f, cullShadow.Spread);
                }
                float left = r.X + offsetX - margin;
                float top = r.Y + offsetY - margin;
                float right = r.X + offsetX + r.W + margin;
                float bottom = r.Y + offsetY + r.H + margin;
                if (right <= clip.X || left >= clip.X + clip.W || bottom <= clip.Y || top >= clip.Y + clip.H)
                {
                    CulledElements++;
                    return;
                }
            }
        }

        Style baseStyle = el.Style;
        Style? focusOverlay = !el.IsDisabled && !el.IsExiting && el.IsFocused ? el.FocusedStyle : null;
        Style? stateOverlay = el.IsExiting
            ? el.ExitStyle
            : el.IsDisabled
                ? el.DisabledStyle
                : el.IsPressed
                    ? el.PressedStyle
                    : el.IsHovered
                        ? el.HoverStyle
                        : null;

        float targetOpacity = stateOverlay?.Opacity ?? focusOverlay?.Opacity ?? baseStyle.Opacity ?? (el.IsDisabled ? 0.52f : 1f);
        InheritedText textProps = inherited.Resolve(baseStyle);
        if (focusOverlay is not null) textProps = textProps.Resolve(focusOverlay);
        if (stateOverlay is not null) textProps = textProps.Resolve(stateOverlay);

        Color targetBg = stateOverlay?.Background ?? focusOverlay?.Background ?? baseStyle.Background ?? default;
        Color targetBorderColor = stateOverlay?.BorderColor ?? focusOverlay?.BorderColor ?? baseStyle.BorderColor ?? default;
        CornerRadius baseRadius = stateOverlay?.Radius ?? focusOverlay?.Radius ?? baseStyle.Radius ?? CornerRadius.Zero;
        float targetTx = stateOverlay?.TranslateX ?? focusOverlay?.TranslateX ?? baseStyle.TranslateX ?? 0f;
        float targetTy = stateOverlay?.TranslateY ?? focusOverlay?.TranslateY ?? baseStyle.TranslateY ?? 0f;
        float targetScale = stateOverlay?.Scale ?? focusOverlay?.Scale ?? baseStyle.Scale ?? 1f;

        var visuals = new ResolvedVisuals
        {
            Background = targetBg,
            BorderColor = targetBorderColor,
            TextColor = textProps.Color,
            Opacity = targetOpacity,
            Radius = baseRadius.TopLeft,
            TranslateX = targetTx,
            TranslateY = targetTy,
            Scale = targetScale,
        };

        if (baseStyle.Transition is { } transition)
        {
            ResolvedVisuals? enter = null;
            if (el.TransitionState is null && el.EnterStyle is { } es)
            {
                enter = new ResolvedVisuals
                {
                    Background = es.Background ?? visuals.Background,
                    BorderColor = es.BorderColor ?? visuals.BorderColor,
                    TextColor = es.TextColor ?? visuals.TextColor,
                    Opacity = es.Opacity ?? visuals.Opacity,
                    Radius = es.Radius?.TopLeft ?? visuals.Radius,
                    TranslateX = es.TranslateX ?? visuals.TranslateX,
                    TranslateY = es.TranslateY ?? visuals.TranslateY,
                    Scale = es.Scale ?? visuals.Scale,
                };
            }
            el.TransitionState ??= new ElementTransitionState(el);
            visuals = el.TransitionState.Resolve(in visuals, in transition, enter, el.Tree);
            if (el.IsExiting && !el.TransitionState.IsActive)
            {
                el.CompleteExit();
                return;
            }
        }
        else if (el.IsExiting)
        {
            el.CompleteExit();
            return;
        }

        float opacity = Math.Clamp(parentOpacity * visuals.Opacity, 0f, 1f);
        if (opacity <= 0.001f) return;

        textProps = textProps with { Color = visuals.TextColor };

        Rect layoutRect = el.LayoutRect;
        bool hasArea = layoutRect.W > 0f && layoutRect.H > 0f;
        Overflow overflow = baseStyle.Overflow ?? Overflow.Visible;
        if (!hasArea && (el.Children.Count == 0 || overflow is Overflow.Hidden or Overflow.Scroll))
        {
            return;
        }

        float totalOffX = offsetX + visuals.TranslateX;
        float totalOffY = offsetY + visuals.TranslateY;
        var dipRect = new Rect(layoutRect.X + totalOffX, layoutRect.Y + totalOffY, layoutRect.W, layoutRect.H);
        if (hasArea && MathF.Abs(visuals.Scale - 1f) > 1e-4f)
        {
            float scaledW = dipRect.W * visuals.Scale;
            float scaledH = dipRect.H * visuals.Scale;
            dipRect = new Rect(
                dipRect.X + (dipRect.W - scaledW) * 0.5f,
                dipRect.Y + (dipRect.H - scaledH) * 0.5f,
                scaledW,
                scaledH);
        }

        var pxRect = new Rect(dipRect.X * scale, dipRect.Y * scale, dipRect.W * scale, dipRect.H * scale);
        CornerRadius radius = MathF.Abs(visuals.Radius - baseRadius.TopLeft) > 0.05f
            ? CornerRadius.All(visuals.Radius, baseRadius.Continuous)
            : baseRadius;
        Vector4 radiiPx = radius.ToVector4(scale);

        // 1. Box shadow (outer)
        BoxShadow? shadow = stateOverlay?.Shadow ?? focusOverlay?.Shadow ?? baseStyle.Shadow;
        if (hasArea && shadow is { Inset: false } sh && sh.Color.A > 0)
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

        // 1b. Backdrop blur effect (M7 frosted glass)
        float backdropBlur = stateOverlay?.BackdropBlur ?? focusOverlay?.BackdropBlur ?? baseStyle.BackdropBlur ?? 0f;
        if (hasArea && backdropBlur > 0.1f)
        {
            int effectIdx = scene.Effects.Count;
            scene.Effects.Add(new EffectOp
            {
                Effect = Effect.BackdropBlur,
                Blur = backdropBlur * scale,
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Effect,
                Rect = pxRect,
                Radii = radiiPx,
                Continuous = radius.Continuous,
                Start = effectIdx,
                Opacity = opacity,
            });
        }

        // 2. Background fill and/or border
        Color bg = visuals.Background;
        GradientFill? grad = stateOverlay?.Gradient ?? focusOverlay?.Gradient ?? baseStyle.Gradient;
        float borderW = stateOverlay?.BorderWidth ?? focusOverlay?.BorderWidth ?? baseStyle.BorderWidth ?? 0f;
        Color borderColor = visuals.BorderColor;

        bool hasFill = grad.HasValue || bg.A > 0;
        bool hasBorder = borderW > 0f && borderColor.A > 0;

        if (hasArea && (hasFill || hasBorder))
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
        if (hasArea && shadow is { Inset: true } insetSh && insetSh.Color.A > 0)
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
        bool clipped = hasArea && overflow is Overflow.Hidden or Overflow.Scroll;
        Rect? childClipDip = clipDip;
        bool childParentClipsFlow = overflow == Overflow.Scroll;
        if (clipped)
        {
            scene.Ops.Add(new Op
            {
                Kind = OpKind.PushClip,
                Rect = pxRect,
                Radii = radiiPx,
                Continuous = radius.Continuous,
            });
            childClipDip = clipDip is { } prevClip ? IntersectRect(prevClip, dipRect) : dipRect;
        }

        // 5. Text content, custom paint, or children
        if (hasArea && el.Kind == ElementKind.Text && !string.IsNullOrEmpty(el.TextContent))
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
            if (stateOverlay?.Strikethrough ?? focusOverlay?.Strikethrough ?? baseStyle.Strikethrough ?? false)
            {
                float thickness = MathF.Max(1, MathF.Round(textProps.Size * scale / 16));
                foreach (var line in tl.Lines)
                {
                    if (line.Width <= 0) continue;
                    float y = (textY + line.SelectionTop + line.SelectionHeight * 0.5f) * scale;
                    scene.Ops.Add(new Op
                    {
                        Kind = OpKind.Fill, Color = c, Opacity = 1,
                        Rect = new Rect((textX + line.OffsetX) * scale, MathF.Round(y - thickness / 2), line.Width * scale, thickness)
                    });
                }
            }
        }
        else
        {
            int childCount = el.Children.Count;
            if (childCount > 0)
            {
                bool anyExiting = false;
                for (int i = 0; i < childCount; i++)
                {
                    if (el.Children[i].IsExiting)
                    {
                        anyExiting = true;
                        break;
                    }
                }

                if (!HasCustomZIndex(el.Children))
                {
                    if (anyExiting)
                    {
                        Element[] snapshot = new Element[childCount];
                        for (int i = 0; i < childCount; i++) snapshot[i] = el.Children[i];
                        for (int i = 0; i < snapshot.Length; i++)
                        {
                            PaintElement(scene, snapshot[i], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < childCount; i++)
                        {
                            PaintElement(scene, el.Children[i], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                        }
                    }
                }
                else
                {
                    int[] order = SortedChildOrder(el.Children);
                    if (anyExiting)
                    {
                        Element[] snapshot = new Element[order.Length];
                        for (int i = 0; i < order.Length; i++) snapshot[i] = el.Children[order[i]];
                        for (int i = 0; i < snapshot.Length; i++)
                        {
                            PaintElement(scene, snapshot[i], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < order.Length; i++)
                        {
                            PaintElement(scene, el.Children[order[i]], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                        }
                    }
                }
            }
        }

        if (hasArea)
        {
            el.CustomPaintHandler?.Invoke(scene, el, scale, opacity);
        }

        // 6. Vertical scrollbar overlay (ScrollView, VirtualList, TextArea)
        if (hasArea && el.TryGetVerticalScrollbar(out _, out Rect thumb, out float trackTop, out _, out _, out _))
        {
            float tx = dipRect.X - layoutRect.X;
            float ty = dipRect.Y - layoutRect.Y;
            bool active = el.IsScrollbarHovered || el.IsScrollbarDragging;
            if (active)
            {
                float trackW = thumb.W + 2f;
                float trackX = (thumb.X + tx - 1f) * scale;
                float trackY = (trackTop + ty) * scale;
                float trackH = MathF.Max(12f, dipRect.H - 8f) * scale;
                scene.Ops.Add(new Op
                {
                    Kind = OpKind.Fill,
                    Rect = new Rect(trackX, trackY, trackW * scale, trackH),
                    Radii = new Vector4(trackW * 0.5f * scale),
                    Color = new Color(140, 155, 185, 38),
                    Opacity = opacity,
                });
            }

            Color thumbColor = el.IsScrollbarDragging
                ? new Color(120, 165, 255, 225)
                : el.IsScrollbarHovered
                    ? new Color(165, 185, 220, 185)
                    : new Color(150, 165, 195, 120);

            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect((thumb.X + tx) * scale, (thumb.Y + ty) * scale, thumb.W * scale, thumb.H * scale),
                Radii = new Vector4(thumb.W * 0.5f * scale),
                Color = thumbColor,
                Opacity = opacity,
            });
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

    internal static bool HasCustomZIndex(System.Collections.Generic.IReadOnlyList<Element> children)
    {
        for (int i = 0; i < children.Count; i++)
        {
            if ((children[i].Style.ZIndex ?? 0) != 0) return true;
        }
        return false;
    }

    internal static int[] SortedChildOrder(System.Collections.Generic.IReadOnlyList<Element> children)
    {
        int n = children.Count;
        int[] order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        // Stable insertion sort by ZIndex (preserving tree order on equal ZIndex).
        for (int i = 1; i < n; i++)
        {
            int idx = order[i];
            int z = children[idx].Style.ZIndex ?? 0;
            int j = i - 1;
            while (j >= 0 && (children[order[j]].Style.ZIndex ?? 0) > z)
            {
                order[j + 1] = order[j];
                j--;
            }
            order[j + 1] = idx;
        }
        return order;
    }

    private static Rect IntersectRect(in Rect a, in Rect b)
    {
        float x0 = MathF.Max(a.X, b.X);
        float y0 = MathF.Max(a.Y, b.Y);
        float x1 = MathF.Min(a.X + a.W, b.X + b.W);
        float y1 = MathF.Min(a.Y + a.H, b.Y + b.H);
        return new Rect(x0, y0, MathF.Max(0f, x1 - x0), MathF.Max(0f, y1 - y0));
    }
}
