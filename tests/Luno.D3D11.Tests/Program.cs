// Direct3D 11 backend tests: embedded DXBC bytecode validation, COM struct layouts,
// and end-to-end CPU (Luno.Raster) vs GPU (Luno.D3D11) pixel-by-pixel parity.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.D3D11;
using Luno.D3D11.Interop;
using Luno.D3D11.Shaders;
using Luno.Raster;
using Luno.Scene;
using Luno.Testing;
using Luno.Text;
using Luno.Windows.Text;

namespace Luno.D3D11.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("embedded DXBC shaders start with DXBC magic header", () =>
        {
            static void CheckDxbc(string name, ReadOnlySpan<byte> bytes)
            {
                Assert.True(bytes.Length >= 32, $"{name} length={bytes.Length}");
                Assert.Equal((byte)'D', bytes[0], $"{name} magic[0] ");
                Assert.Equal((byte)'X', bytes[1], $"{name} magic[1] ");
                Assert.Equal((byte)'B', bytes[2], $"{name} magic[2] ");
                Assert.Equal((byte)'C', bytes[3], $"{name} magic[3] ");
            }
            CheckDxbc("vertex", BuiltinD3D11Shaders.Vertex);
            CheckDxbc("fragment", BuiltinD3D11Shaders.Fragment);
            CheckDxbc("fragment_plain", BuiltinD3D11Shaders.FragmentPlain);
            CheckDxbc("fragment_dual", BuiltinD3D11Shaders.FragmentDual);
            CheckDxbc("pass_vertex", BuiltinD3D11Shaders.PassVertex);
            CheckDxbc("clear", BuiltinD3D11Shaders.Clear);
            CheckDxbc("down", BuiltinD3D11Shaders.Down);
            CheckDxbc("blur", BuiltinD3D11Shaders.Blur);
        });

        Test.Run("D3D11 & DXGI interop struct sizes match Windows x64 ABI", () =>
        {
            Assert.Equal(48, Unsafe.SizeOf<DXGI_SWAP_CHAIN_DESC1>(), "DXGI_SWAP_CHAIN_DESC1 ");
            Assert.Equal(24, Unsafe.SizeOf<D3D11_BUFFER_DESC>(), "D3D11_BUFFER_DESC ");
            Assert.Equal(44, Unsafe.SizeOf<D3D11_TEXTURE2D_DESC>(), "D3D11_TEXTURE2D_DESC ");
            Assert.Equal(24, Unsafe.SizeOf<D3D11_SHADER_RESOURCE_VIEW_DESC>(), "D3D11_SHADER_RESOURCE_VIEW_DESC ");
            Assert.Equal(264, Unsafe.SizeOf<D3D11_BLEND_DESC>(), "D3D11_BLEND_DESC ");
            Assert.Equal(40, Unsafe.SizeOf<D3D11_RASTERIZER_DESC>(), "D3D11_RASTERIZER_DESC ");
            Assert.Equal(52, Unsafe.SizeOf<D3D11_SAMPLER_DESC>(), "D3D11_SAMPLER_DESC ");
            Assert.Equal(24, Unsafe.SizeOf<D3D11_VIEWPORT>(), "D3D11_VIEWPORT ");
            Assert.Equal(16, Unsafe.SizeOf<D3D11_RECT>(), "D3D11_RECT ");
            Assert.Equal(24, Unsafe.SizeOf<D3D11_BOX>(), "D3D11_BOX ");
        });

        Test.Run("[Platform] CPU vs D3D11 pixel parity", () =>
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.WriteLine("  skipped: requires Windows");
                return;
            }

            using var gpu = D3D11OffscreenRenderer.Create(allowSoftware: true);
            Console.WriteLine($"  D3D11 adapter: {gpu.DeviceName}");
            var cpu = new RasterRenderer();

            VerifyParity(gpu, cpu, "fills, borders, dashes, continuous corners", BuildFillsAndBordersScene());
            VerifyParity(gpu, cpu, "sRGB, Oklab, multi-stop gradients & stripes", BuildGradientsScene());
            VerifyParity(gpu, cpu, "outer & inset shadows", BuildShadowsScene());
            VerifyParity(gpu, cpu, "images & mask/color glyphs", BuildImagesAndGlyphsScene());
            VerifyParity(gpu, cpu, "nested clips, transforms & hole", BuildClipsAndTransformsScene());
            VerifyParity(gpu, cpu, "frosted glass backdrop blur", BuildBackdropBlurScene());
            VerifyImageResizeAndBlurPoolParity(gpu, cpu);
            VerifyIncrementalDirtyRectParity(gpu, cpu);
            VerifyMixedTextParity(gpu, cpu, subpixel: false);
            VerifyMixedTextParity(gpu, cpu, subpixel: true);
        });

        return Test.Exit();
    }

    private static void VerifyParity(D3D11OffscreenRenderer gpu, RasterRenderer cpu, string name, Scene.Scene scene)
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
            if (d > 2) overTwo++;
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
        s.Ops.Add(new Op
        {
            Kind = OpKind.Fill,
            Rect = new Rect(12, 102, 110, 78),
            Radii = new Vector4(14),
            Paint = Paint.Conic,
            Gradient = new Vector4(67, 141, 0.3f, 0),
            Stops = new IntPoint(0, 3),
        });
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
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = box2, Radii = r2, Color = new Color(245, 247, 252, 255) });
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
        byte[] gMask = new byte[12 * 16];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 12; x++)
                gMask[y * 12 + x] = (x < 3 || y < 3 || (y >= 7 && y < 10 && x < 9)) ? (byte)255 : (byte)0;
        mask.Put(4, 4, 12, 16, gMask, 12);

        byte[] gColor = new byte[16 * 16 * 4];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                int i = (y * 16 + x) * 4;
                gColor[i] = (byte)(x * 16);
                gColor[i + 1] = (byte)(y * 16);
                gColor[i + 2] = 200;
                gColor[i + 3] = 255;
            }
        color.Put(4, 4, 16, 16, gColor, 16 * 4);

        byte[] imgPix = new byte[32 * 32 * 4];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                int i = (y * 32 + x) * 4;
                bool dark = ((x / 8) + (y / 8)) % 2 == 0;
                imgPix[i] = dark ? (byte)60 : (byte)230;
                imgPix[i + 1] = dark ? (byte)110 : (byte)210;
                imgPix[i + 2] = dark ? (byte)210 : (byte)90;
                imgPix[i + 3] = 255;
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
        s.Ops.Add(new Op { Kind = OpKind.Image, Rect = new Rect(16, 16, 96, 96), Radii = new Vector4(16), Image = bitmap, Src = new Rect(0, 0, 32, 32), Pixelated = true });
        s.Ops.Add(new Op { Kind = OpKind.Image, Rect = new Rect(132, 16, 96, 96), Radii = new Vector4(16), Image = bitmap, Src = new Rect(0, 0, 32, 32), Grayscale = true, Color = new Color(255, 220, 180, 255) });
        s.Glyphs.Add(new Glyph { X = 24, Y = 126, U = 4, V = 4, UW = 12, VH = 16, Color = new Color(255, 255, 255, 255) });
        s.Glyphs.Add(new Glyph { X = 48, Y = 126, U = 4, V = 4, UW = 16, VH = 16, Colored = true, Color = new Color(255, 255, 255, 255) });
        s.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = 0, End = 2 });
        return s;
    }

    private static Scene.Scene BuildClipsAndTransformsScene()
    {
        var s = new Scene.Scene { Width = 256, Height = 192, Clear = new Color(20, 24, 34, 255) };
        s.Ops.Add(new Op { Kind = OpKind.PushClip, Rect = new Rect(20, 20, 216, 152), Radii = new Vector4(24) });
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(0, 0, 256, 192), Color = new Color(45, 70, 120, 255) });
        Affine rot = Scene.Scene.Translation(128, 96).Mul(Scene.Scene.Rotation(18f)).Mul(Scene.Scene.Translation(-128, -96));
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(78, 56, 100, 80), Radii = new Vector4(14), Color = new Color(250, 175, 65, 255), Transform = rot });
        s.Ops.Add(new Op { Kind = OpKind.Hole, Rect = new Rect(108, 76, 40, 40), Radii = new Vector4(12) });
        s.Ops.Add(new Op { Kind = OpKind.PopClip });
        return s;
    }

    private static Scene.Scene BuildBackdropBlurScene()
    {
        var s = new Scene.Scene { Width = 280, Height = 192, Clear = new Color(18, 22, 34, 255) };
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(16, 16, 110, 160), Radii = new Vector4(18), Color = new Color(56, 132, 245, 255) });
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(140, 20, 120, 74), Radii = new Vector4(16), Color = new Color(242, 92, 138, 255) });
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(134, 108, 126, 66), Radii = new Vector4(16), Color = new Color(64, 212, 152, 255) });
        var glassRect = new Rect(44, 44, 192, 104);
        s.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 14f });
        s.Ops.Add(new Op { Kind = OpKind.Effect, Rect = glassRect, Radii = new Vector4(20), Continuous = true, Start = 0, Opacity = 1f });
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = glassRect, Radii = new Vector4(20), Continuous = true, Color = new Color(255, 255, 255, 42), Border = new Vector4(1.5f), BorderColor = new Color(255, 255, 255, 110) });
        return s;
    }

    private static void VerifyImageResizeAndBlurPoolParity(D3D11OffscreenRenderer gpu, RasterRenderer cpu)
    {
        byte[] px1 = new byte[32 * 32 * 4];
        for (int i = 0; i < px1.Length; i += 4) { px1[i] = 220; px1[i + 1] = 60; px1[i + 2] = 80; px1[i + 3] = 255; }
        Image img = Scene.Scene.NewImageRGBA(32, 32, px1);

        Scene.Scene MakeScene()
        {
            var s = new Scene.Scene { Width = 160, Height = 120, Clear = new Color(20, 24, 34, 255) };
            s.Ops.Add(new Op { Kind = OpKind.Image, Rect = new Rect(16, 16, 128, 88), Image = img, Opacity = 1f });
            return s;
        }

        VerifyParity(gpu, cpu, "image before Resize", MakeScene());
        img.Resize(64, 48);
        byte[] px2 = img.Pixels()!;
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 64; x++)
            {
                int o = (y * 64 + x) * 4;
                px2[o] = (byte)(40 + x * 3);
                px2[o + 1] = (byte)(180 - y * 2);
                px2[o + 2] = 220;
                px2[o + 3] = 255;
            }
        img.Changed();
        VerifyParity(gpu, cpu, "image after in-place Resize", MakeScene());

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

    private static void VerifyIncrementalDirtyRectParity(D3D11OffscreenRenderer gpu, RasterRenderer cpu)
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

        _ = gpu.RenderToPremulRgba(frame1);
        byte[] gpuInc = gpu.RenderToPremulRgba(frame2, merged);
        byte[] gpuFull = gpu.RenderToPremulRgba(frame2);
        int gpuMax = MaxDiff(gpuInc, gpuFull);
        Console.WriteLine($"  parity [incremental dirty-rect {merged}]: d3d11MaxDiff={gpuMax}/255");
        Assert.Equal(0, gpuMax, "D3D11 incremental == full frame ");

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
        Assert.True(multiOk && multiRects.Count == 2);

        _ = gpu.RenderToPremulRgba(mf1);
        byte[] gpuMultiInc = gpu.RenderToPremulRgba(mf2, CollectionsMarshal.AsSpan(multiRects));
        byte[] gpuMultiFull = gpu.RenderToPremulRgba(mf2);
        int gpuMultiMax = MaxDiff(gpuMultiInc, gpuMultiFull);
        Console.WriteLine($"  parity [multi-rect damage x{multiRects.Count}]: d3d11MaxDiff={gpuMultiMax}/255");
        Assert.Equal(0, gpuMultiMax, "D3D11 multi-rect incremental == full frame ");

        Scene.Scene MakeBackdropScene(Color behindStripe, Color farCornerBadge)
        {
            var s = new Scene.Scene { Width = 400, Height = 300, Clear = new Color(18, 22, 34, 255) };
            s.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 12f });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 380, 280), Radii = new Vector4(12), Color = new Color(28, 36, 54, 255) });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(50, 50, 90, 70), Radii = new Vector4(10), Color = behindStripe });
            s.Ops.Add(new Op { Kind = OpKind.Effect, Rect = new Rect(30, 30, 120, 100), Radii = new Vector4(14), Continuous = true, Start = 0, Opacity = 1f });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(30, 30, 120, 100), Radii = new Vector4(14), Continuous = true, Color = new Color(255, 255, 255, 38), Border = new Vector4(1.5f), BorderColor = new Color(255, 255, 255, 110) });
            s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(340, 250, 36, 24), Radii = new Vector4(6), Color = farCornerBadge });
            return s;
        }

        Scene.Scene bdBase = MakeBackdropScene(new Color(235, 90, 110, 255), new Color(80, 180, 255, 255));
        Scene.Scene bdFarOnly = MakeBackdropScene(new Color(235, 90, 110, 255), new Color(90, 235, 130, 255));
        Scene.Scene bdBoth = MakeBackdropScene(new Color(250, 195, 65, 255), new Color(220, 110, 255, 255));

        var dBd = new Differ();
        _ = dBd.Diff(bdBase);
        dBd.Remember(bdBase);
        (var bdDmgA, bool bdOkA) = dBd.Diff(bdFarOnly);
        Assert.True(bdOkA && bdDmgA.Count == 1);
        bdDmgA = dBd.AddBackdrops(bdFarOnly, bdDmgA);
        _ = gpu.RenderToPremulRgba(bdBase);
        int gpuBdAMax = MaxDiff(gpu.RenderToPremulRgba(bdFarOnly, CollectionsMarshal.AsSpan(bdDmgA)), gpu.RenderToPremulRgba(bdFarOnly));
        Console.WriteLine($"  parity [backdrop-blur far-corner partial]: d3d11MaxDiff={gpuBdAMax}/255");
        Assert.Equal(0, gpuBdAMax, "D3D11 backdrop far-corner partial == full ");
        dBd.Remember(bdFarOnly);

        (var bdDmgC, bool bdOkC) = dBd.Diff(bdBoth);
        Assert.True(bdOkC && bdDmgC.Count == 2);
        bdDmgC = dBd.AddBackdrops(bdBoth, bdDmgC);
        _ = gpu.RenderToPremulRgba(bdFarOnly);
        int gpuBdCMax = MaxDiff(gpu.RenderToPremulRgba(bdBoth, CollectionsMarshal.AsSpan(bdDmgC)), gpu.RenderToPremulRgba(bdBoth));
        Console.WriteLine($"  parity [backdrop-blur behind+far multi-rect x{bdDmgC.Count}]: d3d11MaxDiff={gpuBdCMax}/255");
        Assert.Equal(0, gpuBdCMax, "D3D11 backdrop behind+far partial == full ");
        _ = cpu;
    }

    private static void VerifyMixedTextParity(D3D11OffscreenRenderer gpu, RasterRenderer cpu, bool subpixel)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dw = new DirectWriteEngine();
        using var ts = new TextSystem(dw);
        var s = new Scene.Scene { Width = 420, Height = 200, Scale = 1f, Clear = new Color(18, 22, 32, 255) };
        s.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(16, 16, 388, 168), Radii = new Vector4(16), Continuous = true, Color = new Color(28, 34, 48, 255), Border = new Vector4(1), BorderColor = new Color(255, 255, 255, 36) });

        var titleStyle = new TextStyle("system-ui", 22f, FontWeight.SemiBold);
        ts.Paint(s, ts.Layout("Luno 桌面 UI 框架", in titleStyle, maxWidth: 356f), 32f, 30f, 1f, new Color(245, 248, 255, 255), allowSubpixel: subpixel);

        string body = "DirectWrite 中英文混排测试 · 2026 — D3D11 与 CPU (Luno.Raster) 逐像素一致渲染！";
        var bodyStyle = new TextStyle("system-ui", 14f, FontWeight.Regular, LineHeight: 22f);
        var spans = new[]
        {
            new TextSpan(End: 11, Weight: FontWeight.Bold, Color: new Color(120, 190, 255, 255)),
            new TextSpan(End: body.Length, Color: new Color(205, 215, 232, 255)),
        };
        ts.Paint(s, ts.Layout(body, in bodyStyle, maxWidth: 356f, spans: spans), 32f, 68f, 1f, new Color(205, 215, 232, 255), allowSubpixel: subpixel);

        var monoStyle = new TextStyle("monospace", 13f, FontWeight.Regular);
        ts.Paint(s, ts.Layout("scale=1.0x | glyphs=" + s.Glyphs.Count, in monoStyle, maxWidth: 356f), 32f, 140f, 1f, new Color(130, 225, 175, 255), allowSubpixel: subpixel);

        Assert.Greater(s.Glyphs.Count, 30, "mixed text glyph count ");
        VerifyParity(gpu, cpu, subpixel ? "DirectWrite ClearType subpixel dual-source" : "DirectWrite mixed CJK + English text", s);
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
}
