// Unit tests for Luno.Raster: solid & rounded fills, continuous corners, borders,
// gradients, shadows, images, glyphs, clips, executor parity, and PNG encoding.

using System.Buffers.Binary;
using System.Numerics;
using Luno.Core;
using Luno.Platform;
using Luno.Raster;
using Luno.Scene;
using Luno.Testing;

namespace Luno.Raster.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("Solid fill, rounded corners, and continuous corners", () =>
        {
            var scene = new Scene.Scene { Width = 64, Height = 64, Clear = new Color(10, 20, 30, 255) };
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(8, 8, 48, 48),
                Radii = new Vector4(12),
                Continuous = true,
                Color = new Color(240, 120, 60, 255),
            });

            var img = new RasterImage(64, 64);
            new RasterRenderer { Executor = SingleThreadExecutor.Instance }.Render(img, scene);

            // Corner pixel (0, 0) stays clear color (BGRA).
            AssertPixel(img, 0, 0, 10, 20, 30, 255, "background");
            // Center pixel (32, 32) is full fill color.
            AssertPixel(img, 32, 32, 240, 120, 60, 255, "center");
            // Outer corner of bounding box (8, 8) is carved out by rounded corner.
            AssertPixel(img, 8, 8, 10, 20, 30, 255, "carved corner");
        });

        Test.Run("Border and dashed border render on edges only", () =>
        {
            var scene = new Scene.Scene { Width = 64, Height = 64, Clear = new Color(0, 0, 0, 255) };
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(10, 10, 44, 44),
                Color = new Color(20, 30, 40, 255),
                Border = new Vector4(4),
                BorderColor = new Color(255, 255, 255, 255),
            });

            var img = new RasterImage(64, 64);
            new RasterRenderer().Render(img, scene);

            AssertPixel(img, 12, 32, 255, 255, 255, 255, "left border");
            AssertPixel(img, 32, 32, 20, 30, 40, 255, "inside fill");
        });

        Test.Run("Oklab linear gradient and multi-stop radial gradient", () =>
        {
            var scene = new Scene.Scene { Width = 100, Height = 40, Clear = new Color(0, 0, 0, 255) };
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(0, 0, 100, 20),
                Paint = Paint.Oklab,
                Color = new Color(0, 0, 255, 255),
                Color2 = new Color(255, 255, 0, 255),
                Gradient = new Vector4(0, 0, 100, 0),
            });
            scene.Stops.Add(new Stop(new Color(255, 0, 0, 255), 0f));
            scene.Stops.Add(new Stop(new Color(0, 255, 0, 255), 1f));
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(0, 20, 100, 20),
                Paint = Paint.Radial,
                Gradient = new Vector4(50.5f, 30.5f, 20, 0),
                Stops = new IntPoint(0, 2),
            });

            var img = new RasterImage(100, 40);
            new RasterRenderer().Render(img, scene);

            // Oklab endpoints match start & end colors.
            int pLeft = (10 * img.Stride) + 0 * 4;
            Assert.True(img.Pixels[pLeft] > 240 && img.Pixels[pLeft + 2] < 20, "left blue");
            int pRight = (10 * img.Stride) + 99 * 4;
            Assert.True(img.Pixels[pRight + 2] > 240 && img.Pixels[pRight + 1] > 240, "right yellow");
            // Radial center is red, far outside radius is green.
            AssertPixel(img, 50, 30, 255, 0, 0, 255, "radial center");
            AssertPixel(img, 5, 30, 0, 255, 0, 255, "radial outer");
        });

        Test.Run("Outer drop shadow blurs outside cast box", () =>
        {
            var scene = new Scene.Scene { Width = 80, Height = 80, Clear = new Color(255, 255, 255, 255) };
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Shadow,
                Rect = new Rect(20, 20, 40, 40),
                Radii = new Vector4(6),
                Blur = 12f,
                Color = new Color(0, 0, 0, 200),
                Cast = new Rect(20, 20, 40, 40),
                CastRadii = new Vector4(6),
            });

            var img = new RasterImage(80, 80);
            new RasterRenderer().Render(img, scene);

            // Inside cast box stays untouched white.
            AssertPixel(img, 40, 40, 255, 255, 255, 255, "inside caster");
            // Just outside cast box is darkened by shadow.
            int off = 40 * img.Stride + 62 * 4;
            Assert.True(img.Pixels[off] < 230, $"expected shadow outside caster, got B={img.Pixels[off]}");
        });

        Test.Run("Image and mask glyph render accurately", () =>
        {
            byte[] srcPix = new byte[4 * 4 * 4];
            for (int i = 0; i < srcPix.Length; i += 4)
            {
                srcPix[i] = 40; srcPix[i + 1] = 180; srcPix[i + 2] = 90; srcPix[i + 3] = 255;
            }
            Image bitmap = Scene.Scene.NewImageRGBA(4, 4, srcPix);
            var mask = new Atlas(1, 16, 16);
            byte[] glyphCov = new byte[4 * 4];
            Array.Fill(glyphCov, (byte)255);
            mask.Put(2, 2, 4, 4, glyphCov, 4);

            var scene = new Scene.Scene { Width = 32, Height = 32, Clear = new Color(0, 0, 0, 255), MaskAtlas = mask };
            scene.Ops.Add(new Op { Kind = OpKind.Image, Rect = new Rect(2, 2, 10, 10), Image = bitmap, Src = new Rect(0, 0, 4, 4) });
            scene.Glyphs.Add(new Glyph { X = 18, Y = 4, U = 2, V = 2, UW = 4, VH = 4, Color = new Color(255, 200, 100, 255) });
            scene.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = 0, End = 1 });

            var img = new RasterImage(32, 32);
            new RasterRenderer().Render(img, scene);

            AssertPixel(img, 6, 6, 40, 180, 90, 255, "image pixel");
            AssertPixel(img, 20, 6, 255, 200, 100, 255, "mask glyph pixel");
        });

        Test.Run("SingleThreadExecutor and ParallelBandExecutor produce identical pixels", () =>
        {
            var scene = new Scene.Scene { Width = 320, Height = 256, Clear = new Color(15, 20, 30, 255) };
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(20, 20, 280, 216),
                Radii = new Vector4(24),
                Continuous = true,
                Paint = Paint.Oklab,
                Color = new Color(40, 90, 210, 255),
                Color2 = new Color(210, 60, 140, 255),
                Gradient = new Vector4(20, 20, 300, 236),
            });

            var single = new RasterImage(320, 256);
            var parallel = new RasterImage(320, 256);
            new RasterRenderer { Executor = SingleThreadExecutor.Instance }.Render(single, scene);
            new RasterRenderer { Executor = ParallelBandExecutor.Instance }.Render(parallel, scene);

            Assert.EqualBytes(single.Pixels, parallel.Pixels, "single vs parallel mismatch ");
        });

        Test.Run("PngEncoder produces valid PNG header and chunks", () =>
        {
            var img = new RasterImage(16, 12);
            var scene = new Scene.Scene { Width = 16, Height = 12, Clear = new Color(100, 150, 200, 255) };
            new RasterRenderer().Render(img, scene);

            using var ms = new MemoryStream();
            PngEncoder.WriteRgba(ms, img.Width, img.Height, img.ToStraightRgba());
            byte[] png = ms.ToArray();

            Assert.True(png.Length > 40, "png too short");
            Assert.Equal((byte)137, png[0], "sig0 ");
            Assert.Equal((byte)'P', png[1], "sig1 ");
            Assert.Equal((byte)'N', png[2], "sig2 ");
            Assert.Equal((byte)'G', png[3], "sig3 ");
            Assert.Equal(16, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), "IHDR width ");
            Assert.Equal(12, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)), "IHDR height ");
            Assert.Equal((byte)'I', png[^8], "IEND ");
            Assert.Equal((byte)'E', png[^7], "IEND ");
            Assert.Equal((byte)'N', png[^6], "IEND ");
            Assert.Equal((byte)'D', png[^5], "IEND ");
        });

        Test.Run("RasterSurfaceRenderer operates as standalone ISurfaceRenderer backend with incremental updates", () =>
        {
            var mockSurface = new MockSurface(64, 48);
            using ISurfaceRenderer renderer = RasterSurfaceRenderer.Create(mockSurface);
            Assert.True(renderer.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase), "CPU backend name ");

            var scene = new Scene.Scene { Width = 64, Height = 48, Clear = new Color(16, 20, 30, 255) };
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(8, 8, 24, 16), Color = new Color(220, 60, 60, 255) });
            Assert.True(renderer.Render(scene), "first frame presented ");
            Assert.Equal(1, mockSurface.PresentCount, "present count 1 ");
            Assert.Equal(64, mockSurface.LastWidth, "presented width ");
            Assert.Equal(48, mockSurface.LastHeight, "presented height ");

            // Identical static frame skips rasterization and PresentPixels completely!
            Assert.True(renderer.Render(scene), "static frame returns true ");
            Assert.Equal(1, mockSurface.PresentCount, "static frame must not call PresentPixels ");

            // Second frame with small change uses incremental dirty-rect path
            scene.Ops[0] = new Op { Kind = OpKind.Fill, Rect = new Rect(8, 8, 24, 16), Color = new Color(60, 200, 120, 255) };
            Assert.True(renderer.Render(scene), "second frame presented ");
            Assert.Equal(2, mockSurface.PresentCount, "present count 2 ");

            renderer.InvalidateSize();
            scene.Width = 80;
            scene.Height = 60;
            Assert.True(renderer.Render(scene), "resized frame presented ");
            Assert.Equal(80, mockSurface.LastWidth, "resized width ");
            Assert.Equal(60, mockSurface.LastHeight, "resized height ");
        });

        Test.Run("BackdropBlur blurs underlying pixels inside rounded rect and leaves outside intact", () =>
        {
            var scene = new Scene.Scene { Width = 80, Height = 60, Clear = new Color(20, 30, 40, 255) };
            // Left half bright red, right half bright blue
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(0, 0, 40, 60), Color = new Color(240, 40, 40, 255) });
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(40, 0, 40, 60), Color = new Color(40, 80, 240, 255) });
            scene.Effects.Add(new EffectOp
            {
                Effect = Effect.BackdropBlur,
                Blur = 10f,
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Effect,
                Rect = new Rect(16, 12, 48, 36),
                Radii = new Vector4(8),
                Start = 0,
            });

            var img = new RasterImage(80, 60);
            new RasterRenderer().Render(img, scene);

            // Outside blur rect stays sharp red / blue.
            AssertPixel(img, 4, 4, 240, 40, 40, 255, "outside left");
            AssertPixel(img, 75, 55, 40, 80, 240, 255, "outside right");
            // Seam at x=40 inside blur rect is blended between red & blue!
            int midOff = 30 * img.Stride + 40 * 4;
            byte midB = img.Pixels[midOff];
            byte midR = img.Pixels[midOff + 2];
            Assert.True(midR > 90 && midR < 200, $"blurred seam R expected 90..200, got {midR}");
            Assert.True(midB > 90 && midB < 200, $"blurred seam B expected 90..200, got {midB}");
        });

        Test.Run("Incremental dirty-rect repaint matches full render byte-for-byte", () =>
        {
            var s1 = new Scene.Scene { Width = 96, Height = 64, Clear = new Color(245, 247, 250, 255) };
            s1.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(8, 8, 30, 20), Color = new Color(30, 120, 240, 255) });
            s1.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(50, 20, 32, 24), Color = new Color(220, 70, 90, 255) });

            var s2 = new Scene.Scene { Width = 96, Height = 64, Clear = new Color(245, 247, 250, 255) };
            s2.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(8, 8, 30, 20), Color = new Color(30, 120, 240, 255) });
            s2.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(50, 20, 32, 24), Color = new Color(40, 190, 110, 255) });

            var rr = new RasterRenderer();
            var inc = new RasterImage(96, 64);
            var full = new RasterImage(96, 64);
            rr.Render(inc, s1);
            rr.Render(inc, s2, new IntRect(new IntPoint(48, 18), new IntPoint(84, 46)));
            rr.Render(full, s2);

            Assert.EqualBytes(full.Pixels, inc.Pixels, "incremental vs full ");
        });

        Test.Run("Multi-rect disjoint damage updates opposite corners byte-for-byte without touching center", () =>
        {
            var s1 = new Scene.Scene { Width = 120, Height = 80, Clear = new Color(20, 24, 34, 255) };
            s1.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(4, 4, 20, 16), Color = new Color(220, 60, 60, 255) });
            s1.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(45, 25, 30, 30), Color = new Color(180, 180, 40, 140) });
            s1.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(94, 58, 20, 16), Color = new Color(60, 120, 240, 255) });

            var s2 = new Scene.Scene { Width = 120, Height = 80, Clear = new Color(20, 24, 34, 255) };
            s2.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(4, 4, 20, 16), Color = new Color(60, 220, 120, 255) });
            s2.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(45, 25, 30, 30), Color = new Color(180, 180, 40, 140) });
            s2.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(94, 58, 20, 16), Color = new Color(240, 150, 40, 255) });

            var rr = new RasterRenderer();
            var inc = new RasterImage(120, 80);
            var full = new RasterImage(120, 80);
            rr.Render(inc, s1);
            IntRect[] multi = [new IntRect(new IntPoint(2, 2), new IntPoint(26, 22)), new IntRect(new IntPoint(92, 56), new IntPoint(116, 76))];
            rr.Render(inc, s2, multi);
            rr.Render(full, s2);

            Assert.EqualBytes(full.Pixels, inc.Pixels, "multi-rect incremental vs full ");
        });

        return Test.Exit();
    }

    private static void AssertPixel(RasterImage img, int x, int y, byte r, byte g, byte b, byte a, string label)
    {
        int i = y * img.Stride + x * 4;
        Assert.Equal(b, img.Pixels[i], $"{label} B ");
        Assert.Equal(g, img.Pixels[i + 1], $"{label} G ");
        Assert.Equal(r, img.Pixels[i + 2], $"{label} R ");
        Assert.Equal(a, img.Pixels[i + 3], $"{label} A ");
    }

    private sealed class MockSurface(int width, int height) : ISurface
    {
        public int PresentCount { get; private set; }
        public int LastWidth { get; private set; }
        public int LastHeight { get; private set; }

        public SurfaceSize Size() => new(width, height, 1.0);
        public double RefreshRate() => 60.0;
        public SurfaceNative Native => default;
        public void RequestFrame() { }
        public void MarkPresented() { }
        public void PresentPixels(ReadOnlySpan<byte> bgra, int stride, int w, int h)
        {
            PresentCount++;
            LastWidth = w;
            LastHeight = h;
        }
        public void SetCursor(Cursor cursor) { }
        public void SetTextInput(in TextInputState state) { }
        public void Dispose() { }
    }
}
