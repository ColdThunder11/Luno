// Package scene is the display list the ui package paints a frame into and
// the renderers draw: rounded rectangles with borders and gradients, box
// shadows, glyphs from a shared atlas, images, effects and clips, in paint
// order.
// Geometry is in device pixels with the origin at the top-left corner.
//
// Colors and corner radii use Vector4. The display lists are reused each frame.


using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Luno.Core;

namespace Luno.Scene;

/// <summary>
/// WideColors are the colors outside the sRGB gamut of an op or a glyph
/// (see Op.Wide): straight RGBA with sRGB-encoded components beyond 0 to 1
/// (extended sRGB), for those of Color, Color2 and BorderColor a Set bit
/// names, of which a glyph has only Color, times its opacity.
/// </summary>
public struct WideColors : IEquatable<WideColors>
{
    public Vector4 Color;
    public Vector4 Color2;
    public Vector4 Border;
    public WideSet Set;

    public bool Equals(WideColors o) => Color == o.Color && Color2 == o.Color2 && Border == o.Border && Set == o.Set;
    public override bool Equals(object? o) => o is WideColors w && Equals(w);
    public override int GetHashCode() => HashCode.Combine(Color, Color2, Border, Set);
    public static bool operator ==(WideColors a, WideColors b) => a.Equals(b);
    public static bool operator !=(WideColors a, WideColors b) => !a.Equals(b);
}

/// <summary>WideSet says which colors of WideColors replace those of the op.</summary>
[Flags]
public enum WideSet : byte
{
    Color = 1 << 0,
    Color2 = 1 << 1,
    Border = 1 << 2,
}

/// <summary>Kind is the kind of an Op.</summary>
public enum OpKind : byte
{
    /// <summary>
    /// OpFill paints a rounded rectangle with Color, or the Paint of Color
    /// and Color2, and, where Border is positive, a border of BorderColor
    /// inside its edges, dashed or not.
    /// </summary>
    Fill = 0,
    /// <summary>
    /// OpShadow paints the blurred shadow of a rounded rectangle: Rect and
    /// Radii are the shadow's box, already offset and spread, Blur its blur
    /// radius and Color its color. Unless Cast is empty, the shadow shows
    /// only outside it, the box casting the shadow, as CSS's box-shadow
    /// does. An Inset shadow shows only inside Cast instead, where Rect,
    /// the hole it leaves, blurred, does not cover it, as CSS's box-shadow:
    /// inset does; Rect may then be empty, which leaves no hole.
    /// </summary>
    Shadow = 1,
    /// <summary>
    /// OpGlyphs paints Glyphs[Start] to Glyphs[End]. With a gradient Paint,
    /// its mask glyphs take the gradient from Color to Color2, times
    /// Opacity, instead of their own colors.
    /// </summary>
    Glyphs = 2,
    /// <summary>
    /// OpImage paints Src of Image into Rect, clipped to Radii, with
    /// Opacity, in shades of gray if Grayscale, tinted by Color unless it
    /// is zero (its pixels times its straight color and alpha). A negative
    /// Src.W or Src.H flips the image along that axis, Src.X or Src.Y then
    /// being its right or bottom edge; nothing outside Src shows.
    /// </summary>
    Image = 3,
    /// <summary>
    /// OpPushClip clips the following ops to Rect with Radii, intersected
    /// with the clip in effect, until the matching OpPopClip. Unless
    /// PaintSolid, the alpha of its Paint, a gradient of Color and Color2
    /// or of Stops as an OpFill's, masks what it clips too, as CSS's
    /// mask-image does; so does, with Image, the alpha of Image's Src
    /// drawn over Rect, as OpImage draws it: a coverage mask, as a path's
    /// (ClipShape.Masks).
    /// </summary>
    PushClip = 4,
    /// <summary>OpPopClip restores the clip in effect before the matching OpPushClip.</summary>
    PopClip = 5,
    /// <summary>
    /// OpEffect paints the rounded rectangle Rect with Radii with an effect,
    /// Scene.Effects[Start]: shaders of a package outside the renderers (see
    /// Effect), with Opacity; or, for a shader's effect, mask glyphs, which
    /// Rect then holds (EffectOp.Glyphs).
    /// </summary>
    Effect = 6,
    /// <summary>
    /// OpHole makes the rounded rectangle Rect with Radii transparent,
    /// within the clip: what the ops before it painted there is gone, and
    /// what lies under the frame shows through.
    /// The ops after it paint over it as over any transparent pixels. Below
    /// full Opacity, what the ops before it painted fades by Opacity
    /// instead, so what shows through blends over it.
    /// </summary>
    Hole = 7,
}

/// <summary>
/// Op is one drawing operation. Which fields matter depends on Kind.
/// </summary>
public partial struct Op : IEquatable<Op>
{
    public OpKind Kind;
    public Rect Rect;

    /// <summary>
    /// Transform maps this operation's geometry to frame pixels. Clips
    /// retain the transform with which they were pushed.
    /// </summary>
    public Affine Transform;

    /// <summary>
    /// Radii are the corner radii: top-left, top-right, bottom-right and
    /// bottom-left.
    /// </summary>
    public Vector4 Radii;

    /// <summary>
    /// Continuous curves the rounded corners of Rect, and of Cast, the way
    /// Apple draws them (Core Animation's continuous corner curve, SwiftUI's
    /// rounded rectangles): the curve starts further from the corner and
    /// bends gradually, instead of as a quarter circle. Corners that are
    /// round in both directions, as a circle's, stay circular. Only the
    /// renderers of macOS draw them, the CPU's and Metal's.
    /// </summary>
    public bool Continuous;

    public Color Color;

    /// <summary>Paint, unless PaintSolid, fills with Color and Color2 as Gradient says.</summary>
    public Paint Paint;
    public Color Color2;

    /// <summary>
    /// Wide, unless 0, is 1 + the index in Scene.Wide of the op's colors
    /// outside the sRGB gamut, which the renderers drawing a wide gamut
    /// draw in place of Color, Color2 and BorderColor; those hold the
    /// nearest sRGB colors, which every other renderer draws. It fits in
    /// the room the fields around it leave.
    /// </summary>
    public ushort Wide;
    public Vector4 Gradient;

    /// <summary>
    /// Border holds the widths of the border on the top, right, bottom and
    /// left; Dashed dashes it.
    /// </summary>
    public Vector4 Border;
    public Color BorderColor;
    public bool Dashed;

    /// <summary>
    /// BorderPaint paints an OpFill's border with Paint, its gradient of
    /// stops (Paint.HasStops), times BorderColor (opaque white for the
    /// gradient as it is), and its inside with plain Color.
    /// </summary>
    public bool BorderPaint;

    /// <summary>Inset makes an OpShadow an inner shadow.</summary>
    public bool Inset;

    /// <summary>
    /// Blur is an OpShadow's blur, and an OpImage's: the standard deviation
    /// of a Gaussian blur of the image's Src, in its pixels, before it is
    /// drawn, transparent beyond Src, as CSS's filter: blur() is. Large
    /// blurs are computed at a fraction of the size, as backdrops' are
    /// (BackdropOf).
    /// </summary>
    public float Blur;

    /// <summary>Cast is the box casting an OpShadow, with CastRadii.</summary>
    public Rect Cast;
    public Vector4 CastRadii;

    public int Start;
    public int End;

    /// <summary>
    /// Stops are a gradient's colors with stops (PaintLinearStops and the
    /// others), Scene.Stops[Stops.X] to Scene.Stops[Stops.Y].
    /// </summary>
    public IntPoint Stops;

    public Image? Image;
    public Rect Src;
    public bool Grayscale;

    /// <summary>
    /// Pixelated samples an OpImage's nearest pixel, as pixel art draws,
    /// where it would interpolate between pixels.
    /// </summary>
    public bool Pixelated;

    /// <summary>Opacity multiplies the op's colors; 0 means 1.</summary>
    public float Opacity;

    public bool Equals(Op o) =>
        Kind == o.Kind && Rect == o.Rect && Transform == o.Transform && Radii == o.Radii &&
        Continuous == o.Continuous && Color == o.Color && Paint == o.Paint && Color2 == o.Color2 &&
        Wide == o.Wide && Gradient == o.Gradient && Border == o.Border && BorderColor == o.BorderColor &&
        Dashed == o.Dashed && BorderPaint == o.BorderPaint && Inset == o.Inset && Blur == o.Blur &&
        Cast == o.Cast && CastRadii == o.CastRadii && Start == o.Start && End == o.End &&
        Stops == o.Stops && ReferenceEquals(Image, o.Image) && Src == o.Src &&
        Grayscale == o.Grayscale && Pixelated == o.Pixelated && Opacity == o.Opacity;

    public override bool Equals(object? o) => o is Op op && Equals(op);
    public override int GetHashCode() => HashCode.Combine(Kind, Rect, Color, Start, End);
    public static bool operator ==(Op a, Op b) => a.Equals(b);
    public static bool operator !=(Op a, Op b) => !a.Equals(b);
}

/// <summary>
/// Paint is what fills an OpFill besides plain Color, or the masks of an
/// OpGlyphs (gradients only).
/// </summary>
public enum Paint : byte
{
    Solid = 0,
    /// <summary>
    /// PaintLinear is a linear gradient from Color at (Gradient[0],
    /// Gradient[1]) to Color2 at (Gradient[2], Gradient[3]), mixed in sRGB;
    /// PaintOklab mixes them in Oklab. Both mix premultiplied colors, as
    /// CSS does.
    /// </summary>
    Linear = 1,
    Oklab = 2,
    /// <summary>
    /// PaintStripes draws stripes of Color over Color2: Gradient holds the
    /// unit vector across the stripes, their width and their period, from
    /// the top-left corner of Rect.
    /// </summary>
    Stripes = 3,
    /// <summary>
    /// PaintLinearStops is a linear gradient of the op's Stops, from
    /// (Gradient[0], Gradient[1]) at 0 to (Gradient[2], Gradient[3]) at 1,
    /// mixed in sRGB; PaintLinearStopsOklab mixes them in Oklab.
    /// </summary>
    LinearStops = 4,
    LinearStopsOklab = 5,
    /// <summary>
    /// PaintConic is a conic gradient of the op's Stops around
    /// (Gradient[0], Gradient[1]), from 0 at the angle Gradient[2], in
    /// radians clockwise from upwards, to 1 a turn later, mixed in sRGB, as
    /// CSS's conic-gradient() is; PaintConicOklab mixes them in Oklab.
    /// </summary>
    Conic = 6,
    ConicOklab = 7,
    /// <summary>
    /// PaintRadial is a radial gradient of the op's Stops from (Gradient[0],
    /// Gradient[1]) at 0 to a circle of radius Gradient[2] around it at 1,
    /// mixed in sRGB, as CSS's radial-gradient() is; PaintRadialOklab mixes
    /// them in Oklab.
    /// </summary>
    Radial = 8,
    RadialOklab = 9,
}

/// <summary>HasStops reports whether paint takes its colors from the op's Stops.</summary>
public static class PaintExtensions
{
    public static bool HasStops(this Paint p) => p >= Paint.LinearStops && p <= Paint.RadialOklab;
}

/// <summary>
/// Stop is a color of a gradient with stops (Op.Stops), at a place along
/// it from 0 to 1. A gradient shows its first color before its first stop
/// and its last after its last, and mixes premultiplied colors between, as
/// CSS does; stops in order, at most MaxStops of them.
/// </summary>
public struct Stop : IEquatable<Stop>
{
    public Color Color;
    public float At;

    public Stop(Color color, float at) { Color = color; At = at; }

    public bool Equals(Stop o) => Color == o.Color && At == o.At;
    public override bool Equals(object? o) => o is Stop s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(Color, At);
    public static bool operator ==(Stop a, Stop b) => a.Equals(b);
    public static bool operator !=(Stop a, Stop b) => !a.Equals(b);
}

/// <summary>
/// Glyph is a glyph mask or color glyph copied from an atlas into a frame.
/// </summary>
public struct Glyph : IEquatable<Glyph>
{
    /// <summary>Transform is applied before its Op's transform, for inline text.</summary>
    public Affine Transform;

    /// <summary>X, Y, W and H place the glyph's bitmap, in device pixels.</summary>
    public float X;
    public float Y;
    public float W;
    public float H;

    /// <summary>U, V, UW and VH are the bitmap's rectangle in its atlas.</summary>
    public ushort U;
    public ushort V;
    public ushort UW;
    public ushort VH;

    /// <summary>Color tints mask glyphs; color glyphs take its alpha only.</summary>
    public Color Color;

    /// <summary>
    /// Wide, unless 0, is 1 + the index in Scene.Wide of the glyph's
    /// color outside the sRGB gamut, as Op.Wide.
    /// </summary>
    public ushort Wide;

    /// <summary>
    /// Colored glyphs come from Scene.ColorAtlas, the others from
    /// Scene.MaskAtlas.
    /// </summary>
    public bool Colored;

    /// <summary>
    /// Subpixel glyphs come from Scene.ColorAtlas too, but hold the
    /// coverage of the red, green and blue subpixels of each pixel
    /// (ClearType), each blending its channel of Color.
    /// </summary>
    public bool Subpixel;

    /// <summary>
    /// Thin glyphs, of fonts too thin for antialiasing such as Courier New,
    /// take half more contrast whatever their color (see TextCoverage), as
    /// Direct2D gives them.
    /// </summary>
    public bool Thin;

    public bool Equals(Glyph o) =>
        Transform == o.Transform && X == o.X && Y == o.Y && W == o.W && H == o.H &&
        U == o.U && V == o.V && UW == o.UW && VH == o.VH && Color == o.Color &&
        Wide == o.Wide && Colored == o.Colored && Subpixel == o.Subpixel && Thin == o.Thin;

    public override bool Equals(object? o) => o is Glyph g && Equals(g);
    public override int GetHashCode() => HashCode.Combine(Transform, X, Y, W, H, U, V, UW);
    public static bool operator ==(Glyph a, Glyph b) => a.Equals(b);
    public static bool operator !=(Glyph a, Glyph b) => !a.Equals(b);
}

/// <summary>
/// TextParams corrects the coverage of mask and subpixel glyphs for the
/// gamma and contrast text is blended with, as Direct2D does; the zero
/// value leaves it as it is.
/// </summary>
public struct TextParams : IEquatable<TextParams>
{
    /// <summary>
    /// GammaRatios are Direct2D's alpha correction of a gamma (see
    /// GammaRatios).
    /// </summary>
    public Vector4 GammaRatios;

    /// <summary>
    /// Contrast enhances the contrast of mask glyphs, and SubpixelContrast
    /// that of subpixel glyphs, the more the darker their color: DirectWrite's
    /// grayscale enhanced contrast and enhanced contrast.
    /// </summary>
    public float Contrast;
    public float SubpixelContrast;

    public bool Equals(TextParams o) => GammaRatios == o.GammaRatios && Contrast == o.Contrast && SubpixelContrast == o.SubpixelContrast;
    public override bool Equals(object? o) => o is TextParams t && Equals(t);
    public override int GetHashCode() => HashCode.Combine(GammaRatios, Contrast, SubpixelContrast);
    public static bool operator ==(TextParams a, TextParams b) => a.Equals(b);
    public static bool operator !=(TextParams a, TextParams b) => !a.Equals(b);
}

/// <summary>
/// KeptRun is a run of the ops of a scene copied from the one painted
/// before it (Scene.Kept): ops At to At+N of the scene, From to From+N of
/// the other.
/// </summary>
public struct KeptRun : IEquatable<KeptRun>
{
    public int At;
    public int From;
    public int N;

    public KeptRun(int at, int from, int n) { At = at; From = from; N = n; }

    public bool Equals(KeptRun o) => At == o.At && From == o.From && N == o.N;
    public override bool Equals(object? o) => o is KeptRun r && Equals(r);
    public override int GetHashCode() => HashCode.Combine(At, From, N);
}

/// <summary>
/// Scene is a frame's display list.
/// </summary>
public partial class Scene
{
    /// <summary>
    /// MaxStops is how many stops a gradient has at most, which the shaders
    /// loop through.
    /// </summary>
    public const int MaxStops = 32;

    /// <summary>ThinBoost is the contrast Direct2D adds for thin glyphs.</summary>
    public const float ThinBoost = 0.5f;

    /// <summary>
    /// Width and Height of the frame in device pixels; Scale is how many
    /// device pixels a DIP is (0 for 1). Zoom is how much of Scale the
    /// content's zoom makes (0 for 1): the screen's own scale is
    /// Scale/Zoom.
    /// </summary>
    public int Width;
    public int Height;
    public float Scale;
    public float Zoom;

    /// <summary>Clear is the color the frame starts with.</summary>
    public Color Clear;

    /// <summary>
    /// Background is the opaque color the content fills the window with,
    /// or transparent: what the window shows where no frame of its size
    /// shows yet, as while it grows. It draws nothing in the frame.
    /// </summary>
    public Color Background;

    /// <summary>The ops of the frame, in paint order.</summary>
    public List<Op> Ops = [];

    /// <summary>The glyphs the ops paint.</summary>
    public List<Glyph> Glyphs = [];

    /// <summary>Stops holds the stops of gradients (Op.Stops).</summary>
    public List<Stop> Stops = [];

    /// <summary>Effects holds the effects of OpEffect operations.</summary>
    public List<EffectOp> Effects = [];

    /// <summary>
    /// Words holds the words of the effects' uniforms (EffectOp.Uniforms
    /// and WideUniforms), which the frame's painter allocates from
    /// (Painter.EffectWords), kept from frame to frame.
    /// </summary>
    public List<uint> Words = [];

    /// <summary>
    /// Wide holds the colors outside the sRGB gamut of ops and glyphs (see
    /// Op.Wide), and those of the parameters of effects, which no op points
    /// at. Without any, the scene draws the same on every renderer.
    /// </summary>
    public List<WideColors> Wide = [];

    /// <summary>Text corrects the coverage of mask and subpixel glyphs.</summary>
    public TextParams Text;

    /// <summary>
    /// MaskAtlas holds coverage masks (one byte per pixel), ColorAtlas
    /// premultiplied RGBA bitmaps such as emoji, and the coverage of
    /// subpixel glyphs.
    /// </summary>
    public Atlas? MaskAtlas;
    public Atlas? ColorAtlas;

    /// <summary>
    /// Canvases are the canvases (NewCanvas) drawn anew for this frame,
    /// which renderers draw before it, whether it shows them or not, while
    /// the atlases their glyphs point at hold them: a renderer that draws
    /// one later, as one that has not its texture, needs its scene to keep
    /// them (Own).
    /// </summary>
    public List<Image?> Canvases = [];

    /// <summary>
    /// Drawn, unless zero, is the part of a canvas's frame its content
    /// takes, from the top left corner, as an effect's layer made larger
    /// than its content: backdrops end at its edge (BackdropOf), as at the
    /// edge of a canvas of its size, and nothing is drawn beyond it.
    /// </summary>
    public IntPoint Drawn;

    /// <summary>
    /// Frame, unless zero, tells this scene's content from every other
    /// scene's. KeptFrom, unless zero, is the Frame of the scene painted
    /// before it, Kept the runs of its ops copied from that scene's
    /// unchanged, but for where in this scene's lists their glyphs,
    /// stops, effects and wide colors are: what a painter that keeps its
    /// scenes knows, which a Differ compared with that scene trusts rather
    /// than compare the ops again (Differ.Diff).
    /// </summary>
    public ulong Frame;
    public ulong KeptFrom;

    public List<KeptRun> Kept = [];
    internal List<KeptRun> keptSpare = []; // KeepSame's

    // Package-level functions.

    static long _lastFrame;

    /// <summary>NewFrame returns a Frame no scene had (Scene.Frame).</summary>
    public static ulong NewFrame() => (ulong)Interlocked.Increment(ref _lastFrame);

    /// <summary>Uniform returns the widths of a border as wide on every side.</summary>
    public static Vector4 Uniform(float w) => new(w, w, w, w);

    /// <summary>HasBorder reports whether any of the widths is positive.</summary>
    public static bool HasBorder(Vector4 w) => w.X > 0 || w.Y > 0 || w.Z > 0 || w.W > 0;

    /// <summary>
    /// InnerRadii returns the radii of the inner edge of a border of widths w
    /// (top, right, bottom, left) inside a rounded rectangle r with radii,
    /// which FitRadii or Corners already fitted: each corner's less the wider
    /// of its two sides, fitted to the inner rectangle, negative as radii are
    /// for continuous corners.
    /// </summary>
    public static (Rect Inner, Vector4 Radii) InnerRadii(Rect r, Vector4 radii, Vector4 w)
    {
        Rect inner = new Rect(r.X + w.W, r.Y + w.X, r.W - w.Y - w.W, r.H - w.X - w.Z);
        bool continuous = radii.X < 0 || radii.Y < 0 || radii.Z < 0 || radii.W < 0;
        Vector4 outRadii = default;
        outRadii.X = MathF.Max(MathF.Abs(radii.X) - MathF.Max(w.X, w.W), 0); // top-left: top, left
        outRadii.Y = MathF.Max(MathF.Abs(radii.Y) - MathF.Max(w.X, w.Y), 0); // top-right: top, right
        outRadii.Z = MathF.Max(MathF.Abs(radii.Z) - MathF.Max(w.Z, w.Y), 0); // bottom-right: bottom, right
        outRadii.W = MathF.Max(MathF.Abs(radii.W) - MathF.Max(w.Z, w.W), 0); // bottom-left: bottom, left
        return (inner, Corners(inner, outRadii, continuous));
    }

    /// <summary>
    /// FitRadii scales corner radii down so that adjacent ones fit along each
    /// side of r, as CSS does; renderers apply it before drawing.
    /// </summary>
    public static Vector4 FitRadii(Rect r, Vector4 radii)
    {
        float f = 1;
        float s = radii.X + radii.Y;
        if (s > r.W && s > 0) { f = MathF.Min(f, r.W / s); }
        s = radii.W + radii.Z;
        if (s > r.W && s > 0) { f = MathF.Min(f, r.W / s); }
        s = radii.X + radii.W;
        if (s > r.H && s > 0) { f = MathF.Min(f, r.H / s); }
        s = radii.Y + radii.Z;
        if (s > r.H && s > 0) { f = MathF.Min(f, r.H / s); }
        return Vector4.Max(radii * f, Vector4.Zero);
    }

    /// <summary>
    /// Corners returns radii as renderers take them: fitted to r (FitRadii),
    /// and negative for continuous corners.
    /// </summary>
    public static Vector4 Corners(Rect r, Vector4 radii, bool continuous)
    {
        radii = FitRadii(r, radii);
        return continuous ? -radii : radii;
    }

    /// <summary>
    /// GammaRatios returns Direct2D's alpha correction ratios for text blended
    /// at a gamma between 1 and 2.2, as Windows Terminal computes them.
    /// </summary>
    public static Vector4 GammaRatios(float gamma)
    {
        // Microsoft's ratios, for gamma 1.0, 1.1, ... 2.2, divided by 4.
        ReadOnlySpan<float> table =
        [
            0, 0, 0, 0,
            0.0166f, -0.0807f, 0.2227f, -0.0751f,
            0.0350f, -0.1760f, 0.4325f, -0.1370f,
            0.0543f, -0.2821f, 0.6302f, -0.1876f,
            0.0739f, -0.3963f, 0.8167f, -0.2287f,
            0.0933f, -0.5161f, 0.9926f, -0.2616f,
            0.1121f, -0.6395f, 1.1588f, -0.2877f,
            0.1300f, -0.7649f, 1.3159f, -0.3080f,
            0.1469f, -0.8911f, 1.4644f, -0.3234f,
            0.1627f, -1.0170f, 1.6051f, -0.3347f,
            0.1773f, -1.1420f, 1.7385f, -0.3426f,
            0.1908f, -1.2652f, 1.8650f, -0.3476f,
            0.2031f, -1.3864f, 1.9851f, -0.3501f,
        ];
        int i = Math.Min(Math.Max((int)(gamma * 10 + 0.5f), 10), 22) - 10;
        const float norm13 = (float)(65536d / (255d * 255d) * 4d); // float64(0x10000) / (255 * 255) * 4
        const float norm24 = (float)(256d / 255d * 4d);            // float64(0x100) / 255 * 4
        return new Vector4(
            norm13 * table[i * 4 + 0] / 4,
            norm24 * table[i * 4 + 1] / 4,
            norm13 * table[i * 4 + 2] / 4,
            norm24 * table[i * 4 + 3] / 4);
    }

    /// <summary>
    /// TextCoverage corrects the coverage a of a glyph of straight color c, as
    /// Direct2D blends text: it enhances the contrast by contrast, the more the
    /// darker c is, plus boost, and corrects for the gamma of the ratios g.
    /// </summary>
    public static float TextCoverage(float a, Vector3 c, float contrast, float boost, Vector4 g)
    {
        float k = contrast * MathF.Min(MathF.Max(3f - 4f * (0.30f * c.X + 0.59f * c.Y + 0.11f * c.Z), 0f), 1f) + boost;
        a = a * (k + 1) / (a * k + 1);
        float f = 0.25f * c.X + 0.5f * c.Y + 0.25f * c.Z;
        return MathF.Min(MathF.Max(a + a * (1 - a) * ((g.X * f + g.Y) * a + (g.Z * f + g.W)), 0f), 1f);
    }

    /// <summary>
    /// SubpixelCoverage corrects the coverage of each subpixel of a subpixel
    /// glyph of straight color c, as Direct2D blends ClearType text.
    /// </summary>
    public static Vector3 SubpixelCoverage(Vector3 a, Vector3 c, float contrast, float boost, Vector4 g)
    {
        float k = contrast * MathF.Min(MathF.Max(3f - 4f * (0.30f * c.X + 0.59f * c.Y + 0.11f * c.Z), 0f), 1f) + boost;
        Vector3 outA = default;
        for (int i = 0; i < 3; i++)
        {
            float ai = a[i], ci = c[i];
            float v = ai * (k + 1) / (ai * k + 1);
            outA[i] = MathF.Min(MathF.Max(v + v * (1 - v) * ((g.X * ci + g.Y) * v + (g.Z * ci + g.W)), 0f), 1f);
        }
        return outA;
    }

    /// <summary>
    /// NewCanvas returns a w×h image that renderers draw from a scene of its
    /// own, cleared to transparent: render to texture.
    /// </summary>
    public static Image NewCanvas(int w, int h)
    {
        var scene = new Scene { Width = w, Height = h, Scale = 1 };
        return new Image((ulong)Interlocked.Increment(ref _lastImageID)) { _version = 1, W = w, H = h, Scene = scene };
    }

    /// <summary>
    /// NewImage expects premultiplied RGBA rows. Callers convert other formats first.
    /// </summary>
    public static Image NewImage(Rgba img)
    {
        IntRect b = img.Rect;
        Rgba rgba = img;
        if (rgba.Stride != 4 * b.Dx() || b.Min.X != 0 || b.Min.Y != 0)
        {
            // draw.Draw(rgba, rgba.Bounds(), img, b.Min, draw.Src): the
            // picture over tight rows, from its top left corner.
            rgba = Rgba.New(IntRect.Rect(0, 0, b.Dx(), b.Dy()));
            for (int y = 0; y < b.Dy(); y++)
            {
                Array.Copy(img.Pix, (b.Min.Y + y) * img.Stride + 4 * b.Min.X, rgba.Pix, y * rgba.Stride, 4 * b.Dx());
            }
        }
        return new Image((ulong)Interlocked.Increment(ref _lastImageID)) { _version = 1, W = b.Dx(), H = b.Dy(), Pix = rgba.Pix };
    }

    /// <summary>NewImageRGBA wraps premultiplied RGBA pixels of a w×h bitmap.</summary>
    public static Image NewImageRGBA(int w, int h, byte[]? pix)
    {
        return new Image((ulong)Interlocked.Increment(ref _lastImageID)) { _version = 1, W = w, H = h, Pix = pix };
    }

    static long _lastImageID;

    // Instance members.

    /// <summary>
    /// Keep notes that ops at to at+n of s are ops from to from+n of the scene
    /// painted before it, unchanged (Scene.Kept), joining the run before when
    /// it continues it.
    /// </summary>
    public void Keep(int at, int from, int n)
    {
        if (n <= 0)
        {
            return;
        }
        if (Kept.Count > 0)
        {
            ref KeptRun r = ref CollectionsMarshal.AsSpan(Kept)[Kept.Count - 1];
            if (r.At + r.N == at && r.From + r.N == from)
            {
                r.N += n;
                return;
            }
        }
        Kept.Add(new KeptRun(at, from, n));
    }

    /// <summary>
    /// Unkeep forgets the runs of ops from at on (Scene.Kept), as their ops
    /// change after they were copied.
    /// </summary>
    public void Unkeep(int at)
    {
        while (Kept.Count > 0)
        {
            ref KeptRun r = ref CollectionsMarshal.AsSpan(Kept)[Kept.Count - 1];
            if (r.At >= at)
            {
                Kept.RemoveAt(Kept.Count - 1);
                continue;
            }
            if (r.At + r.N > at)
            {
                r.N = at - r.At;
            }
            return;
        }
    }

    /// <summary>
    /// BackdropOf is BackdropOf in s, a frame of w×h pixels, ending at the edge
    /// of the part Drawn says.
    /// </summary>
    public Backdrop BackdropOf(Rect r, float blur, int w, int h)
    {
        if (Drawn.X != 0 || Drawn.Y != 0)
        {
            w = Math.Min(w, Drawn.X);
            h = Math.Min(h, Drawn.Y);
        }
        return Backdrop.BackdropOf(r, blur, w, h);
    }

    /// <summary>
    /// EachCanvas calls fn with the canvases the scene draws anew or shows,
    /// each once, those a canvas shows before it.
    /// </summary>
    public void EachCanvas(Action<Image> fn)
    {
        var seen = new HashSet<Image>();
        foreach (Image? c in Canvases)
        {
            VisitCanvas(seen, fn, c);
        }
        EachShown(seen, fn);
    }

    static void VisitCanvas(HashSet<Image> seen, Action<Image> fn, Image? c)
    {
        if (c == null || c.Scene == null || seen.Contains(c))
        {
            return;
        }
        seen.Add(c);
        c.Scene.EachShown(seen, fn);
        fn(c);
    }

    /// <summary>
    /// eachShown calls fn with the canvases the scene's images show, and its
    /// shaders read.
    /// </summary>
    void EachShown(HashSet<Image> seen, Action<Image> fn)
    {
        foreach (Op op in Ops)
        {
            if (op.Kind == OpKind.Image && op.Image != null && op.Image.Scene != null)
            {
                VisitCanvas(seen, fn, op.Image);
            }
        }
        foreach (EffectOp fx in Effects)
        {
            for (int j = 0; j < 4; j++)
            {
                var img = fx.Images[j];
                if (img != null && img.Scene != null)
                {
                    VisitCanvas(seen, fn, img);
                }
            }
        }
    }

    /// <summary>Reset empties the scene for another frame, keeping its storage.</summary>
    public void Reset(int width, int height, Color color)
    {
        Width = width;
        Height = height;
        Clear = color;
        Drawn = default;
        // Ops and effects can keep images and effect resources alive beyond
        // the end of the shorter list the next frame paints. An op's Image is
        // its one pointer (TestOpPointers): let go of rather than all of the
        // ops cleared, most of which hold none, and which the next frame
        // paints over.
        var ops = CollectionsMarshal.AsSpan(Ops);
        for (int i = 0; i < ops.Length; i++)
        {
            ops[i].Image = null;
        }
        Ops.Clear();
        Glyphs.Clear();
        Stops.Clear();
        Effects.Clear();
        Wide.Clear();
        Words.Clear();
        Canvases.Clear();
        Frame = 0;
        KeptFrom = 0;
        Kept.Clear();
    }

    /// <summary>
    /// SwapStorage exchanges all backing lists and frame state with <paramref name="other"/> in O(1),
    /// enabling zero-copy double-buffering even when callers reuse a single <see cref="Scene"/> instance.
    /// </summary>
    public void SwapStorage(Scene other)
    {
        (Width, other.Width) = (other.Width, Width);
        (Height, other.Height) = (other.Height, Height);
        (Scale, other.Scale) = (other.Scale, Scale);
        (Zoom, other.Zoom) = (other.Zoom, Zoom);
        (Clear, other.Clear) = (other.Clear, Clear);
        (Background, other.Background) = (other.Background, Background);
        (Ops, other.Ops) = (other.Ops, Ops);
        (Glyphs, other.Glyphs) = (other.Glyphs, Glyphs);
        (Stops, other.Stops) = (other.Stops, Stops);
        (Effects, other.Effects) = (other.Effects, Effects);
        (Words, other.Words) = (other.Words, Words);
        (Wide, other.Wide) = (other.Wide, Wide);
        (Text, other.Text) = (other.Text, Text);
        (MaskAtlas, other.MaskAtlas) = (other.MaskAtlas, MaskAtlas);
        (ColorAtlas, other.ColorAtlas) = (other.ColorAtlas, ColorAtlas);
        (Canvases, other.Canvases) = (other.Canvases, Canvases);
        (Drawn, other.Drawn) = (other.Drawn, Drawn);
        (Frame, other.Frame) = (other.Frame, Frame);
        (KeptFrom, other.KeptFrom) = (other.KeptFrom, KeptFrom);
        (Kept, other.Kept) = (other.Kept, Kept);
        (keptSpare, other.keptSpare) = (other.keptSpare, keptSpare);
    }

    /// <summary>
    /// CopyTo copies the scene's fields into dst for use by TranslationFolder.
    /// </summary>
    internal void CopyTo(Scene dst)
    {
        dst.Width = Width;
        dst.Height = Height;
        dst.Scale = Scale;
        dst.Zoom = Zoom;
        dst.Clear = Clear;
        dst.Background = Background;
        dst.Ops = Ops;
        dst.Glyphs = Glyphs;
        dst.Stops = Stops;
        dst.Effects = Effects;
        dst.Words = Words;
        dst.Wide = Wide;
        dst.Text = Text;
        dst.MaskAtlas = MaskAtlas;
        dst.ColorAtlas = ColorAtlas;
        dst.Canvases = Canvases;
        dst.Drawn = Drawn;
        dst.Frame = Frame;
        dst.KeptFrom = KeptFrom;
        dst.Kept = Kept;
        dst.keptSpare = keptSpare;
    }
}

/// <summary>
/// Image is a bitmap a scene draws. Renderers keep a texture per image and
/// upload it again when its version changes.
/// </summary>
public class Image
{
    internal readonly ulong _id;
    internal ulong _version;

    /// <summary>An image without an id of its own.</summary>
    public Image() { }

    internal Image(ulong id) { _id = id; }

    /// <summary>
    /// W and H are the size in pixels; Pix holds premultiplied RGBA rows of
    /// 4*W bytes. The array may be longer than 4*W*H, kept from a larger
    /// size (Resize): the image is its first 4*W*H bytes.
    /// </summary>
    public int W;
    public int H;
    public byte[]? Pix;

    /// <summary>
    /// Scene, in a canvas (NewCanvas), is what the image shows: renderers
    /// draw it into the image's texture whenever the version changes,
    /// rather than upload Pix, which the CPU renderer draws it into, and
    /// PixVersion is the version Pix holds.
    /// </summary>
    public Scene? Scene;
    public ulong PixVersion;

    /// <summary>
    /// Transient marks a canvas drawn anew in every frame that shows it,
    /// as an element's effect layer: renderers free its texture once
    /// frames stop drawing it, without waiting for garbage collection.
    /// </summary>
    public bool Transient;

    /// <summary>
    /// Restore re-creates Pix when a renderer needs the pixels after an
    /// owner dropped them, to upload or to draw them again, and Dropped
    /// runs after a renderer uploaded them, to drop them again. Both are
    /// nil for images that keep their pixels.
    /// </summary>
    public Func<byte[]>? Restore;
    public Action? Dropped;

    /// <summary>
    /// GPU, for an image something draws on the GPU (native.Texture),
    /// gives GPU renderers a texture of their own showing its pixels with
    /// no copy, which they make again as Version changes. A renderer it
    /// gives none, as the CPU renderer, draws the pixels Restore reads. An
    /// interface its owner implements, so that renderers link no code of
    /// it.
    /// </summary>
    public IGpuSource? GPU;

    /// <summary>
    /// Surface, unless nil, is a frame of video that renderers sample where
    /// a decoder left it, rather than upload Pix (see Surface); Restore
    /// converts it for those that need Pix.
    /// </summary>
    public Surface? Surface;

    /// <summary>ID identifies the image for texture caches.</summary>
    public ulong ID() => _id;

    /// <summary>Version changes whenever the pixels change.</summary>
    public ulong Version() => _version;

    /// <summary>Changed records that Pix was modified.</summary>
    public void Changed() { _version++; }

    /// <summary>
    /// Pixels returns the pixels a renderer uploads or draws, re-creating them
    /// from Restore when an owner dropped them. The pixels stay then, until
    /// the owner drops them again or a renderer's upload does (Uploaded).
    /// </summary>
    public byte[]? Pixels()
    {
        if (Pix == null && Restore != null)
        {
            Pix = Restore();
        }
        return Pix;
    }

    /// <summary>
    /// Uploaded tells that a renderer uploaded the pixels, which an owner may
    /// drop again.
    /// </summary>
    public void Uploaded()
    {
        Dropped?.Invoke();
    }

    /// <summary>
    /// Resize keeps the image's texture-cache identity while changing its size.
    /// Renderers replace the backing texture on a size change, so an animated
    /// clip does not leave a new texture in the cache on every frame.
    ///
    /// It reuses the pixels' memory where they fit, unless they take up less
    /// than a quarter of it: an image that shrank much doesn't keep its
    /// largest size, as a clip mask that turned would (#1407).
    /// </summary>
    public void Resize(int w, int h)
    {
        W = w;
        H = h;
        int n = 4 * w * h;
        if (Scene != null && Pix == null)
        {
            // A canvas no renderer drew in memory: its pixels are made when
            // one does.
        }
        else if (Pix != null && Pix.Length >= n && n >= Pix.Length / 4)
        {
            // m.Pix = m.Pix[:n]: the same memory, resized in place.
        }
        else
        {
            Pix = new byte[n];
        }
        Changed();
    }
}

/// <summary>
/// IGpuSource gives renderers a texture showing an image that something
/// draws on the GPU (Image.GPU).
/// </summary>
public interface IGpuSource
{
    /// <summary>
    /// GPUTexture returns a new texture of device, of the API api, that
    /// shows the image's pixels now, which the renderer owns, or 0 where it
    /// has none for api: the renderer then draws the image's pixels.
    /// </summary>
    nint GPUTexture(GpuApi api, nint device);
}

/// <summary>GpuApi names the API of a GPU renderer, for a IGpuSource.</summary>
public enum GpuApi : byte
{
    /// <summary>Vulkan: device is a VkDevice, the texture a VkImageView.</summary>
    Vulkan = 1,
    /// <summary>WebGL2: device is 0, in the renderer's context; the texture is a WebGL texture handle.</summary>
    WebGL2 = 2,
}
