// End-to-end CPU (Luno.Raster) vs GPU (Luno.Vulkan) pixel-by-pixel comparison
// using MyGo's exact tolerance from docs/PLAN.md:
//   - at most 1 in 200 pixels (0.5%) may differ by > 2/255 in any channel
//   - no pixel may differ by > 24/255 in any channel

using System.Numerics;
using Luno.Core;
using Luno.Raster;
using Luno.Scene;
using Luno.Testing;
using Luno.Text;
using Luno.Windows.Text;

namespace Luno.Vulkan.Tests;

internal static class PixelParityTests
{
    public static void CompareAllScenes()
    {
        using VulkanOffscreenRenderer gpu = VulkanOffscreenRenderer.Create();
        var cpu = new RasterRenderer();

        VerifyParity(gpu, cpu, "fills, borders, dashes, continuous corners", BuildFillsAndBordersScene());
        VerifyParity(gpu, cpu, "sRGB, Oklab, multi-stop gradients & stripes", BuildGradientsScene());
        VerifyParity(gpu, cpu, "outer & inset shadows", BuildShadowsScene());
        VerifyParity(gpu, cpu, "images & mask/color glyphs", BuildImagesAndGlyphsScene());
        VerifyParity(gpu, cpu, "nested clips, transforms & hole", BuildClipsAndTransformsScene());
        if (OperatingSystem.IsWindows())
        {
            VerifyMixedTextParity(gpu, cpu);
        }
    }

    private static void VerifyParity(VulkanOffscreenRenderer gpu, RasterRenderer cpu, string name, Scene.Scene scene)
    {
        var cpuImg = new RasterImage(scene.Width, scene.Height);
        cpu.Render(cpuImg, scene);
        byte[] cpuRgba = cpuImg.ToPremulRgba();
        byte[] gpuRgba = gpu.RenderToPremulRgba(scene);

        Assert.Equal(cpuRgba.Length, gpuRgba.Length, $"{name}: buffer length ");

        int totalPixels = scene.Width * scene.Height;
        int overTwo = 0;
        int maxDiff = 0;
        int maxX = 0, maxY = 0;
        for (int p = 0; p < totalPixels; p++)
        {
            int i = p * 4;
            int d = Math.Max(
                Math.Max(Math.Abs(cpuRgba[i] - gpuRgba[i]), Math.Abs(cpuRgba[i + 1] - gpuRgba[i + 1])),
                Math.Max(Math.Abs(cpuRgba[i + 2] - gpuRgba[i + 2]), Math.Abs(cpuRgba[i + 3] - gpuRgba[i + 3])));
            if (d > 2)
            {
                overTwo++;
            }
            if (d > maxDiff)
            {
                maxDiff = d;
                maxX = p % scene.Width;
                maxY = p / scene.Width;
            }
        }

        int allowedOverTwo = totalPixels / 200;
        Console.WriteLine($"  parity [{name}]: maxDiff={maxDiff}/255 at ({maxX},{maxY}), over2={overTwo}/{totalPixels} (limit {allowedOverTwo})");

        Assert.True(maxDiff <= 24, $"{name}: max pixel diff {maxDiff}/255 at ({maxX},{maxY}) exceeds 24/255");
        Assert.True(overTwo <= allowedOverTwo, $"{name}: {overTwo}/{totalPixels} pixels differ by >2/255 (limit {allowedOverTwo})");
    }

    private static Scene.Scene BuildFillsAndBordersScene()
    {
        var s = new Scene.Scene { Width = 256, Height = 192, Clear = new Color(18, 22, 32, 255) };
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(16, 16, 100, 72),
            Radii = new Vector4(18),
            Continuous = true,
            Color = new Color(64, 130, 240, 255),
            Border = new Vector4(3),
            BorderColor = new Color(255, 255, 255, 200),
        });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(136, 16, 104, 72),
            Radii = new Vector4(12, 24, 6, 18),
            Color = new Color(230, 90, 110, 220),
            Border = new Vector4(4),
            BorderColor = new Color(255, 230, 120, 255),
            Dashed = true,
        });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(32, 108, 192, 64),
            Radii = new Vector4(32),
            Color = new Color(50, 200, 150, 180),
            Opacity = 0.85f,
        });
        return s;
    }

    private static Scene.Scene BuildGradientsScene()
    {
        var s = new Scene.Scene { Width = 256, Height = 192, Clear = new Color(12, 14, 20, 255) };
        // Oklab linear
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(12, 12, 110, 78),
            Radii = new Vector4(14),
            Continuous = true,
            Paint = Paint.Oklab,
            Color = new Color(40, 80, 220, 255),
            Color2 = new Color(240, 90, 160, 255),
            Gradient = new Vector4(12, 12, 122, 90),
        });
        // Multi-stop radial Oklab
        s.Stops.Add(new Stop(new Color(255, 220, 80, 255), 0f));
        s.Stops.Add(new Stop(new Color(230, 80, 60, 255), 0.55f));
        s.Stops.Add(new Stop(new Color(60, 20, 90, 255), 1f));
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(134, 12, 110, 78),
            Radii = new Vector4(14),
            Paint = Paint.RadialOklab,
            Gradient = new Vector4(189, 51, 56, 0),
            Stops = new IntPoint(0, 3),
        });
        // Multi-stop conic sRGB
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(12, 102, 110, 78),
            Radii = new Vector4(14),
            Paint = Paint.Conic,
            Gradient = new Vector4(67, 141, 0.3f, 0),
            Stops = new IntPoint(0, 3),
        });
        // Stripes
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(134, 102, 110, 78),
            Radii = new Vector4(14),
            Paint = Paint.Stripes,
            Color = new Color(245, 245, 250, 255),
            Color2 = new Color(55, 70, 110, 255),
            Gradient = new Vector4(0.70710678f, 0.70710678f, 8f, 16f),
        });
        return s;
    }

    private static Scene.Scene BuildShadowsScene()
    {
        var s = new Scene.Scene { Width = 256, Height = 192, Clear = new Color(238, 241, 248, 255) };
        var box1 = new Rect(28, 36, 88, 110);
        var r1 = new Vector4(18);
        s.Ops.Add(new Op
        {
            Kind = OpKind.Shadow,
            Rect = new Rect(box1.X, box1.Y + 8, box1.W, box1.H),
            Radii = r1,
            Blur = 20f,
            Color = new Color(20, 30, 60, 110),
            Cast = box1,
            CastRadii = r1,
            Continuous = true,
        });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = box1,
            Radii = r1,
            Continuous = true,
            Color = new Color(255, 255, 255, 255),
        });

        var box2 = new Rect(142, 36, 88, 110);
        var r2 = new Vector4(16);
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = box2,
            Radii = r2,
            Color = new Color(245, 247, 252, 255),
        });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Shadow,
            Inset = true,
            Cast = box2,
            CastRadii = r2,
            Rect = new Rect(box2.X + 4, box2.Y + 6, box2.W - 8, box2.H - 8),
            Radii = new Vector4(12),
            Blur = 14f,
            Color = new Color(15, 25, 50, 110),
        });
        return s;
    }

    private static Scene.Scene BuildImagesAndGlyphsScene()
    {
        var mask = new Atlas(1, 64, 64);
        var color = new Atlas(4, 64, 64);

        // Simple 12x16 mask glyph pattern
        byte[] gMask = new byte[12 * 16];
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 12; x++)
            {
                bool on = x < 3 || y < 3 || (y >= 7 && y < 10 && x < 9);
                gMask[y * 12 + x] = on ? (byte)255 : (byte)0;
            }
        }
        mask.Put(4, 4, 12, 16, gMask, 12);

        // 16x16 RGBA color glyph
        byte[] gColor = new byte[16 * 16 * 4];
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                int i = (y * 16 + x) * 4;
                gColor[i] = (byte)(x * 16);
                gColor[i + 1] = (byte)(y * 16);
                gColor[i + 2] = 200;
                gColor[i + 3] = 255;
            }
        }
        color.Put(4, 4, 16, 16, gColor, 16 * 4);

        // 32x32 checkerboard bitmap image
        byte[] imgPix = new byte[32 * 32 * 4];
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
            {
                int i = (y * 32 + x) * 4;
                bool dark = ((x / 8) + (y / 8)) % 2 == 0;
                imgPix[i] = dark ? (byte)60 : (byte)230;
                imgPix[i + 1] = dark ? (byte)110 : (byte)210;
                imgPix[i + 2] = dark ? (byte)210 : (byte)90;
                imgPix[i + 3] = 255;
            }
        }
        Image bitmap = Scene.Scene.NewImageRGBA(32, 32, imgPix);

        var s = new Scene.Scene
        {
            Width = 256,
            Height = 160,
            Clear = new Color(24, 28, 38, 255),
            MaskAtlas = mask,
            ColorAtlas = color,
        };
        s.Ops.Add(new Op
        {
            Kind = OpKind.Image,
            Rect = new Rect(16, 16, 96, 96),
            Radii = new Vector4(16),
            Image = bitmap,
            Src = new Rect(0, 0, 32, 32),
            Pixelated = true,
        });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Image,
            Rect = new Rect(132, 16, 96, 96),
            Radii = new Vector4(16),
            Image = bitmap,
            Src = new Rect(0, 0, 32, 32),
            Grayscale = true,
            Color = new Color(255, 220, 180, 255),
        });
        s.Glyphs.Add(new Glyph { X = 24, Y = 126, U = 4, V = 4, UW = 12, VH = 16, Color = new Color(255, 255, 255, 255) });
        s.Glyphs.Add(new Glyph { X = 48, Y = 126, U = 4, V = 4, UW = 16, VH = 16, Colored = true, Color = new Color(255, 255, 255, 255) });
        s.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = 0, End = 2 });
        return s;
    }

    private static Scene.Scene BuildClipsAndTransformsScene()
    {
        var s = new Scene.Scene { Width = 256, Height = 192, Clear = new Color(20, 24, 34, 255) };
        s.Ops.Add(new Op
        {
            Kind = OpKind.PushClip,
            Rect = new Rect(20, 20, 216, 152),
            Radii = new Vector4(24),
        });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(0, 0, 256, 192),
            Color = new Color(45, 70, 120, 255),
        });
        // Rotated rounded rectangle inside the rounded clip
        Affine rot = Scene.Scene.Translation(128, 96)
            .Mul(Scene.Scene.Rotation(18f))
            .Mul(Scene.Scene.Translation(-128, -96));
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(78, 56, 100, 80),
            Radii = new Vector4(14),
            Color = new Color(250, 175, 65, 255),
            Transform = rot,
        });
        // Hole punch in center
        s.Ops.Add(new Op
        {
            Kind = OpKind.Hole,
            Rect = new Rect(108, 76, 40, 40),
            Radii = new Vector4(12),
        });
        s.Ops.Add(new Op { Kind = OpKind.PopClip });
        return s;
    }

    private static void VerifyMixedTextParity(VulkanOffscreenRenderer gpu, RasterRenderer cpu)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dw = new DirectWriteEngine();
        using var ts = new TextSystem(dw);

        var s = new Scene.Scene
        {
            Width = 420,
            Height = 200,
            Scale = 1f,
            Clear = new Color(18, 22, 32, 255),
        };
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(16, 16, 388, 168),
            Radii = new Vector4(16),
            Continuous = true,
            Color = new Color(28, 34, 48, 255),
            Border = new Vector4(1),
            BorderColor = new Color(255, 255, 255, 36),
        });

        var titleStyle = new TextStyle("system-ui", 22f, FontWeight.SemiBold);
        TextLayout title = ts.Layout("Luno 桌面 UI 框架", in titleStyle, maxWidth: 356f);
        ts.Paint(s, title, 32f, 30f, scale: 1f, new Color(245, 248, 255, 255));

        string body = "DirectWrite 中英文混排测试 · 2026 — Vulkan 与 CPU (Luno.Raster) 逐像素一致渲染！";
        var bodyStyle = new TextStyle("system-ui", 14f, FontWeight.Regular, LineHeight: 22f);
        var spans = new[]
        {
            new TextSpan(End: 11, Weight: FontWeight.Bold, Color: new Color(120, 190, 255, 255)),
            new TextSpan(End: body.Length, Color: new Color(205, 215, 232, 255)),
        };
        TextLayout bodyLayout = ts.Layout(body, in bodyStyle, maxWidth: 356f, spans: spans);
        ts.Paint(s, bodyLayout, 32f, 68f, scale: 1f, new Color(205, 215, 232, 255));

        var monoStyle = new TextStyle("monospace", 13f, FontWeight.Regular);
        TextLayout code = ts.Layout("scale=1.0x | glyphs=" + s.Glyphs.Count, in monoStyle, maxWidth: 356f);
        ts.Paint(s, code, 32f, 140f, scale: 1f, new Color(130, 225, 175, 255));

        Assert.Greater(s.Glyphs.Count, 30, "mixed text glyph count ");
        VerifyParity(gpu, cpu, "DirectWrite mixed CJK + English text", s);
    }
}
