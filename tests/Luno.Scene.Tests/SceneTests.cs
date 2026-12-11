// Ported from MyGo (MIT), internal/scene/scene_test.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class SceneTests
{
    /// <summary>TestPremul checks the color premultiplied by its alpha and its opacity.</summary>
    public static void TestPremul()
    {
        Vector4 p = new Color(255, 128, 0, 128).Premul(1);
        Vector4 want = new Vector4(0.50196f, 0.25196f, 0, 0.50196f);
        for (int i = 0; i < 4; i++)
        {
            if (Vec.At(p, i) < Vec.At(want, i) - 1e-4f || Vec.At(p, i) > Vec.At(want, i) + 1e-4f)
            {
                Assert.True(false, $"Premul channel {i} = {Vec.At(p, i)}, want {Vec.At(want, i)}");
            }
        }
        // Half opaque halves every channel, the alpha with them.
        p = new Color(255, 128, 0, 255).Premul(0.5f);
        want = new Vector4(0.5f, 0.25098f, 0, 0.5f);
        for (int i = 0; i < 4; i++)
        {
            if (Vec.At(p, i) < Vec.At(want, i) - 1e-4f || Vec.At(p, i) > Vec.At(want, i) + 1e-4f)
            {
                Assert.True(false, $"half Premul channel {i} = {Vec.At(p, i)}, want {Vec.At(want, i)}");
            }
        }
    }

    /// <summary>
    /// TestRectContains checks the rectangle a point is in: its right and
    /// bottom edges are not.
    /// </summary>
    public static void TestRectContains()
    {
        Rect r = new Rect(10, 10, 10, 10);
        (float x, float y, bool want)[] cases =
        [
            (10, 10, true),
            (19.9f, 19.9f, true),
            (20, 10, false),
            (10, 20, false),
            (9.9f, 10, false),
            (10, 9.9f, false),
        ];
        foreach ((float x, float y, bool want) in cases)
        {
            Assert.Equal(want, r.Contains(x, y), $"Contains({x}, {y})");
        }
    }

    /// <summary>TestHasStopsAndBorder checks the questions a paint and a border ask.</summary>
    public static void TestHasStopsAndBorder()
    {
        Assert.False(Paint.PaintSolid.HasStops(), "a solid paint takes no stops");
        Assert.True(Paint.PaintLinearStops.HasStops() && Paint.PaintRadialOklab.HasStops(), "a gradient paint takes stops");
        Assert.False(((Paint)((int)Paint.PaintRadialOklab + 1)).HasStops(), "a paint past the gradients takes no stops");
        Assert.False(HasBorder(Vector4.Zero), "no widths, no border");
        Assert.True(HasBorder(Uniform(2)), "a width everywhere is a border");
        Assert.True(HasBorder(new Vector4(0, 0, 0, 1)), "a width on one side is a border");
        Assert.False(HasBorder(new Vector4(-1, 0, 0, 0)), "a negative width is no border");
    }

    /// <summary>
    /// TestInnerRadii checks the radii of a border's inner edge: each corner's
    /// less the wider of its two sides, fitted to the inner rectangle.
    /// </summary>
    public static void TestInnerRadii()
    {
        (Rect inner, Vector4 radii) = InnerRadii(new Rect(0, 0, 100, 100),
            new Vector4(10, 20, 30, 40), new Vector4(5, 6, 7, 8));
        Assert.True(inner == new Rect(8, 5, 86, 88), $"inner = {inner}, want (8, 5, 86, 88)");
        // Top left loses the wider of top (5) and left (8); the others the
        // wider of theirs.
        Vector4 want = new Vector4(2, 14, 23, 32);
        for (int i = 0; i < 4; i++)
        {
            Assert.True(Vec.At(radii, i) == Vec.At(want, i), $"inner radius {i} = {Vec.At(radii, i)}, want {Vec.At(want, i)}");
        }

        // Radii too big for the inner rectangle are scaled down to fit: the
        // corners lose their sides' widths first, 60 to 52 and 54 here, then
        // the fit shrinks them.
        (_, radii) = InnerRadii(new Rect(0, 0, 100, 100),
            new Vector4(60, 60, 0, 0), new Vector4(5, 6, 7, 8));
        Assert.True(radii.X > 42.18f && radii.X < 42.20f && radii.Y > 43.80f && radii.Y < 43.82f &&
            radii.Z == 0 && radii.W == 0,
            $"fitted radii = {radii}, want (42.19, 43.81, 0, 0)");

        // Continuous corners keep their sign, negative.
        (_, radii) = InnerRadii(new Rect(0, 0, 100, 100),
            new Vector4(-10, 20, 30, 40), new Vector4(5, 6, 7, 8));
        want = new Vector4(-2, -14, -23, -32);
        for (int i = 0; i < 4; i++)
        {
            Assert.True(Vec.At(radii, i) == Vec.At(want, i), $"continuous inner radius {i} = {Vec.At(radii, i)}, want {Vec.At(want, i)}");
        }
    }

    /// <summary>
    /// TestCorners checks what the renderers take: fitted, and negative for
    /// continuous corners.
    /// </summary>
    public static void TestCorners()
    {
        Vector4 radii = Corners(new Rect(0, 0, 40, 40), new Vector4(100, 0, 0, 0), false);
        Assert.True(radii.X == 40, $"Corners of an oversized radius = {radii}, want (40, 0, 0, 0)");
        radii = Corners(new Rect(0, 0, 40, 40), new Vector4(4, 4, 4, 4), true);
        Assert.True(radii.X == -4 && radii.W == -4, $"continuous Corners = {radii}, want them negative");
    }
}
