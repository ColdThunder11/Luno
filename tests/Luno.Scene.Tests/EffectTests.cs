// Ported from MyGo (MIT), internal/scene/effect_test.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Backdrop;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class EffectTests
{
    /// <summary>
    /// TestShaderLayoutPack checks what a shader's uniform words become: each
    /// lane's bytes little end first, the buffer its size, and the spill of a
    /// bool in the last bytes.
    /// </summary>
    public static void TestShaderLayoutPack()
    {
        var l = new ShaderLayout { Lanes = [0, 4, 8], Size = 16 };
        byte[] buf = l.Pack(null, new List<uint> { 0x11223344, 0xAABBCCDD, 0xFFFFFFFF });
        byte[] want =
        [
            0x44, 0x33, 0x22, 0x11,
            0xDD, 0xCC, 0xBB, 0xAA,
            0xFF, 0xFF, 0xFF, 0xFF,
            0, 0, 0, 0,
        ];
        Assert.EqualBytes(want, buf, "Pack");

        // A lane near the end writes what fits: two of the word's four bytes.
        l = new ShaderLayout { Lanes = [0, 14], Size = 16 };
        buf = l.Pack(null, new List<uint> { 0x11223344, 0xAABBCCDD });
        want = [0x44, 0x33, 0x22, 0x11, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xDD, 0xCC];
        Assert.EqualBytes(want, buf, "Pack with a spill");

        // Fewer words than lanes write no more.
        buf = l.Pack(new byte[16], new List<uint> { 0x11223344 });
        want = [0x44, 0x33, 0x22, 0x11, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.EqualBytes(want, buf, "Pack of fewer words");
    }

    /// <summary>
    /// TestEffectOpInstances checks how many quads an effect paints, the
    /// rectangle and size each holds, and the words after them.
    /// </summary>
    public static void TestEffectOpInstances()
    {
        // No words or fewer than the head: no quads.
        Assert.Equal(0, new EffectOp().InstanceCount(), "InstanceCount of nothing");
        Assert.Equal(0, new EffectOp { InstanceWords = EffectOp.InstanceHead - 1, Instances = new ListSlice<uint>(new List<uint>(new uint[100]), 0, 100) }.InstanceCount(),
            "InstanceCount under the head");

        var words = new List<uint>
        {
            T.Bits(1), T.Bits(2), T.Bits(3), T.Bits(4), T.Bits(5), T.Bits(6), 100, 200,
            T.Bits(7), T.Bits(8), T.Bits(9), T.Bits(10), T.Bits(11), T.Bits(12), 300, 301,
        };
        var op = new EffectOp { InstanceWords = 8, Instances = new ListSlice<uint>(words, 0, words.Count) };
        Assert.Equal(2, op.InstanceCount(), "InstanceCount");
        (Rect r, Vector2 size) = op.InstanceRect(0);
        Assert.True(r == new Rect(1, 2, 3, 4) && size == new Vector2(5, 6), $"InstanceRect(0) = {r}, {size}");
        ListSlice<uint> d = op.InstanceData(0);
        Assert.True(d.Count == 2 && d[0] == 100 && d[1] == 200, $"InstanceData(0) = {d.Count} words");
        (r, size) = op.InstanceRect(1);
        Assert.True(r == new Rect(7, 8, 9, 10) && size == new Vector2(11, 12), $"InstanceRect(1) = {r}, {size}");
        d = op.InstanceData(1);
        Assert.True(d.Count == 2 && d[0] == 300 && d[1] == 301, $"InstanceData(1) = {d.Count} words");

        // Glyphs paint instead of the rectangle when there are more to paint.
        Assert.False(new EffectOp { Glyphs = new IntPoint(5, 2) }.Masked(), "an empty range of glyphs is no mask");
        Assert.True(new EffectOp { Glyphs = new IntPoint(2, 5) }.Masked(), "glyphs to paint are a mask");
    }

    /// <summary>
    /// TestBackdropOf checks what a blur reads: how far down it is computed,
    /// the sigma and radius of the Gaussian, and the area it reaches.
    /// </summary>
    public static void TestBackdropOf()
    {
        // No blur reads the shape and a pixel around it.
        Backdrop b = BackdropOf(new Rect(10, 10, 10, 10), 0, 100, 100);
        Assert.True(b.Down == 1 && b.Sigma == 0 && b.Radius == 0 && b.Area == IntRect.Rect(9, 9, 21, 21),
            $"backdrop of no blur = {b.Down}, {b.Sigma}, {b.Radius}, {b.Area}");

        // A blur of 1 is computed whole, at a radius of three texels.
        b = BackdropOf(new Rect(10, 10, 10, 10), 1, 100, 100);
        Assert.True(b.Down == 1 && b.Area == IntRect.Rect(6, 6, 24, 24), $"backdrop of blur 1 = {b.Down}, {b.Area}");
        Assert.True(b.Sigma > 0.95f && b.Sigma < 0.97f && b.Radius == 3, $"blur 1: sigma {b.Sigma}, radius {b.Radius}");

        // A blur of 8 is computed a quarter of the size, which takes its
        // variance out of the sigma.
        b = BackdropOf(new Rect(10, 10, 10, 10), 8, 100, 100);
        Assert.True(b.Down == 4 && b.Radius == 6 && b.Area == IntRect.Rect(0, 0, 48, 48), $"backdrop of blur 8 = {b.Down}, {b.Radius}, {b.Area}");
        Assert.True(b.Sigma > 1.97f && b.Sigma < 1.99f, $"blur 8: sigma {b.Sigma}, want about 1.979");

        // A huge blur of a small frame reads the whole frame.
        b = BackdropOf(new Rect(10, 10, 10, 10), 1000, 30, 30);
        Assert.True(b.Down == 8 && b.Area == IntRect.Rect(0, 0, 30, 30), $"backdrop of a huge blur = {b.Down}, {b.Area}");
    }

    /// <summary>
    /// TestImageBlurSrcAreaSize checks the backdrop an image's blur reads: the
    /// blur's numbers with the image's area, where a source lies in the
    /// blurred texels, the pixels it touches, and the size of the average.
    /// </summary>
    public static void TestImageBlurSrcAreaSize()
    {
        Backdrop b = ImageBlur(IntRect.Rect(0, 0, 10, 10), 8);
        Assert.True(b.Down == 4 && b.Radius == 6 && b.Area == IntRect.Rect(0, 0, 10, 10), $"ImageBlur = {b.Down}, {b.Radius}, {b.Area}");
        Assert.True(b.Sigma > 1.97f && b.Sigma < 1.99f, $"ImageBlur sigma = {b.Sigma}, want about 1.979");

        // A source of the area, a quarter of the way in: the blurred texels
        // are a quarter of the pixels.
        b = new Backdrop { Area = IntRect.Rect(8, 8, 40, 40), Down = 4 };
        Rect s = b.ImageSrc(new Rect(12, 16, 20, 12));
        Assert.True(s == new Rect(1, 2, 5, 3), $"ImageSrc = {s}");

        // A flipped source is the same pixels, read the other way.
        IntRect a = ImageArea(new Rect(10, 10, -6, -4), 20, 20);
        Assert.True(a == IntRect.Rect(4, 6, 10, 10), $"ImageArea of a flipped source = {a}");
        // One reaching out of the picture is cut to it.
        a = ImageArea(new Rect(-5, -5, 20, 20), 10, 10);
        Assert.True(a == IntRect.Rect(0, 0, 10, 10), $"ImageArea past the picture = {a}");

        // The average rounds up: ten pixels at a quarter are three texels.
        (int w, int h) = new Backdrop { Area = IntRect.Rect(0, 0, 10, 12), Down = 4 }.Size();
        Assert.True(w == 3 && h == 3, $"Size = {w}×{h}");
        (w, h) = new Backdrop { Area = IntRect.Rect(0, 0, 10, 12), Down = 1 }.Size();
        Assert.True(w == 10 && h == 12, $"Size without a downsample = {w}×{h}");
    }

    /// <summary>
    /// TestBlurWeight checks the Gaussian's weights: one in the middle, and
    /// exp(−i²/2σ²) away, one of sigma zero everywhere.
    /// </summary>
    public static void TestBlurWeight()
    {
        foreach (int i in new[] { 0, 1, 5 })
        {
            Assert.Equal(1f, BlurWeight(i, 0), $"BlurWeight({i}, 0)");
        }
        Assert.Equal(1f, BlurWeight(0, 2), "BlurWeight(0, 2)");
        (int i, float sigma, double want)[] cases =
        [
            (1, 2, 0.8824969026),
            (2, 2, 0.6065306597),
            (3, 1, 0.0111089965),
        ];
        foreach ((int i, float sigma, double want) in cases)
        {
            Assert.Near(want, (double)BlurWeight(i, sigma), 1e-6, $"BlurWeight({i}, {sigma})");
        }
    }

    /// <summary>
    /// TestSDRoundRect checks the signed distance to a rounded rectangle's
    /// edge: negative inside, positive out, each corner its own radius.
    /// </summary>
    public static void TestSDRoundRect()
    {
        Rect r = new Rect(0, 0, 10, 10);
        Assert.Equal(-5f, SDRoundRect(r, Vector4.Zero, 5, 5), "the center of a square");
        Assert.Equal(5f, SDRoundRect(r, Vector4.Zero, 15, 5), "five pixels past the square");
        Assert.Equal(0f, SDRoundRect(r, Vector4.Zero, 0, 0), "the corner of a square");
        float d = SDRoundRect(r, Vector4.Zero, 15, 15);
        Assert.True(d > 7.06f && d < 7.08f, $"five pixels past the diagonal corner of a square = {d}, want about 7.07");

        // Each corner takes its own radius, and the distance is measured
        // from the center of the corner's arc.
        Vector4 radii = new Vector4(1, 2, 3, 4);
        double sqrt2 = Math.Sqrt(2);
        (float x, float y, double want)[] cases =
        [
            (0, 0, sqrt2 - 1),
            (10, 0, 2 * sqrt2 - 2),
            (10, 10, 3 * sqrt2 - 3),
            (0, 10, 4 * sqrt2 - 4),
        ];
        foreach ((float x, float y, double want) in cases)
        {
            Assert.Near(want, (double)SDRoundRect(r, radii, x, y), 1e-4, $"SDRoundRect at ({x}, {y})");
        }
        // A point inside the rounded corner.
        d = SDRoundRect(r, new Vector4(2, 2, 2, 2), 1, 1);
        Assert.True(d > -0.60f && d < -0.58f, $"inside the rounded corner = {d}, want about -0.586");
    }

    /// <summary>
    /// TestBackdropImageSample checks the bilinear sample of a backdrop: the
    /// texels around the point, averaged, clamped to its edges, and moved as
    /// its transform says.
    /// </summary>
    public static void TestBackdropImageSample()
    {
        var b = new BackdropImage
        {
            Area = IntRect.Rect(0, 0, 4, 4), Down = 1,
            W = 4, H = 4,
            Pix = new float[4 * 4 * 4],
        };
        void Set(int x, int y, float r, float g, float bl)
        {
            int p = 4 * (y * b.W + x);
            b.Pix[p + 0] = r;
            b.Pix[p + 1] = g;
            b.Pix[p + 2] = bl;
            b.Pix[p + 3] = 1;
        }
        Set(1, 1, 0.25f, 0.5f, 0.75f);
        Set(0, 1, 1, 0, 0);
        Set(0, 0, 1, 1, 1);
        Set(3, 3, 0, 0, 1);

        // The center of a texel is that texel.
        Assert.True(b.Sample(1.5f, 1.5f) == new Vector3(0.25f, 0.5f, 0.75f), "Sample at a texel's center");
        // Between the four texels around it is their bilinear mean.
        Vector3 c = b.Sample(1.0f, 1.0f);
        Assert.True(c.X > 0.55f && c.X < 0.58f && c.Y > 0.36f && c.Y < 0.39f && c.Z > 0.42f && c.Z < 0.45f,
            $"Sample between texels = {c}, want the bilinear mean");
        // Past the edges is the edge's texel.
        Assert.True(b.Sample(-10, -10) == new Vector3(1, 1, 1), "Sample past the edge");
        // Its transform moves the point before the sampling.
        b.Transform = Translation(10, 10);
        Assert.True(b.Sample(11.5f, 11.5f) == new Vector3(0, 0, 1), "Sample with a transform");
    }

    /// <summary>
    /// TestEffectOpSame checks what makes two effect operations the same:
    /// the effect, its parameters, its uniforms, its quads and no images.
    /// </summary>
    public static void TestEffectOpSame()
    {
        Effect fx = new Effect { Name = "glass" };
        var a = new EffectOp
        {
            Effect = fx, Blur = 2, Params = new Vector4[] { new(1, 2, 3, 4), default, default, default, default },
            Uniforms = new ListSlice<uint>(new List<uint> { 1, 2 }, 0, 2),
            WideUniforms = new ListSlice<uint>(new List<uint> { 3, 4 }, 0, 2),
            InstanceWords = 6,
        };
        var b = new EffectOp
        {
            Effect = fx, Blur = 2, Params = new Vector4[] { new(1, 2, 3, 4), default, default, default, default },
            Uniforms = new ListSlice<uint>(new List<uint> { 1, 2 }, 0, 2),
            WideUniforms = new ListSlice<uint>(new List<uint> { 3, 4 }, 0, 2),
            InstanceWords = 6,
        };
        Assert.True(a.Same(in b), "the same effect op is not the same");
        // Each field apart makes it another. Go mutates &c through a pointer;
        // the port's mutators return the changed copy.
        (string name, Func<EffectOp, EffectOp> mutate)[] mutations =
        [
            ("effect", static (EffectOp o) => { o.Effect = new Effect { Name = "other" }; return o; }),
            ("blur", static (EffectOp o) => { o.Blur = 3; return o; }),
            ("params", static (EffectOp o) => { o.Params[0].X = 9; return o; }),
            ("uniforms", static (EffectOp o) => { o.Uniforms = new ListSlice<uint>(new List<uint> { 1, 3 }, 0, 2); return o; }),
            ("wideUniforms", static (EffectOp o) => { o.WideUniforms = default; return o; }),
            ("masked", static (EffectOp o) => { o.Glyphs = new IntPoint(0, 1); return o; }),
            ("origin", static (EffectOp o) => { o.Origin.X = 1; return o; }),
            ("instances", static (EffectOp o) => { o.Instances = new ListSlice<uint>(new List<uint> { 1 }, 0, 1); return o; }),
            ("images", static (EffectOp o) => { o.Images[0] = new Image(); return o; }),
        ];
        foreach ((string name, Func<EffectOp, EffectOp> mutate) in mutations)
        {
            EffectOp c = b;
            // Go copies Params by value; the array is cloned, as the structs'
            // word lists are, so the mutations touch c alone.
            c.Params = (Vector4[])b.Params.Clone();
            c.Uniforms = new ListSlice<uint>(new List<uint>(b.Uniforms.List!), b.Uniforms.Start, b.Uniforms.Count);
            c.WideUniforms = new ListSlice<uint>(new List<uint>(b.WideUniforms.List!), b.WideUniforms.Start, b.WideUniforms.Count);
            c = mutate(c);
            Assert.False(a.Same(in c), $"an op with another {name} is the same");
        }
    }
}
