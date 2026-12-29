// Paints a laid-out Element tree into a Luno.Scene.Scene in device pixels.

using System;
using System.Buffers;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

internal sealed class UiPainter(TextSystem textSystem, LayoutEngine layout)
{
    private readonly Scene.Scene _swapScene = new();
    private Scene.Scene? _prevScene;
    private ulong _lastFrame;
    private int _lastOpCount;
    private Theme? _lastTheme;
    private ulong _lastMaskAtlasGen;
    private ulong _lastColorAtlasGen;

    internal int CulledElements { get; private set; }
    internal int KeptSubtrees { get; private set; }
    internal int KeptOps { get; private set; }
    internal int PaintedElements { get; private set; }

    public void Paint(
        Scene.Scene scene,
        Element root,
        Element? overlayRoot,
        float viewportWidthDip,
        float viewportHeightDip,
        float scale,
        Color clearColor,
        InheritedText rootText,
        Theme? theme = null)
    {
        int widthPx = Math.Max(1, (int)MathF.Round(viewportWidthDip * scale));
        int heightPx = Math.Max(1, (int)MathF.Round(viewportHeightDip * scale));

        Scene.Scene? prev = _prevScene;
        if (ReferenceEquals(scene, prev))
        {
            // Single-Scene caller (e.g. headless test reusing one Scene): O(1) swap storage
            // so the previous frame's ops stay intact while we paint into scene.
            _swapScene.SwapStorage(scene);
            prev = _swapScene;
        }

        ulong maskGenBefore = textSystem.MaskAtlas.Generation();
        ulong colorGenBefore = textSystem.ColorAtlas.Generation();

        bool canKeep = prev is not null
            && prev.Frame != 0
            && prev.Frame == _lastFrame
            && prev.Ops.Count == _lastOpCount
            && prev.Width == widthPx
            && prev.Height == heightPx
            && MathF.Abs(prev.Scale - scale) < 1e-5f
            && prev.Clear == clearColor
            && ReferenceEquals(_lastTheme, theme)
            && maskGenBefore == _lastMaskAtlasGen
            && colorGenBefore == _lastColorAtlasGen;

        PaintPass(scene, canKeep ? prev : null, root, overlayRoot, widthPx, heightPx, scale, clearColor, rootText);

        // If a dirty text element caused a glyph atlas reset/repack mid-frame, any glyphs copied
        // from prev before the reset have stale UVs — cleanly redo once without Kept reuse.
        ulong maskGenAfter = textSystem.MaskAtlas.Generation();
        ulong colorGenAfter = textSystem.ColorAtlas.Generation();
        if (canKeep && (maskGenAfter != maskGenBefore || colorGenAfter != colorGenBefore))
        {
            PaintPass(scene, prev: null, root, overlayRoot, widthPx, heightPx, scale, clearColor, rootText);
            canKeep = false;
        }

        if (canKeep)
        {
            scene.KeepSame(prev);
        }

        _prevScene = scene;
        _lastFrame = scene.Frame;
        _lastOpCount = scene.Ops.Count;
        _lastTheme = theme;
        _lastMaskAtlasGen = textSystem.MaskAtlas.Generation();
        _lastColorAtlasGen = textSystem.ColorAtlas.Generation();
    }

    private void PaintPass(
        Scene.Scene scene,
        Scene.Scene? prev,
        Element root,
        Element? overlayRoot,
        int widthPx,
        int heightPx,
        float scale,
        Color clearColor,
        InheritedText rootText)
    {
        CulledElements = 0;
        KeptSubtrees = 0;
        KeptOps = 0;
        PaintedElements = 0;

        scene.Reset(widthPx, heightPx, clearColor);
        scene.Scale = scale;
        scene.Background = clearColor;

        ulong curFrame = Scene.Scene.NewFrame();
        scene.Frame = curFrame;
        ulong prevFrame = 0;
        if (prev is not null)
        {
            prevFrame = prev.Frame;
            scene.KeptFrom = prevFrame;
            // Inherit atlas references and text params so frames where all text subtrees
            // are reused still expose valid atlases to Differ and GPU/CPU renderers.
            if (prev.MaskAtlas is not null) scene.MaskAtlas = prev.MaskAtlas;
            if (prev.ColorAtlas is not null) scene.ColorAtlas = prev.ColorAtlas;
            scene.Text = prev.Text;
        }

        PaintElement(scene, prev, prevFrame, curFrame, root, scale, parentOpacity: 1f, offsetX: 0f, offsetY: 0f, rootText, clipDip: null, parentClipsFlow: false);
        if (overlayRoot is not null && overlayRoot.Children.Count > 0)
        {
            PaintElement(scene, prev, prevFrame, curFrame, overlayRoot, scale, parentOpacity: 1f, offsetX: 0f, offsetY: 0f, rootText, clipDip: null, parentClipsFlow: false);
        }
    }

    private bool PaintElement(
        Scene.Scene scene,
        Scene.Scene? prev,
        ulong prevFrame,
        ulong curFrame,
        Element el,
        float scale,
        float parentOpacity,
        float offsetX,
        float offsetY,
        InheritedText inherited,
        Rect? clipDip,
        bool parentClipsFlow)
    {
        bool hasClip = clipDip.HasValue;
        Rect clipVal = clipDip.GetValueOrDefault();

        if (prev is not null
            && (el.Dirty & (DirtyFlags.Paint | DirtyFlags.SubtreePaint)) == 0
            && el.PaintCacheFrame == prevFrame
            && !el.PaintCacheHasDynamic
            && !el.VolatileCustomPaint
            && !el.IsExiting
            && el.TransitionState is not { IsActive: true }
            && SameRect(el.PaintCacheLayoutRect, el.LayoutRect)
            && el.PaintCacheOpacity == parentOpacity
            && el.PaintCacheOffX == offsetX
            && el.PaintCacheOffY == offsetY
            && el.PaintCacheText == inherited
            && el.PaintCacheHasClip == hasClip
            && (!hasClip || SameRect(el.PaintCacheClipDip, clipVal))
            && el.PaintCacheClipsFlow == parentClipsFlow)
        {
            int dstStart = scene.Ops.Count;
            int opCount = el.PaintCacheOpCount;
            if (opCount > 0)
            {
                scene.CopyOps(prev, el.PaintCacheOpStart, opCount);
                KeptOps += opCount;
            }
            el.PaintCacheFrame = curFrame;
            el.PaintCacheOpStart = dstStart;
            KeptSubtrees++;
            return false;
        }

        int opStart = scene.Ops.Count;
        PaintedElements++;
        el.Dirty &= ~(DirtyFlags.Paint | DirtyFlags.SubtreePaint);
        if (!el.IsVisible)
        {
            FlushExitingDescendants(el);
            RecordPaintCache(el, curFrame, opStart, 0, el.VolatileCustomPaint, parentOpacity, offsetX, offsetY, inherited, hasClip, clipVal, parentClipsFlow);
            return el.VolatileCustomPaint;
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
                el.PaintCacheFrame = 0;
                el.CompleteExit();
                return true;
            }
        }
        else if (el.IsExiting)
        {
            el.PaintCacheFrame = 0;
            el.CompleteExit();
            return true;
        }

        bool hasDynamic = el.VolatileCustomPaint || el.IsExiting || el.TransitionState is { IsActive: true };

        float opacity = Math.Clamp(parentOpacity * visuals.Opacity, 0f, 1f);
        if (opacity <= 0.001f)
        {
            FlushExitingDescendants(el);
            RecordPaintCache(el, curFrame, opStart, 0, hasDynamic, parentOpacity, offsetX, offsetY, inherited, hasClip, clipVal, parentClipsFlow);
            return hasDynamic;
        }

        textProps = textProps with { Color = visuals.TextColor };

        Rect layoutRect = el.LayoutRect;
        bool hasArea = layoutRect.W > 0f && layoutRect.H > 0f;
        Overflow overflow = baseStyle.Overflow ?? Overflow.Visible;
        if (!hasArea && (el.Children.Count == 0 || overflow is Overflow.Hidden or Overflow.Scroll))
        {
            FlushExitingDescendants(el);
            RecordPaintCache(el, curFrame, opStart, 0, hasDynamic, parentOpacity, offsetX, offsetY, inherited, hasClip, clipVal, parentClipsFlow);
            return hasDynamic;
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

        BoxShadow? shadow = stateOverlay?.Shadow ?? focusOverlay?.Shadow ?? baseStyle.Shadow;

        // Viewport culling after state/transition visuals are resolved; only cull leaves or clipping containers
        // so Overflow.Visible parents never drop Absolute/shadowed children, and flush any exiting descendants.
        if (clipDip is { } clip && baseStyle.Position != PositionMode.Absolute && (el.Children.Count == 0 || overflow != Overflow.Visible))
        {
            float margin = 2f;
            if (shadow is { Inset: false } cullShadow)
            {
                margin += cullShadow.Blur * 3f + MathF.Max(MathF.Abs(cullShadow.OffsetX), MathF.Abs(cullShadow.OffsetY)) + MathF.Max(0f, cullShadow.Spread);
            }
            float left = dipRect.X - margin;
            float top = dipRect.Y - margin;
            float right = dipRect.X + dipRect.W + margin;
            float bottom = dipRect.Y + dipRect.H + margin;
            if (right <= clip.X || left >= clip.X + clip.W || bottom <= clip.Y || top >= clip.Y + clip.H)
            {
                FlushExitingDescendants(el);
                CulledElements++;
                RecordPaintCache(el, curFrame, opStart, 0, hasDynamic, parentOpacity, offsetX, offsetY, inherited, hasClip, clipVal, parentClipsFlow);
                return hasDynamic;
            }
        }

        var pxRect = new Rect(dipRect.X * scale, dipRect.Y * scale, dipRect.W * scale, dipRect.H * scale);
        CornerRadius radius = MathF.Abs(visuals.Radius - baseRadius.TopLeft) > 0.05f
            ? CornerRadius.All(visuals.Radius, baseRadius.Continuous)
            : baseRadius;
        Vector4 radiiPx = radius.ToVector4(scale);

        // 1. Box shadow (outer)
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
                        Element[] snapshot = ArrayPool<Element>.Shared.Rent(childCount);
                        try
                        {
                            for (int i = 0; i < childCount; i++) snapshot[i] = el.Children[i];
                            for (int i = 0; i < childCount; i++)
                            {
                                hasDynamic |= PaintElement(scene, prev, prevFrame, curFrame, snapshot[i], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                            }
                        }
                        finally
                        {
                            ArrayPool<Element>.Shared.Return(snapshot, clearArray: true);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < childCount; i++)
                        {
                            hasDynamic |= PaintElement(scene, prev, prevFrame, curFrame, el.Children[i], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                        }
                    }
                }
                else
                {
                    hasDynamic |= PaintOrderedChildren(scene, prev, prevFrame, curFrame, el.Children, anyExiting, scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                }
            }
        }

        if (hasArea && el.CustomPaintHandler is { } customPaint)
        {
            bool shifted = !SameRect(dipRect, layoutRect);
            if (shifted) el.LayoutRect = dipRect;
            try
            {
                customPaint(scene, el, scale, opacity);
            }
            finally
            {
                if (shifted) el.LayoutRect = layoutRect;
            }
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

        RecordPaintCache(el, curFrame, opStart, scene.Ops.Count - opStart, hasDynamic, parentOpacity, offsetX, offsetY, inherited, hasClip, clipVal, parentClipsFlow);
        return hasDynamic;
    }

    private static void FlushExitingDescendants(Element el)
    {
        int count = el.Children.Count;
        if (count == 0) return;
        for (int i = count - 1; i >= 0; i--)
        {
            Element child = el.Children[i];
            if (child.IsExiting)
            {
                child.PaintCacheFrame = 0;
                child.CompleteExit();
            }
            else if (child.Children.Count > 0)
            {
                FlushExitingDescendants(child);
            }
        }
    }

    private static void RecordPaintCache(
        Element el,
        ulong frame,
        int opStart,
        int opCount,
        bool hasDynamic,
        float parentOpacity,
        float offsetX,
        float offsetY,
        in InheritedText inherited,
        bool hasClip,
        in Rect clipVal,
        bool parentClipsFlow)
    {
        el.PaintCacheFrame = frame;
        el.PaintCacheOpStart = opStart;
        el.PaintCacheOpCount = opCount;
        el.PaintCacheHasDynamic = hasDynamic;
        el.PaintCacheLayoutRect = el.LayoutRect;
        el.PaintCacheOpacity = parentOpacity;
        el.PaintCacheOffX = offsetX;
        el.PaintCacheOffY = offsetY;
        el.PaintCacheText = inherited;
        el.PaintCacheHasClip = hasClip;
        el.PaintCacheClipDip = clipVal;
        el.PaintCacheClipsFlow = parentClipsFlow;
    }

    private static bool SameRect(in Rect a, in Rect b) =>
        a.X == b.X && a.Y == b.Y && a.W == b.W && a.H == b.H;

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

    private bool PaintOrderedChildren(
        Scene.Scene scene,
        Scene.Scene? prev,
        ulong prevFrame,
        ulong curFrame,
        System.Collections.Generic.IReadOnlyList<Element> children,
        bool anyExiting,
        float scale,
        float opacity,
        float totalOffX,
        float totalOffY,
        InheritedText textProps,
        Rect? childClipDip,
        bool childParentClipsFlow)
    {
        int n = children.Count;
        int[]? rentedOrder = n > 32 ? ArrayPool<int>.Shared.Rent(n) : null;
        Span<int> order = rentedOrder is not null ? rentedOrder.AsSpan(0, n) : stackalloc int[n];
        bool hasDynamic = false;
        try
        {
            FillSortedChildOrder(children, order);
            if (anyExiting)
            {
                Element[] snapshot = ArrayPool<Element>.Shared.Rent(n);
                try
                {
                    for (int i = 0; i < n; i++) snapshot[i] = children[order[i]];
                    for (int i = 0; i < n; i++)
                    {
                        hasDynamic |= PaintElement(scene, prev, prevFrame, curFrame, snapshot[i], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                    }
                }
                finally
                {
                    ArrayPool<Element>.Shared.Return(snapshot, clearArray: true);
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    hasDynamic |= PaintElement(scene, prev, prevFrame, curFrame, children[order[i]], scale, opacity, totalOffX, totalOffY, textProps, childClipDip, childParentClipsFlow);
                }
            }
            return hasDynamic;
        }
        finally
        {
            if (rentedOrder is not null) ArrayPool<int>.Shared.Return(rentedOrder);
        }
    }

    internal static bool HasCustomZIndex(System.Collections.Generic.IReadOnlyList<Element> children)
    {
        for (int i = 0; i < children.Count; i++)
        {
            if ((children[i].Style.ZIndex ?? 0) != 0) return true;
        }
        return false;
    }

    internal static void FillSortedChildOrder(System.Collections.Generic.IReadOnlyList<Element> children, Span<int> order)
    {
        int n = children.Count;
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
