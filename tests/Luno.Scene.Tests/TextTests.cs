// Ported from MyGo (MIT), internal/scene/text_test.go.

using System.Numerics;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class TextTests
{
    /// <summary>
    /// TestGammaRatios checks Direct2D's ratios for its default gamma, 1.8, as
    /// Windows Terminal lists them, and that gammas round to a tenth.
    /// </summary>
    public static void TestGammaRatios()
    {
        Vector4 want = new Vector4(0.148054421f, -0.894594550f, 1.47590804f, -0.324668258f);
        Vector4 got = GammaRatios(1.8f);
        for (int i = 0; i < 4; i++)
        {
            Assert.Near(Vec.At(want, i), Vec.At(got, i), 1e-6f, $"GammaRatios(1.8) channel {i}");
        }
        Assert.True(GammaRatios(1.84f) == got, "GammaRatios(1.84) rounds elsewhere");
        Assert.True(GammaRatios(1) == Vector4.Zero, "GammaRatios(1) is not zero");
        Assert.True(GammaRatios(3) == GammaRatios(2.2f), "GammaRatios(3) differs from GammaRatios(2.2)");
    }

    /// <summary>
    /// TestTextCoverage checks that no correction leaves coverage as it is,
    /// that coverage stays between 0 and 1 and keeps its ends, and that the
    /// contrast is enhanced for dark text alone.
    /// </summary>
    public static void TestTextCoverage()
    {
        Vector4 g = GammaRatios(1.8f);
        Vector3 black = Vector3.Zero, white = Vector3.One;
        for (float a = 0; a <= 1; a += 1f / 16)
        {
            Assert.Equal(a, TextCoverage(a, black, 0, 0, Vector4.Zero), $"no correction turns {a} elsewhere");
            foreach (Vector3 c in new[] { black, white, new Vector3(0.5f, 0.2f, 0.9f) })
            {
                float v = TextCoverage(a, c, 1, 0, g);
                Assert.True(v >= 0 && v <= 1, $"coverage {a} of {c} corrected to {v}");
                Vector3 s = SubpixelCoverage(new Vector3(a, a, a), c, 0.5f, ThinBoost, g);
                Assert.True(s.X >= 0 && s.X <= 1, $"subpixel coverage {a} of {c} corrected to {s.X}");
            }
        }
        foreach (float a in new[] { 0f, 1f })
        {
            Assert.Equal(a, TextCoverage(a, black, 1, 0, g), $"coverage {a} of black corrected elsewhere");
        }
        Assert.True(TextCoverage(0.5f, black, 1, 0, g) > TextCoverage(0.5f, black, 0, 0, g),
            "the contrast of dark text is not enhanced");
        // Light text takes no contrast, and its gamma correction thickens it.
        Assert.True(TextCoverage(0.5f, white, 1, 0, g) == TextCoverage(0.5f, white, 0, 0, g) &&
            TextCoverage(0.5f, white, 0, 0, g) > 0.5f, "light text");
        // Thin glyphs take their boost whatever their color.
        Assert.True(TextCoverage(0.5f, white, 1, ThinBoost, g) > TextCoverage(0.5f, white, 1, 0, g),
            "light thin text takes no boost");
    }
}
