// Ported from MyGo (MIT), internal/scene/effect.go.

using System.Collections.Generic;
using System.Numerics;
using Luno.Core;

namespace Luno.Scene;

/// <summary>
/// Effect is a kind of drawing that a package outside the renderers
/// defines, as the official plugins do (plugins/glass): a fragment shader
/// for each GPU renderer, drawn with a pipeline of its own, and its twin
/// for the CPU renderer, which must compute the same colors. An effect
/// paints the shape of its OpEffect (Rect rounded by Radii) from its
/// parameters, and from its backdrop when it reads one: what the
/// operations before it painted around it, blurred (see Backdrop).
///
/// Each shader is the source of a function that the renderer puts between
/// a head and a tail of its own, which declare what it reads and call it
/// (EffectSource in packages metal, d3d11 and gl):
///
///     Metal: float4 effect(float2 p, Effect e, texture2d&lt;float&gt; backdrop)
///     HLSL:  float4 effect(float2 p, Effect e)
///     GLSL:  vec4 effect(vec2 p, Effect e)
///
/// It returns the premultiplied color at the pixel center p, in device
/// pixels, of the shape e.rect rounded by e.radii, from the parameters
/// e.p0 to e.p4 (EffectOp.Params); the renderer multiplies it by how much
/// of the pixel the shape and the clip cover, and by the opacity. The
/// shape's corners may be continuous (Op.Continuous), which the renderer
/// covers as such, while e.radii, positive, has the effect take them as
/// circular. In Metal, e.wide tells that the target keeps colors outside
/// the sRGB gamut, in extended sRGB (Scene.Wide), which the effect may then
/// take from a parameter holding such a color (ui.Painter.EffectColor).
/// sampleBackdrop(e, q) (with the backdrop texture first in Metal) returns
/// the backdrop at q, premultiplied, as BackdropImage.Sample does.
/// </summary>
public class Effect
{
    /// <summary>Name names the effect in errors.</summary>
    public string Name = "";

    /// <summary>Backdrop tells that the effect reads its backdrop.</summary>
    public bool Backdrop;

    /// <summary>
    /// Metal and HLSL are the effect's shader in Metal Shading Language
    /// and HLSL, with the code compiled ahead of time from it; GLSL is its
    /// shader in GLSL 3.30 and GLSL ES 3.00, which drivers compile.
    /// </summary>
    public EffectCode Metal;
    public EffectCode HLSL;
    public string GLSL = "";

    /// <summary>
    /// SPIRV is the effect's shader for the Vulkan renderer (Linux): its
    /// source in Vulkan GLSL 4.50, and the SPIR-V module compiled ahead of
    /// time from what the renderer makes of it (EffectSource in package
    /// vulkan), whose sum tells whether it still matches. Vulkan compiles
    /// no source at run time: an effect whose module does not match draws
    /// on the CPU's twin. A shader of package ui/shader sets Compiled
    /// alone, the module package shaderir/spirv made at run time.
    /// </summary>
    public EffectCode SPIRV;

    /// <summary>
    /// Pixels makes what draws the effect on the CPU, one for each
    /// renderer.
    /// </summary>
    public Func<EffectPixels>? Pixels;

    /// <summary>
    /// Shader is set for an effect that a shader of package ui/shader
    /// draws: its code is the shader's (the Fragment of package shaderir's
    /// backends, and a function calling it), which reads the words of
    /// EffectOp.Uniforms in a buffer laid out as Shader says, and the images
    /// of EffectOp.Images. Metal's is a whole library, with a tail of its
    /// own (ShaderSource in package metal); the others' go between the
    /// effects' head and tail.
    /// </summary>
    public ShaderLayout? Shader;
}

/// <summary>
/// ShaderLayout is where a shader's uniforms lie in the buffer its code
/// reads: the offset in bytes of each word of EffectOp.Uniforms, and the
/// buffer's size in bytes, a multiple of 16.
/// </summary>
public class ShaderLayout
{
    public List<int> Lanes = [];
    public int Size;

    /// <summary>
    /// Pack writes words into buf, grown to the layout's size, as the layout
    /// lays them out, and returns it. A lane takes 4 bytes, but for a bool of
    /// Metal, which takes 1 and may lie in the last bytes: the bytes that fit
    /// are written, little end first, and lanes in ascending order write over
    /// what the one before spilled.
    /// </summary>
    public byte[] Pack(byte[]? buf, List<uint> words)
    {
        if (buf == null || buf.Length < Size)
        {
            buf = new byte[Size];
        }
        if (buf.Length != Size)
        {
            // Go's buf = buf[:l.Size].
            var sized = new byte[Size];
            Array.Copy(buf, sized, Size);
            buf = sized;
        }
        Array.Clear(buf, 0, Size);
        for (int i = 0; i < Lanes.Count; i++)
        {
            if (i >= words.Count)
            {
                break;
            }
            uint w = words[i];
            for (int k = 0; k < 4 && Lanes[i] + k < buf.Length; k++)
            {
                buf[Lanes[i] + k] = (byte)(w >> (8 * k));
            }
        }
        return buf;
    }
}

/// <summary>
/// EffectCode is an effect's shader in a language: its source, and the
/// code compiled ahead of time from what the renderer makes of it
/// (EffectSource), with the SHA-256 of that (gpu.SourceSum). Renderers
/// compile the source when the sum no longer matches, as when the
/// renderer's head or tail changed since.
/// </summary>
public struct EffectCode
{
    public string Source = "";
    public byte[] Compiled = [];
    public string Sum = "";

    public EffectCode() { }
}

/// <summary>Go's [5][4]float32, as EffectOp.Params holds them: five Vector4
/// parameters, e.p0 to e.p4.</summary>

/// <summary>
/// EffectOp is the effect of an OpEffect, with its parameters.
/// </summary>
public struct EffectOp
{
    /// <summary>
    /// InstanceHead is how many words of each of EffectOp.Instances come before
    /// its data: its rectangle and its size in DIPs.
    /// </summary>
    public const int InstanceHead = 6;

    /// <summary>
    /// MaxInstanceData is how many words of data a quad of EffectOp.Instances
    /// has at most: the GPU's renderers carry them in the four float4s of an
    /// effect's parameters (EffectOp.Params) that every instance has.
    /// </summary>
    public const int MaxInstanceData = 16;

    public Effect? Effect;

    /// <summary>
    /// Blur is the standard deviation of the blur of the backdrop, in
    /// pixels, for an effect that reads its backdrop.
    /// </summary>
    public float Blur;

    /// <summary>
    /// Params are the effect's own, which its shaders read as e.p0 to e.p4:
    /// five Vector4 parameters. Go's [5][4]float32 copies by value; the array
    /// is shared between copies of an EffectOp, which the scene package never
    /// mutates.
    /// </summary>
    public Vector4[] Params;

    public EffectOp() { Params = []; }

    /// <summary>
    /// Uniforms and Images are what a shader's effect reads
    /// (Effect.Shader): the words of its uniforms' lanes, and up to four
    /// images, bitmaps or canvases, nil for none.
    /// </summary>
    public UintSlice Uniforms;
    public Fixed4<Image?> Images;

    /// <summary>
    /// WideUniforms, unless nil, are the words of Uniforms that renderers
    /// drawing a wide gamut (Scene.Wide) read in its place: colors outside
    /// the sRGB gamut in extended sRGB, where Uniforms holds the nearest
    /// sRGB ones.
    /// </summary>
    public UintSlice WideUniforms;

    /// <summary>
    /// Glyphs, unless empty, are the mask glyphs Scene.Glyphs[Glyphs.X]:
    /// Glyphs.Y] that a shader's effect paints instead of the rounded
    /// rectangle: the shapes of text, paths and icons, which it fills, each
    /// pixel's color times the glyph's coverage, corrected as text's is
    /// (TextCoverage) for the color the shader returns. Rect then holds
    /// them, and Origin is the point its shader's positions start from, the
    /// top left corner of the box it fills.
    /// </summary>
    public IntPoint Glyphs;
    public Vector2 Origin;

    /// <summary>
    /// Instances, unless empty, are the quads a shader's effect paints
    /// instead of the rounded rectangle, each rounded by the op's Radii,
    /// which Rect then holds: InstanceWords words each, the bits of floats
    /// (InstanceRect), its rectangle in pixels, as Rect, from whose corner
    /// its shader's positions start, its size in DIPs, which its shader
    /// reads (rectSize), then its data (instanceData), in Scene.Words.
    /// Instance is the index of the first, which the CPU renderer, readying
    /// one quad at a time (EffectPixels), sets.
    /// </summary>
    public UintSlice Instances;
    public int InstanceWords;
    public int Instance;

    /// <summary>Masked reports whether op paints mask glyphs (Glyphs).</summary>
    public readonly bool Masked() => Glyphs.Y > Glyphs.X;

    /// <summary>InstanceCount returns how many quads op paints (Instances), or 0.</summary>
    public readonly int InstanceCount()
    {
        if (InstanceWords < InstanceHead)
        {
            return 0;
        }
        return Instances.Count / InstanceWords;
    }

    /// <summary>
    /// InstanceRect returns the rectangle of quad i of op, in pixels, and its
    /// size in DIPs.
    /// </summary>
    public readonly (Rect Rect, Vector2 Size) InstanceRect(int i)
    {
        int at = i * InstanceWords;
        return (
            new Rect(Bits(at + 0), Bits(at + 1), Bits(at + 2), Bits(at + 3)),
            new Vector2(Bits(at + 4), Bits(at + 5)));
    }

    /// <summary>InstanceData returns the words of the data of quad i of op.</summary>
    public readonly UintSlice InstanceData(int i)
    {
        int n = InstanceWords;
        return new UintSlice(Instances.List, i * n + InstanceHead, n - InstanceHead);
    }

    readonly float Bits(int i) => BitConverter.UInt32BitsToSingle(Instances[i]);

    /// <summary>
    /// Same reports whether op draws what o does: the same effect with the same
    /// parameters, the same uniforms, the same quads (Instances) and no images,
    /// whose pixels may change. Glyphs are compared by what they point at, which
    /// the caller does.
    /// </summary>
    public readonly bool Same(in EffectOp o)
    {
        if (!ReferenceEquals(Effect, o.Effect) || Blur != o.Blur || !ParamsEqual(Params, o.Params) ||
            Uniforms.Count != o.Uniforms.Count ||
            Masked() != o.Masked() || Glyphs.Y - Glyphs.X != o.Glyphs.Y - o.Glyphs.X ||
            Origin != o.Origin ||
            InstanceWords != o.InstanceWords || Instance != o.Instance ||
            !Instances.EqualContent(o.Instances))
        {
            return false;
        }
        for (int i = 0; i < 4; i++)
        {
            if (Images[i] != null || o.Images[i] != null)
            {
                return false;
            }
        }
        for (int i = 0; i < Uniforms.Count; i++)
        {
            if (Uniforms[i] != o.Uniforms[i])
            {
                return false;
            }
        }
        if (WideUniforms.Count != o.WideUniforms.Count)
        {
            return false;
        }
        for (int i = 0; i < WideUniforms.Count; i++)
        {
            if (WideUniforms[i] != o.WideUniforms[i])
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Go's Params != o.Params, compared elementwise; a null array
    /// counts as the zero value.</summary>
    internal static bool ParamsEqual(Vector4[]? a, Vector4[]? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }
        if (a == null || b == null || a.Length != b.Length)
        {
            return false;
        }
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>
/// EffectPixels draws an effect on the CPU, for one renderer.
/// </summary>
public interface EffectPixels
{
    /// <summary>
    /// Begin readies drawing op, the shape rect rounded by radii (fitted),
    /// before its pixels, which several cores may then ask for at once.
    /// </summary>
    void Begin(in EffectOp op, Rect rect, Vector4 radii);

    /// <summary>
    /// Color returns the premultiplied color of the effect at the pixel
    /// center (x, y), as its shaders' effect does, over the backdrop b (nil
    /// for an effect reading none).
    /// </summary>
    Vector4 Color(float x, float y, BackdropImage? b);
}

/// <summary>
/// Backdrop is what an effect reads of what is behind it: the pixels of
/// Area, averaged over squares of Down pixels a side into a smaller image
/// (Size), which a Gaussian of standard deviation Sigma (BlurWeight) blurs,
/// out to Radius texels each way, first along rows, then along columns.
/// Renderers keep each step in 8 bits a channel, rounded to the nearest,
/// as textures hold them.
/// </summary>
public struct Backdrop
{
    public IntRect Area;
    public int Down;
    public float Sigma;
    public int Radius;

    /// <summary>
    /// ImageSrc returns where src, a rectangle of an image's pixels within the
    /// area b blurs, lies in the blurred texels.
    /// </summary>
    public Rect ImageSrc(Rect src)
    {
        float k = Down;
        return new Rect(
            (src.X - Area.Min.X) / k,
            (src.Y - Area.Min.Y) / k,
            src.W / k,
            src.H / k);
    }

    /// <summary>Size returns the size of the averaged image, in texels.</summary>
    public (int W, int H) Size() =>
        ((Area.Dx() + Down - 1) / Down, (Area.Dy() + Down - 1) / Down);

    /// <summary>
    /// BackdropOf returns the backdrop of a shape r blurred by blur, in a frame
    /// of w×h pixels: what the blur reaches around it.
    ///
    /// Large blurs are computed at a fraction of the size, as browsers do,
    /// a power of two up to 8 that leaves the blur at least 2 texels: the
    /// average of each square adds a variance of Down²/12 pixels², which the
    /// blur leaves out.
    /// </summary>
    public static Backdrop BackdropOf(Rect r, float blur, int w, int h)
    {
        blur = MathF.Max(blur, 0);
        int down = 1;
        while (down < 8 && blur / (2 * down) >= 2)
        {
            down *= 2;
        }
        float sigma = (float)Math.Sqrt(Math.Max((double)(blur * blur) - (double)(down * down) / 12, 0)) / down;
        if (blur == 0)
        {
            sigma = 0;
        }
        int radius = (int)Math.Ceiling(3f * sigma);
        float reach = radius * down + down;
        IntRect area = IntRect.Rect(
            (int)Math.Floor(r.X - reach),
            (int)Math.Floor(r.Y - reach),
            (int)Math.Ceiling(r.X + r.W + reach),
            (int)Math.Ceiling(r.Y + r.H + reach));
        return new Backdrop { Area = area.Intersect(IntRect.Rect(0, 0, w, h)), Down = down, Sigma = sigma, Radius = radius };
    }

    /// <summary>
    /// ImageBlur returns how an image's area is blurred by blur, the standard
    /// deviation in its pixels (Op.Blur): averaged over squares of Down pixels
    /// a side and blurred as a backdrop is (BackdropOf), within the area, which
    /// it reads as transparent beyond.
    /// </summary>
    public static Backdrop ImageBlur(IntRect area, float blur)
    {
        Backdrop b = BackdropOf(default, blur, 0, 0);
        b.Area = area;
        return b;
    }

    /// <summary>
    /// ImageArea returns the pixels of an image of w×h that src, a rectangle
    /// of them, touches, which a blur of it reads.
    /// </summary>
    public static IntRect ImageArea(Rect src, int w, int h)
    {
        if (src.W < 0)
        {
            (src.X, src.W) = (src.X + src.W, -src.W);
        }
        if (src.H < 0)
        {
            (src.Y, src.H) = (src.Y + src.H, -src.H);
        }
        return IntRect.Rect(
            (int)Math.Floor(src.X),
            (int)Math.Floor(src.Y),
            (int)Math.Ceiling(src.X + src.W),
            (int)Math.Ceiling(src.Y + src.H)).Intersect(IntRect.Rect(0, 0, w, h));
    }

    /// <summary>
    /// BlurWeight returns the weight of the texel i texels away in a blur of
    /// standard deviation sigma, before the weights are divided by their sum.
    /// </summary>
    public static float BlurWeight(int i, float sigma)
    {
        if (sigma <= 0)
        {
            return 1;
        }
        float x = i;
        return (float)Math.Exp(-(x * x) / (2 * sigma * sigma));
    }

    /// <summary>
    /// SDRoundRect returns the signed distance from (px, py) to the edge of
    /// the rounded rectangle r with radii (fitted), negative inside, as the
    /// shaders' sdRoundRect.
    /// </summary>
    public static float SDRoundRect(Rect r, Vector4 radii, float px, float py)
    {
        float hx = r.W / 2, hy = r.H / 2;
        float qx = px - r.X - hx, qy = py - r.Y - hy;
        float rad;
        if (qx < 0 && qy < 0)
        {
            rad = radii.X;
        }
        else if (qx >= 0 && qy < 0)
        {
            rad = radii.Y;
        }
        else if (qx >= 0)
        {
            rad = radii.Z;
        }
        else
        {
            rad = radii.W;
        }
        float ax = AbsF(qx) - hx + rad, ay = AbsF(qy) - hy + rad;
        float mx = MathF.Max(ax, 0), my = MathF.Max(ay, 0);
        return (float)Math.Sqrt(mx * mx + my * my) + MathF.Min(MathF.Max(ax, ay), 0) - rad;
    }

    internal static float AbsF(float v) => v < 0 ? -v : v;
}

/// <summary>
/// BackdropImage is a backdrop as the CPU renderer computes it: W×H texels
/// of premultiplied RGBA, each channel a byte over 255, as a texture
/// reads. Go embeds Backdrop; the port holds its fields directly.
/// </summary>
public class BackdropImage
{
    public IntRect Area;
    public int Down;
    public float Sigma;
    public int Radius;

    /// <summary>Transform maps local sampling coordinates to the frame.</summary>
    public Affine Transform;
    public int W;
    public int H;
    public float[] Pix = [];

    /// <summary>
    /// Sample returns the backdrop at (x, y), in the frame's pixels,
    /// premultiplied RGB, filtered bilinearly from its texels and clamped to
    /// its edges, as the shaders' sampleBackdrop.
    /// </summary>
    public Vector3 Sample(float x, float y)
    {
        (x, y) = Transform.Point(x, y);
        float k = Down;
        float u = (x - Area.Min.X) / k - 0.5f;
        float v = (y - Area.Min.Y) / k - 0.5f;
        float fu = (float)Math.Floor(u), fv = (float)Math.Floor(v);
        float tx = u - fu, ty = v - fv;
        int x0 = Math.Min(Math.Max((int)fu, 0), W - 1), y0 = Math.Min(Math.Max((int)fv, 0), H - 1);
        int x1 = Math.Min(Math.Max((int)fu + 1, 0), W - 1), y1 = Math.Min(Math.Max((int)fv + 1, 0), H - 1);
        int i00 = 4 * (y0 * W + x0), i10 = 4 * (y0 * W + x1);
        int i01 = 4 * (y1 * W + x0), i11 = 4 * (y1 * W + x1);
        Vector3 c = default;
        c.X = Sample1(i00, i10, i01, i11, tx, ty, 0);
        c.Y = Sample1(i00, i10, i01, i11, tx, ty, 1);
        c.Z = Sample1(i00, i10, i01, i11, tx, ty, 2);
        return c;
    }

    float Sample1(int i00, int i10, int i01, int i11, float tx, float ty, int i)
    {
        float top = Pix[i00 + i] * (1 - tx) + Pix[i10 + i] * tx;
        float bot = Pix[i01 + i] * (1 - tx) + Pix[i11 + i] * tx;
        return top * (1 - ty) + bot * ty;
    }
}
