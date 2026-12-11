// Ported from MyGo (MIT), internal/scene/scene.go.

using System.Numerics;

namespace Luno.Core;

/// <summary>
/// Color is a straight (not premultiplied) sRGB color.
/// </summary>
public struct Color : IEquatable<Color>
{
    public byte R;
    public byte G;
    public byte B;
    public byte A;

    public Color(byte r, byte g, byte b, byte a = 255) { R = r; G = g; B = b; A = a; }

    public static Color Transparent => new(0, 0, 0, 0);
    public static Color White => new(255, 255, 255, 255);
    public static Color Black => new(0, 0, 0, 255);

    /// <summary>Creates an opaque (or custom-alpha) color from a 24-bit <c>0xRRGGBB</c> hex value.</summary>
    public static Color Hex(uint rgb, byte alpha = 255) =>
        new((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF), alpha);

    /// <summary>Creates a color from a 32-bit <c>0xRRGGBBAA</c> hex value.</summary>
    public static Color HexRgba(uint rgba) =>
        new((byte)((rgba >> 24) & 0xFF), (byte)((rgba >> 16) & 0xFF), (byte)((rgba >> 8) & 0xFF), (byte)(rgba & 0xFF));

    /// <summary>Returns a copy of this color with the specified byte alpha (0–255).</summary>
    public Color WithAlpha(byte alpha) => new(R, G, B, alpha);

    /// <summary>Returns a copy of this color with alpha scaled to the normalized opacity (0.0–1.0).</summary>
    public Color WithAlpha(float opacity) =>
        new(R, G, B, (byte)Math.Clamp((int)MathF.Round(opacity * 255f), 0, 255));

    /// <summary>
    /// Premul returns the color premultiplied by its alpha, with every component
    /// between 0 and 1, times opacity.
    /// </summary>
    public Vector4 Premul(float opacity)
    {
        float a = A / 255f * opacity;
        return new Vector4(R / 255f * a, G / 255f * a, B / 255f * a, a);
    }

    public bool Equals(Color o) => R == o.R && G == o.G && B == o.B && A == o.A;
    public override bool Equals(object? o) => o is Color c && Equals(c);
    public override int GetHashCode() => HashCode.Combine(R, G, B, A);
    public override string ToString() => $"Color{{R: {R}, G: {G}, B: {B}, A: {A}}}";
    public static bool operator ==(Color a, Color b) => a.Equals(b);
    public static bool operator !=(Color a, Color b) => !a.Equals(b);
}
