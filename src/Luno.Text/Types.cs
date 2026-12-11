// Ported in spirit from MyGo (MIT), internal/text/engine.go & layout.go.
// Core platform-independent text styles, fonts, shaped runs, and bitmaps.

using Luno.Core;

namespace Luno.Text;

public enum TextAlign : byte
{
    Start = 0,
    Center = 1,
    End = 2,
}

public enum FontWeight : ushort
{
    Thin = 100,
    ExtraLight = 200,
    Light = 300,
    Regular = 400,
    Medium = 500,
    SemiBold = 600,
    Bold = 700,
    ExtraBold = 800,
    Black = 900,
}

/// <summary>Typography parameters controlling shaping and line breaking.</summary>
public readonly record struct TextStyle(
    string Family = "system-ui",
    float Size = 14f,
    FontWeight Weight = FontWeight.Regular,
    bool Italic = false,
    float LineHeight = 0f,
    float LetterSpacing = 0f,
    string Lang = "")
{
    public string Family { get; init; } = string.IsNullOrEmpty(Family) ? "system-ui" : Family;
    public float Size { get; init; } = Size > 0f ? Size : 14f;
    public FontWeight Weight { get; init; } = Weight == 0 ? FontWeight.Regular : Weight;
}

/// <summary>An optional inline style override for a rune range ending at <see cref="End"/>.</summary>
public readonly record struct TextSpan(
    int End,
    string? Family = null,
    float Size = 0f,
    FontWeight Weight = 0,
    bool? Italic = null,
    Color? Color = null);

/// <summary>A resolved native font face at a specific DIP em size.</summary>
public sealed class Font
{
    public float Size { get; }
    public float Ascent { get; }
    public float Descent { get; }
    public float LineGap { get; }
    public nint NativeHandle { get; }
    public bool IsColor { get; }
    public bool IsThin { get; }
    public float UnderlineTop { get; }
    public float UnderlineThickness { get; }
    public float StrikeTop { get; }
    public float StrikeThickness { get; }
    public float CapHeight { get; }

    public float DefaultLineHeight => Ascent + Descent + LineGap;

    public Font(
        float size,
        float ascent,
        float descent,
        float lineGap,
        nint nativeHandle,
        bool isColor = false,
        bool isThin = false,
        float underlineTop = 0f,
        float underlineThickness = 1f,
        float strikeTop = 0f,
        float strikeThickness = 1f,
        float capHeight = 0f)
    {
        Size = size;
        Ascent = ascent;
        Descent = descent;
        LineGap = lineGap;
        NativeHandle = nativeHandle;
        IsColor = isColor;
        IsThin = isThin;
        UnderlineTop = underlineTop;
        UnderlineThickness = underlineThickness;
        StrikeTop = strikeTop;
        StrikeThickness = strikeThickness;
        CapHeight = capHeight;
    }
}

/// <summary>One positioned glyph produced by shaping, in DIPs relative to the line's baseline origin.</summary>
public struct ShapedGlyph
{
    public Font Font;
    public uint GlyphId;
    public float X;
    public float Y;
    public float Advance;
    /// <summary>Start index in UTF-16 code units (or string index) of the cluster this glyph belongs to.</summary>
    public int Cluster;
    public bool IsRtl;
}

/// <summary>A visual run of glyphs sharing a single font and direction.</summary>
public sealed class ShapedRun(Font font, int start, int end, ShapedGlyph[] glyphs)
{
    public Font Font { get; } = font;
    public int Start { get; } = start;
    public int End { get; } = end;
    public ShapedGlyph[] Glyphs { get; } = glyphs;
}

/// <summary>One shaped line within a paragraph.</summary>
public sealed class ShapedLine(int start, int end, ShapedRun[] runs, float width)
{
    public int Start { get; } = start;
    public int End { get; } = end;
    public ShapedRun[] Runs { get; } = runs;
    public float Width { get; } = width;
}

/// <summary>A rasterized glyph bitmap in device pixels relative to the glyph origin (Y down).</summary>
public readonly struct GlyphBitmap(int left, int top, int width, int height, byte[] pixels, bool isColor = false, bool isSubpixel = false)
{
    public readonly int Left = left;
    public readonly int Top = top;
    public readonly int Width = width;
    public readonly int Height = height;
    public readonly byte[] Pixels = pixels;
    public readonly bool IsColor = isColor;
    public readonly bool IsSubpixel = isSubpixel;

    public bool IsEmpty => Width <= 0 || Height <= 0 || Pixels is null || Pixels.Length == 0;
}
