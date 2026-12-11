// Shared pixel-snapped selection highlight, IME composition underline, and caret
// painting helpers used by TextInput, TextArea, and SelectableText.

using System;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Text;

namespace Luno.Ui;

internal static class TextSelectionPaint
{
    public static void PaintSelection(
        Scene.Scene scene,
        Rect[] rects,
        float baseX,
        float baseY,
        float scale,
        Color color,
        float opacity)
    {
        if (rects.Length == 0 || scale <= 0f) return;

        Span<Rect> snapped = rects.Length <= 32 ? stackalloc Rect[rects.Length] : new Rect[rects.Length];
        for (int i = 0; i < rects.Length; i++)
        {
            Rect sr = rects[i];
            float x0 = MathF.Round((baseX + sr.X) * scale);
            float y0 = MathF.Round((baseY + sr.Y) * scale);
            float x1 = MathF.Round((baseX + sr.X + sr.W) * scale);
            float y1 = MathF.Round((baseY + sr.Y + sr.H) * scale);
            snapped[i] = new Rect(x0, y0, MathF.Max(1f, x1 - x0), MathF.Max(1f, y1 - y0));
        }

        for (int i = 0; i < snapped.Length; i++)
        {
            Rect r = snapped[i];
            float rad = MathF.Min(2f * scale, r.H * 0.2f);
            bool touchesAbove = i > 0 && TouchesVertically(snapped[i - 1], r);
            bool touchesBelow = i + 1 < snapped.Length && TouchesVertically(r, snapped[i + 1]);
            float topRad = touchesAbove ? 0f : rad;
            float botRad = touchesBelow ? 0f : rad;

            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = r,
                Radii = new Vector4(topRad, topRad, botRad, botRad),
                Color = color,
                Opacity = opacity,
            });
        }
    }

    public static void PaintComposition(
        Scene.Scene scene,
        Rect[] rects,
        float baseX,
        float baseY,
        float scale,
        Color accent,
        float opacity)
    {
        if (rects.Length == 0 || scale <= 0f) return;

        var tint = new Color(accent.R, accent.G, accent.B, 42);
        float thick = MathF.Max(1.5f, MathF.Round(1.5f * scale));
        foreach (Rect cr in rects)
        {
            float x0 = MathF.Round((baseX + cr.X) * scale);
            float y0 = MathF.Round((baseY + cr.Y) * scale);
            float x1 = MathF.Round((baseX + cr.X + cr.W) * scale);
            float y1 = MathF.Round((baseY + cr.Y + cr.H) * scale);
            float w = MathF.Max(1f, x1 - x0);
            float h = MathF.Max(1f, y1 - y0);

            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(x0, y0, w, h),
                Color = tint,
                Opacity = opacity,
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(x0, y1 - thick, w, thick),
                Color = accent,
                Opacity = opacity,
            });
        }
    }

    public static void PaintCaret(
        Scene.Scene scene,
        CaretInfo ci,
        float fallbackHeight,
        float baseX,
        float baseY,
        float scale,
        Color accent,
        float opacity)
    {
        if (scale <= 0f) return;

        float hDip = ci.Height > 0f ? ci.Height : fallbackHeight;
        float x0 = MathF.Round((baseX + ci.X) * scale);
        float y0 = MathF.Round((baseY + ci.Y) * scale);
        float y1 = MathF.Round((baseY + ci.Y + hDip) * scale);
        float w = MathF.Max(1.5f, MathF.Round(1.6f * scale));
        float h = MathF.Max(1f, y1 - y0);

        scene.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(x0, y0, w, h),
            Radii = new Vector4(0.75f * scale),
            Color = accent,
            Opacity = opacity,
        });
    }

    public static Color ApplyOpacity(Color c, float opacity) =>
        opacity >= 0.999f ? c : new Color(c.R, c.G, c.B, (byte)Math.Clamp((int)MathF.Round(c.A * opacity), 0, 255));

    private static bool TouchesVertically(Rect upper, Rect lower)
    {
        float gap = MathF.Abs((upper.Y + upper.H) - lower.Y);
        if (gap > 1.5f) return false;
        float overlapX = MathF.Min(upper.X + upper.W, lower.X + lower.W) - MathF.Max(upper.X, lower.X);
        return overlapX > 0f;
    }
}
