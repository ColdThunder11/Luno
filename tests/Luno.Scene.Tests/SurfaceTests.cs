// Ported from MyGo (MIT), internal/scene/surface_test.go.

using System.Collections.Generic;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Surface;

namespace Luno.Scene.Tests;

internal static class SurfaceTests
{
    /// <summary>
    /// TestYUVToRGB checks the conversion a frame's samples take, at the
    /// extremes each standard and range puts its black and its white at.
    /// </summary>
    public static void TestYUVToRGB()
    {
        // The limited range keeps a luma of 16 for black and 235 for white,
        // and the chroma's mid 128 for no color.
        (float r, float g, float b) = YUVMatrix.BT601.YUVToRGB(16f / 255, 128f / 255, 128f / 255);
        Assert.True(r == 0 && g == 0 && b == 0, $"BT601 black = ({r}, {g}, {b})");
        (r, g, b) = YUVMatrix.BT601.YUVToRGB(235f / 255, 128f / 255, 128f / 255);
        Assert.True(r == 1 && g == 1 && b == 1, $"BT601 white = ({r}, {g}, {b})");
        // The full range puts them at 0 and 1.
        (r, g, b) = (YUVMatrix.BT601 + YUVMatrix.FullRange).YUVToRGB(0, 128f / 255, 128f / 255);
        Assert.True(r == 0 && g == 0 && b == 0, $"full-range black = ({r}, {g}, {b})");
        (r, g, b) = (YUVMatrix.BT601 + YUVMatrix.FullRange).YUVToRGB(1, 128f / 255, 128f / 255);
        Assert.True(r == 1 && g == 1 && b == 1, $"full-range white = ({r}, {g}, {b})");

        // Full chroma pulls red out to the clamp.
        (r, g, b) = (YUVMatrix.BT601 + YUVMatrix.FullRange).YUVToRGB(0.5f, 128f / 255, 1);
        Assert.True(r == 1, $"full chroma red = {r}, want the clamp");
        Assert.True(b > 0.49f && b < 0.51f, $"full chroma blue = {b}, want about 0.5");
        Assert.True(g > 0.13f && g < 0.16f, $"full chroma green = {g}, want about 0.14");

        // A gray holds no color in every standard, and a matrix past the
        // standards is BT709.
        YUVMatrix[] matrices = [YUVMatrix.BT601 + YUVMatrix.FullRange, YUVMatrix.BT709 + YUVMatrix.FullRange, YUVMatrix.BT2020 + YUVMatrix.FullRange, new YUVMatrix(4)];
        foreach (YUVMatrix m in matrices)
        {
            (r, g, b) = m.YUVToRGB(0.5f, 128f / 255, 128f / 255);
            Assert.True(r > 0.499f && r < 0.501f && g == r && b == r, $"gray of {m} = ({r}, {g}, {b}), want half gray");
        }
        // BT709 draws red more than BT601 does of the same samples: its
        // red weight is smaller, so the chroma counts for more.
        (float r601, _, _) = (YUVMatrix.BT601 + YUVMatrix.FullRange).YUVToRGB(0.5f, 128f / 255, 200f / 255);
        (float r709, _, _) = (YUVMatrix.BT709 + YUVMatrix.FullRange).YUVToRGB(0.5f, 128f / 255, 200f / 255);
        Assert.True(r709 > r601, $"BT709 red {r709} is not more than BT601's {r601}");
    }

    /// <summary>
    /// TestSurfaceRGBA checks what a frame's planes become in memory: BGRA is
    /// swizzled, NV12's chroma is bilinear between the samples around it.
    /// </summary>
    public static void TestSurfaceRGBA()
    {
        // No planes, no pixels; and no pixels for no picture.
        var empty = new Surface();
        Assert.Null(empty.RGBA(null, 4, 4), "RGBA of a surface without planes");
        var bg = new Surface { Format = SurfaceFormat.SurfaceBGRA };
        bg.Planes[0] = new Plane { Pix = new byte[] { 1, 2, 3, 4 }, Stride = 4 };
        Assert.Null(bg.RGBA(null, 0, 1), "RGBA of nothing");

        // BGRA's one plane swizzles to RGBA, over the padding of its rows.
        bg = new Surface { Format = SurfaceFormat.SurfaceBGRA };
        bg.Planes[0] = new Plane
        {
            Pix = new byte[]
            {
                10, 20, 30, 40, 50, 60, 70, 80, 0xFF, 0xFF, 0xFF, 0xFF,
                10, 20, 30, 40, 50, 60, 70, 80, 0xFF, 0xFF, 0xFF, 0xFF,
            },
            Stride = 12,
        };
        byte[]? p = bg.RGBA(null, 2, 2);
        Assert.True(p != null && p.Length == 2 * 2 * 4, $"RGBA of BGRA = {p?.Length} bytes");
        byte[] want = [30, 20, 10, 40, 70, 60, 50, 80, 30, 20, 10, 40, 70, 60, 50, 80];
        Assert.EqualBytes(want, p!, "RGBA of BGRA");

        // NV12 of a neutral frame is its luma, gray as it came.
        var nv = new Surface { Format = SurfaceFormat.SurfaceNV12, Matrix = YUVMatrix.BT601 + YUVMatrix.FullRange };
        nv.Planes[0] = new Plane { Pix = new byte[] { 200, 100, 200, 100 }, Stride = 2 };
        nv.Planes[1] = new Plane { Pix = new byte[] { 128, 128 }, Stride = 2 };
        p = nv.RGBA(null, 2, 2);
        Assert.NotNull(p, "RGBA of NV12 gray");
        for (int y = 0; y < 2; y++)
        {
            for (int x = 0; x < 2; x++)
            {
                byte luma = 200;
                if (x == 1)
                {
                    luma = 100;
                }
                int at = 4 * (2 * y + x);
                Assert.True(p![at + 0] == luma && p[at + 1] == luma && p[at + 2] == luma && p[at + 3] == 255,
                    $"pixel ({x},{y}) = {p[at + 0]}, {p[at + 1]}, {p[at + 2]}, {p[at + 3]}, want gray {luma}");
            }
        }

        // A colored frame: every pixel's chroma bilinear between the chroma
        // samples around it, which sit between luma's.
        nv = new Surface { Format = SurfaceFormat.SurfaceNV12, Matrix = YUVMatrix.BT601 + YUVMatrix.FullRange };
        nv.Planes[0] = new Plane { Pix = new byte[16], Stride = 4 };
        nv.Planes[1] = new Plane { Pix = new byte[] { 0, 255, 255, 0, 0, 255, 255, 0 }, Stride = 4 };
        for (int i = 0; i < 16; i++)
        {
            nv.Planes[0].Pix![i] = 128;
        }
        p = nv.RGBA(null, 4, 4);
        // The pixel at (1,1) sits a quarter of the way from the first chroma
        // sample to the second.
        CheckNV12(p!, 1, 1, 217, 105, 14);
        // The pixel at (0,0) lies outside the chroma samples, which clamp to
        // their edges.
        CheckNV12(p!, 0, 0, 255, 81, 0);
    }

    // checkNV12 checks the pixel at (x, y) of an NV12 conversion, within one
    // of a byte.
    private static void CheckNV12(byte[] p, int x, int y, byte r, byte g, byte b)
    {
        int at = 4 * (4 * y + x);
        byte[] want = [r, g, b, 255];
        for (int i = 0; i < 4; i++)
        {
            Assert.True(p[at + i] >= want[i] - 1 && p[at + i] <= want[i] + 1,
                $"pixel ({x},{y}) channel {i} = {p[at + i]}, want about {want[i]}");
        }
    }

    /// <summary>TestSurfaceHelpers checks the small conversions the frames read through.</summary>
    public static void TestSurfaceHelpers()
    {
        Assert.Equal(2, Floor(2.9f), "floor(2.9)");
        Assert.Equal(3, Floor(3), "floor(3)");
        Assert.Equal(-1, Floor(-0.1f), "floor(-0.1)");
        Assert.Equal(-2, Floor(-2), "floor(-2)");
        Assert.Equal(0, To8(0), "to8(0)");
        Assert.Equal(128, To8(0.5f), "to8(0.5)");
        Assert.Equal(255, To8(1), "to8(1)");
        Assert.Equal(0f, Clamp01(-1), "clamp01(-1)");
        Assert.Equal(1f, Clamp01(2), "clamp01(2)");
        Assert.Equal(0.5f, Clamp01(0.5f), "clamp01(0.5)");
    }
}
