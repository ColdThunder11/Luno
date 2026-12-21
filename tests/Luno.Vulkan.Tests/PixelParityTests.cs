// End-to-end CPU (Luno.Raster) vs GPU (Luno.Vulkan) pixel-by-pixel comparison
// with the following pixel tolerances:
//   - at most 1 in 200 pixels (0.5%) may differ by > 2/255 in any channel
//   - no pixel may differ by > 24/255 in any channel

using System.Numerics;
using System.Runtime.InteropServices;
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
        VulkanOffscreenRenderer renderer;
        try
        {
            renderer = VulkanOffscreenRenderer.Create();
        }
        catch (NoGpuException e)
        {
            Console.WriteLine("  skipped: " + e.Message);
            return;
        }
        using var gpu = renderer;
        var cpu = new RasterRenderer();

        VerifyParity(gpu, cpu, "fills, borders, dashes, continuous corners", BuildFillsAndBordersScene());
        VerifyParity(gpu, cpu, "sRGB, Oklab, multi-stop gradients & stripes", BuildGradientsScene());
        VerifyParity(gpu, cpu, "outer & inset shadows", BuildShadowsScene());
        VerifyParity(gpu, cpu, "images & mask/color glyphs", BuildImagesAndGlyphsScene());
        VerifyParity(gpu, cpu, "nested clips, transforms & hole", BuildClipsAndTransformsScene());
        VerifyParity(gpu, cpu, "frosted glass backdrop blur", BuildBackdropBlurScene());
        VerifyImageResizeParity(gpu, cpu);
        VerifyIncrementalDirtyRectParity(gpu, cpu);
        if (OperatingSystem.IsWindows())
        {
            VerifyMixedTextParity(gpu, cpu, subpixel: false);
            VerifyMixedTextParity(gpu, cpu, subpixel: true);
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

    private static Scene.Scene BuildBackdropBlurScene()
    {
        var s = new Scene.Scene { Width = 280, Height = 192, Clear = new Color(18, 22, 34, 255) };
        // Colorful striped background shapes behind the frosted glass panel
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(16, 16, 110, 160), Radii = new Vector4(18), Color = new Color(56, 132, 245, 255) });
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(140, 20, 120, 74), Radii = new Vector4(16), Color = new Color(242, 92, 138, 255) });
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(134, 108, 126, 66), Radii = new Vector4(16), Color = new Color(64, 212, 152, 255) });

        // Frosted glass panel centered over the colorful shapes
        var glassRect = new Rect(44, 44, 192, 104);
        s.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 14f });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Effect,
            Rect = glassRect,
            Radii = new Vector4(20),
            Continuous = true,
            Start = 0,
            Opacity = 1f,
        });
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = glassRect,
            Radii = new Vector4(20),
            Continuous = true,
            Color = new Color(255, 255, 255, 42),
            Border = new Vector4(1.5f),
            BorderColor = new Color(255, 255, 255, 110),
        });
        return s;
    }

    private static void VerifyIncrementalDirtyRectParity(VulkanOffscreenRenderer gpu, RasterRenderer cpu)
    {
        Scene.Scene MakeFrame(float pillX)
        {
            var s = new Scene.Scene { Width = 400, Height = 300, Clear = new Color(18, 22, 32, 255) };
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(12, 12, 376, 276), Radii = new Vector4(16), Color = new Color(34, 42, 60, 255) });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(pillX, 40, 36, 28), Radii = new Vector4(8), Color = new Color(92, 160, 255, 255) });
            return s;
        }

        var differ = new Differ();
        Scene.Scene frame1 = MakeFrame(30f);
        Scene.Scene frame2 = MakeFrame(84f);
        _ = differ.Diff(frame1);
        differ.Remember(frame1);
        (var rects, bool ok) = differ.Diff(frame2);
        Assert.True(ok && rects.Count > 0, "differ detected partial damage");
        IntRect merged = rects[0];
        for (int i = 1; i < rects.Count; i++) merged = merged.Union(rects[i]);

        // Vulkan incremental (frame1 -> frame2 with damage) vs fresh full frame2
        _ = gpu.RenderToPremulRgba(frame1);
        byte[] gpuInc = gpu.RenderToPremulRgba(frame2, merged);
        byte[] gpuFull = gpu.RenderToPremulRgba(frame2);
        int gpuMax = MaxDiff(gpuInc, gpuFull);

        // CPU incremental vs fresh full frame2
        var cpuImg = new RasterImage(400, 300);
        cpu.Render(cpuImg, frame1);
        cpu.Render(cpuImg, frame2, merged);
        byte[] cpuInc = cpuImg.ToPremulRgba();
        var cpuFresh = new RasterImage(400, 300);
        cpu.Render(cpuFresh, frame2);
        byte[] cpuFull = cpuFresh.ToPremulRgba();
        int cpuMax = MaxDiff(cpuInc, cpuFull);

        Console.WriteLine($"  parity [incremental dirty-rect {merged}]: gpuMaxDiff={gpuMax}/255, cpuMaxDiff={cpuMax}/255");
        Assert.Equal(0, gpuMax, "Vulkan incremental == full frame ");
        Assert.Equal(0, cpuMax, "CPU incremental == full frame ");

        // Multi-rect disjoint damage (two opposite corners + translucent center card) + overlapping damage normalization
        Scene.Scene MakeMultiFrame(Color topLeft, Color bottomRight)
        {
            var s = new Scene.Scene { Width = 400, Height = 300, Clear = new Color(18, 22, 32, 255) };
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(12, 12, 376, 276), Radii = new Vector4(16), Color = new Color(34, 42, 60, 255) });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(24, 24, 36, 24), Radii = new Vector4(6), Color = topLeft });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(140, 100, 120, 100), Radii = new Vector4(12), Color = new Color(110, 170, 255, 110) });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(336, 250, 36, 24), Radii = new Vector4(6), Color = bottomRight });
            return s;
        }

        Scene.Scene mf1 = MakeMultiFrame(new Color(230, 70, 80, 255), new Color(80, 160, 250, 255));
        Scene.Scene mf2 = MakeMultiFrame(new Color(70, 220, 130, 255), new Color(250, 180, 60, 255));
        var d2 = new Differ();
        _ = d2.Diff(mf1);
        d2.Remember(mf1);
        (var multiRects, bool multiOk) = d2.Diff(mf2);
        Assert.True(multiOk && multiRects.Count == 2, $"expected 2 disjoint damage rects, got {multiRects.Count}");

        _ = gpu.RenderToPremulRgba(mf1);
        byte[] gpuMultiInc = gpu.RenderToPremulRgba(mf2, CollectionsMarshal.AsSpan(multiRects));
        byte[] gpuMultiFull = gpu.RenderToPremulRgba(mf2);
        int gpuMultiMax = MaxDiff(gpuMultiInc, gpuMultiFull);

        var cpuMultiImg = new RasterImage(400, 300);
        cpu.Render(cpuMultiImg, mf1);
        cpu.Render(cpuMultiImg, mf2, CollectionsMarshal.AsSpan(multiRects));
        byte[] cpuMultiInc = cpuMultiImg.ToPremulRgba();
        var cpuMultiFresh = new RasterImage(400, 300);
        cpu.Render(cpuMultiFresh, mf2);
        int cpuMultiMax = MaxDiff(cpuMultiInc, cpuMultiFresh.ToPremulRgba());

        Console.WriteLine($"  parity [multi-rect damage x{multiRects.Count}]: gpuMaxDiff={gpuMultiMax}/255, cpuMaxDiff={cpuMultiMax}/255");
        Assert.Equal(0, gpuMultiMax, "Vulkan multi-rect incremental == full frame ");
        Assert.Equal(0, cpuMultiMax, "CPU multi-rect incremental == full frame ");

        // BackdropBlur local dirty-rect parity:
        // Case A: change far away from frosted glass card -> AddBackdrops keeps damage localized (glass NOT redrawn)
        // Case B: change behind frosted glass card -> AddBackdrops expands to glass + blur apron (still partial, NOT full frame!)
        // Case C: both change simultaneously -> 2 disjoint regions (glass apron + far corner), 0px diff vs full frame!
        Scene.Scene MakeBackdropScene(Color behindStripe, Color farCornerBadge)
        {
            var s = new Scene.Scene { Width = 400, Height = 300, Clear = new Color(18, 22, 34, 255) };
            s.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 12f });
            // Rich background card + colored stripe behind the frosted glass
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 380, 280), Radii = new Vector4(12), Color = new Color(28, 36, 54, 255) });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(50, 50, 90, 70), Radii = new Vector4(10), Color = behindStripe });
            // Frosted glass panel in upper-left (30,30)-(150,130)
            s.Ops.Add(new Op { Kind = OpKind.Effect, Rect = new Rect(30, 30, 120, 100), Radii = new Vector4(14), Continuous = true, Start = 0, Opacity = 1f });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(30, 30, 120, 100), Radii = new Vector4(14), Continuous = true, Color = new Color(255, 255, 255, 38), Border = new Vector4(1.5f), BorderColor = new Color(255, 255, 255, 110) });
            // Small badge far away in bottom-right corner (340,250)-(376,274)
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(340, 250, 36, 24), Radii = new Vector4(6), Color = farCornerBadge });
            return s;
        }

        Scene.Scene bdBase = MakeBackdropScene(new Color(235, 90, 110, 255), new Color(80, 180, 255, 255));
        Scene.Scene bdFarOnly = MakeBackdropScene(new Color(235, 90, 110, 255), new Color(90, 235, 130, 255));
        Scene.Scene bdBoth = MakeBackdropScene(new Color(250, 195, 65, 255), new Color(220, 110, 255, 255));

        var dBd = new Differ();
        _ = dBd.Diff(bdBase);
        dBd.Remember(bdBase);

        // Case A: far corner only -> must NOT expand to glass card
        (var bdDmgA, bool bdOkA) = dBd.Diff(bdFarOnly);
        Assert.True(bdOkA && bdDmgA.Count == 1, "far-corner change produces 1 damage rect");
        bdDmgA = dBd.AddBackdrops(bdFarOnly, bdDmgA);
        Assert.Equal(1, bdDmgA.Count, "AddBackdrops must not expand damage far from glass card ");
        Assert.True(!bdDmgA[0].Overlaps(IntRect.Rect(30, 30, 150, 130)), "far-corner damage stays disjoint from glass card");

        _ = gpu.RenderToPremulRgba(bdBase);
        byte[] gpuBdAInc = gpu.RenderToPremulRgba(bdFarOnly, CollectionsMarshal.AsSpan(bdDmgA));
        byte[] gpuBdAFull = gpu.RenderToPremulRgba(bdFarOnly);
        int gpuBdAMax = MaxDiff(gpuBdAInc, gpuBdAFull);

        var cpuBdImg = new RasterImage(400, 300);
        cpu.Render(cpuBdImg, bdBase);
        cpu.Render(cpuBdImg, bdFarOnly, CollectionsMarshal.AsSpan(bdDmgA));
        var cpuBdAFresh = new RasterImage(400, 300);
        cpu.Render(cpuBdAFresh, bdFarOnly);
        int cpuBdAMax = MaxDiff(cpuBdImg.ToPremulRgba(), cpuBdAFresh.ToPremulRgba());
        Console.WriteLine($"  parity [backdrop-blur far-corner partial]: gpuMaxDiff={gpuBdAMax}/255, cpuMaxDiff={cpuBdAMax}/255");
        Assert.Equal(0, gpuBdAMax, "Vulkan backdrop far-corner partial == full ");
        Assert.Equal(0, cpuBdAMax, "CPU backdrop far-corner partial == full ");
        dBd.Remember(bdFarOnly);

        // Case C: both behind glass AND far corner change -> AddBackdrops expands glass apron + keeps 2 disjoint rects (< 65% area)
        (var bdDmgC, bool bdOkC) = dBd.Diff(bdBoth);
        Assert.True(bdOkC && bdDmgC.Count == 2, $"expected 2 damage rects before AddBackdrops, got {bdDmgC.Count}");
        bdDmgC = dBd.AddBackdrops(bdBoth, bdDmgC);
        Assert.Equal(2, bdDmgC.Count, "AddBackdrops keeps glass apron and far corner as 2 disjoint rects ");
        Assert.False(DamageRects.ExceedsAreaThreshold(CollectionsMarshal.AsSpan(bdDmgC), 400, 300), "backdrop partial area must stay below 65% full-frame threshold");

        _ = gpu.RenderToPremulRgba(bdFarOnly);
        byte[] gpuBdCInc = gpu.RenderToPremulRgba(bdBoth, CollectionsMarshal.AsSpan(bdDmgC));
        byte[] gpuBdCFull = gpu.RenderToPremulRgba(bdBoth);
        int gpuBdCMax = MaxDiff(gpuBdCInc, gpuBdCFull);

        cpu.Render(cpuBdImg, bdBoth, CollectionsMarshal.AsSpan(bdDmgC));
        var cpuBdCFresh = new RasterImage(400, 300);
        cpu.Render(cpuBdCFresh, bdBoth);
        int cpuBdCMax = MaxDiff(cpuBdImg.ToPremulRgba(), cpuBdCFresh.ToPremulRgba());
        Console.WriteLine($"  parity [backdrop-blur behind+far multi-rect x{bdDmgC.Count}]: gpuMaxDiff={gpuBdCMax}/255, cpuMaxDiff={cpuBdCMax}/255");
        Assert.Equal(0, gpuBdCMax, "Vulkan backdrop behind+far partial == full ");
        Assert.Equal(0, cpuBdCMax, "CPU backdrop behind+far partial == full ");
    }

    private static void VerifyImageResizeParity(VulkanOffscreenRenderer gpu, RasterRenderer cpu)
    {
        byte[] px1 = new byte[32 * 32 * 4];
        for (int i = 0; i < px1.Length; i += 4)
        {
            px1[i] = 220; px1[i + 1] = 60; px1[i + 2] = 80; px1[i + 3] = 255;
        }
        Image img = Scene.Scene.NewImageRGBA(32, 32, px1);

        Scene.Scene MakeScene()
        {
            var s = new Scene.Scene { Width = 160, Height = 120, Clear = new Color(20, 24, 34, 255) };
            s.Ops.Add(new Op { Kind = OpKind.Image, Rect = new Rect(16, 16, 128, 88), Image = img, Opacity = 1f });
            return s;
        }

        VerifyParity(gpu, cpu, "image before Resize", MakeScene());

        // Resize the SAME Image identity in-place: Vulkan must recreate & bind the NEW VkImageView in the same frame.
        img.Resize(64, 48);
        byte[] px2 = img.Pixels()!;
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int o = (y * 64 + x) * 4;
                px2[o] = (byte)(40 + x * 3);
                px2[o + 1] = (byte)(180 - y * 2);
                px2[o + 2] = 220;
                px2[o + 3] = 255;
            }
        }
        img.Changed();
        VerifyParity(gpu, cpu, "image after in-place Resize", MakeScene());

        // Multi-size BackdropBlur panels in the same frame (exercises _blurPool without per-frame thrashing)
        var multiBd = new Scene.Scene { Width = 320, Height = 200, Clear = new Color(18, 22, 32, 255) };
        multiBd.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 10f });
        multiBd.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 14f });
        multiBd.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 300, 180), Radii = new Vector4(12), Color = new Color(36, 48, 72, 255) });
        multiBd.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(40, 30, 80, 140), Radii = new Vector4(8), Color = new Color(235, 95, 115, 255) });
        multiBd.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(190, 40, 90, 120), Radii = new Vector4(8), Color = new Color(85, 200, 140, 255) });
        multiBd.Ops.Add(new Op { Kind = OpKind.Effect, Rect = new Rect(20, 20, 110, 60), Radii = new Vector4(10), Start = 0, Opacity = 1f });
        multiBd.Ops.Add(new Op { Kind = OpKind.Effect, Rect = new Rect(150, 30, 150, 140), Radii = new Vector4(14), Start = 1, Opacity = 1f });
        VerifyParity(gpu, cpu, "multi-size BackdropBlur pool parity (frame 1)", multiBd);
        VerifyParity(gpu, cpu, "multi-size BackdropBlur pool parity (frame 2)", multiBd);
    }

    private static int MaxDiff(byte[] a, byte[] b)
    {
        int max = 0;
        for (int i = 0; i < a.Length; i++)
        {
            int d = Math.Abs(a[i] - b[i]);
            if (d > max) max = d;
        }
        return max;
    }

    private static void VerifyMixedTextParity(VulkanOffscreenRenderer gpu, RasterRenderer cpu, bool subpixel)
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
        ts.Paint(s, title, 32f, 30f, scale: 1f, new Color(245, 248, 255, 255), allowSubpixel: subpixel);

        string body = "DirectWrite 中英文混排测试 · 2026 — Vulkan 与 CPU (Luno.Raster) 逐像素一致渲染！";
        var bodyStyle = new TextStyle("system-ui", 14f, FontWeight.Regular, LineHeight: 22f);
        var spans = new[]
        {
            new TextSpan(End: 11, Weight: FontWeight.Bold, Color: new Color(120, 190, 255, 255)),
            new TextSpan(End: body.Length, Color: new Color(205, 215, 232, 255)),
        };
        TextLayout bodyLayout = ts.Layout(body, in bodyStyle, maxWidth: 356f, spans: spans);
        ts.Paint(s, bodyLayout, 32f, 68f, scale: 1f, new Color(205, 215, 232, 255), allowSubpixel: subpixel);

        var monoStyle = new TextStyle("monospace", 13f, FontWeight.Regular);
        TextLayout code = ts.Layout("scale=1.0x | glyphs=" + s.Glyphs.Count, in monoStyle, maxWidth: 356f);
        ts.Paint(s, code, 32f, 140f, scale: 1f, new Color(130, 225, 175, 255), allowSubpixel: subpixel);

        Assert.Greater(s.Glyphs.Count, 30, "mixed text glyph count ");
        VerifyParity(gpu, cpu, subpixel ? "DirectWrite ClearType subpixel dual-source" : "DirectWrite mixed CJK + English text", s);
    }
}
