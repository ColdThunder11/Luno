// Ported from MyGo (MIT), internal/scene/oklab_test.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class OklabTests
{
    /// <summary>
    /// TestOklab checks the color space the gradients mix in, at the colors of
    /// Ottosson's table.
    /// </summary>
    public static void TestOklab()
    {
        (Color c, float l, float a, float b, float loose, string what)[] cases =
        [
            (new Color(255, 255, 255, 255), 1, 0, 0, 1e-5f, "white"),
            (new Color(0, 0, 0, 255), 0, 0, 0, 1e-5f, "black"),
            (new Color(255, 0, 0, 255), 0.62796f, 0.22486f, 0.12585f, 2e-4f, "red"),
        ];
        foreach (var tc in cases)
        {
            Vector3 o = Oklab(tc.c);
            Assert.True(Vec.At(o, 0) >= tc.l - tc.loose && Vec.At(o, 0) <= tc.l + tc.loose &&
                Vec.At(o, 1) >= tc.a - tc.loose && Vec.At(o, 1) <= tc.a + tc.loose &&
                Vec.At(o, 2) >= tc.b - tc.loose && Vec.At(o, 2) <= tc.b + tc.loose,
                $"Oklab({tc.what}) = {o}, want ({tc.l}, {tc.a}, {tc.b})");
        }
        // A gray is on the gray axis: no a or b to speak of.
        Vector3 gray = Oklab(new Color(128, 128, 128, 255));
        Assert.True(gray.Y <= 0.002f && gray.Z <= 0.002f, $"Oklab(gray) = {gray}, want a and b of nothing");
        Assert.True(gray.X > 0.59f && gray.X < 0.61f, $"Oklab(gray) lightness = {gray.X}, want about 0.6");
    }

    /// <summary>TestToLinear checks the two legs of sRGB's encoding.</summary>
    public static void TestToLinear()
    {
        Assert.Equal(0f, ToLinear(0), "toLinear(0)");
        Assert.Equal(1f, ToLinear(1), "toLinear(1)");
        // Below the knee the encoding is a line, above it a power.
        float v = ToLinear(0.04045f);
        Assert.True(v > 0.00313f && v < 0.00314f, $"toLinear(0.04045) = {v}");
        v = ToLinear(0.5f);
        Assert.True(v > 0.2138f && v < 0.2143f, $"toLinear(0.5) = {v}");
    }
}
