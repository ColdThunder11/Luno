using System;
using Luno.Core;

namespace Luno.Scene;

/// <summary>
/// Zero-allocation helpers for clamping, normalizing to pairwise-disjoint rectangles,
/// and deciding when a set of damage rectangles should fall back to a full-frame redraw.
/// </summary>
public static class DamageRects
{
    public const int MaxNormalized = 16;

    /// <summary>
    /// Clamps <paramref name="input"/> to <c>[0, width) x [0, height)</c>, removes empty rectangles,
    /// and merges any overlapping pairs so the resulting rectangles in <paramref name="output"/>
    /// are strictly pairwise disjoint (preventing double-blending on translucent primitives).
    /// Sets <paramref name="coversFullFrame"/> when the normalized damage covers the entire frame.
    /// </summary>
    public static int NormalizeDisjoint(
        ReadOnlySpan<IntRect> input,
        int width,
        int height,
        Span<IntRect> output,
        out bool coversFullFrame)
    {
        coversFullFrame = false;
        if (input.IsEmpty || width <= 0 || height <= 0 || output.IsEmpty)
            return 0;

        var full = new IntRect(new IntPoint(0, 0), new IntPoint(width, height));
        int count = 0;
        for (int i = 0; i < input.Length; i++)
        {
            IntRect clamped = input[i].Intersect(full);
            if (clamped.Empty()) continue;

            if (clamped == full)
            {
                output[0] = full;
                coversFullFrame = true;
                return 1;
            }

            if (count < output.Length)
            {
                output[count++] = clamped;
            }
            else
            {
                output[count - 1] = output[count - 1].Union(clamped);
            }
        }

        if (count <= 1)
        {
            coversFullFrame = count == 1 && output[0] == full;
            return count;
        }

        // Iteratively merge any overlapping pair until all rectangles are strictly disjoint.
        bool mergedAny;
        do
        {
            mergedAny = false;
            for (int i = 0; i < count; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    if (Overlaps(output[i], output[j]))
                    {
                        output[i] = output[i].Union(output[j]);
                        output[j] = output[count - 1];
                        count--;
                        mergedAny = true;
                        break;
                    }
                }
                if (mergedAny) break;
            }
        }
        while (mergedAny && count > 1);

        coversFullFrame = count == 1 && output[0] == full;
        return count;
    }

    /// <summary>
    /// Returns true when the total area of disjoint <paramref name="disjointRects"/> meets or exceeds
    /// <paramref name="thresholdPercent"/> of the full <paramref name="width"/>x<paramref name="height"/> surface,
    /// making a single full-frame pass cheaper than multi-rect partial redraw.
    /// </summary>
    public static bool ExceedsAreaThreshold(ReadOnlySpan<IntRect> disjointRects, int width, int height, int thresholdPercent = 65)
    {
        if (width <= 0 || height <= 0 || disjointRects.IsEmpty) return false;
        long fullArea = (long)width * height;
        long damageArea = 0;
        for (int i = 0; i < disjointRects.Length; i++)
        {
            IntRect r = disjointRects[i];
            if (!r.Empty())
            {
                damageArea += (long)(r.Max.X - r.Min.X) * (r.Max.Y - r.Min.Y);
            }
        }
        return damageArea * 100L >= fullArea * thresholdPercent;
    }

    private static bool Overlaps(IntRect a, IntRect b) =>
        a.Min.X < b.Max.X && b.Min.X < a.Max.X && a.Min.Y < b.Max.Y && b.Min.Y < a.Max.Y;
}
