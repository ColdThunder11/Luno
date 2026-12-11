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

    public Color(byte r, byte g, byte b, byte a) { R = r; G = g; B = b; A = a; }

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
