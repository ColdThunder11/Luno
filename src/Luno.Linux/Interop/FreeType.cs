// FreeType (libfreetype) is called through source-generated imports: it opens
// faces, and rasterizes glyphs of them. The structures have the layout
// FreeType's headers have on 64-bit Unix, where long and pointers are 8
// bytes. The values are checked by the layout tests of Luno.Linux.Tests
// against tools/verify/textlayout.c.
// Only the fields the text engine reads are declared.

using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

/// <summary>A face: a font file's typeface of one index. FreeType fills it.</summary>
[StructLayout(LayoutKind.Explicit, Size = 248)]
internal struct FtFace
{
    [FieldOffset(0)] public long NumFaces;
    [FieldOffset(8)] public long FaceIndex;
    [FieldOffset(16)] public long FaceFlags;
    [FieldOffset(24)] public long StyleFlags;
    [FieldOffset(32)] public long NumGlyphs;
    [FieldOffset(40)] public nint FamilyName;
    [FieldOffset(48)] public nint StyleName;
    [FieldOffset(72)] public int NumCharmaps;
    [FieldOffset(136)] public ushort UnitsPerEm;
    [FieldOffset(138)] public short Ascender;
    [FieldOffset(140)] public short Descender;
    [FieldOffset(142)] public short Height;
    [FieldOffset(144)] public short MaxAdvanceWidth;
    [FieldOffset(148)] public short UnderlinePosition;
    [FieldOffset(150)] public short UnderlineThickness;
    /// <summary>The glyph slot: where the glyph loaded last is.</summary>
    [FieldOffset(152)] public nint Glyph;
    [FieldOffset(160)] public nint Size;
    [FieldOffset(168)] public nint Charmap;
}

/// <summary>The glyph slot of a face: the glyph FreeType loaded last, and
/// its bitmap once it rendered it.</summary>
[StructLayout(LayoutKind.Explicit, Size = 304)]
internal struct FtGlyphSlot
{
    [FieldOffset(128)] public FtVector Advance;

    /// <summary>The glyph's ink, in pixels at the face's size, or in font
    /// units when it was loaded without scaling: how wide, and how far its
    /// top stands above the origin.</summary>
    [FieldOffset(48)] public long InkWidth;
    [FieldOffset(72)] public long InkTop;
    [FieldOffset(144)] public int Format;
    [FieldOffset(152)] public FtBitmap Bitmap;
    /// <summary>The bitmap's left edge from the glyph's origin, in pixels.</summary>
    [FieldOffset(192)] public int BitmapLeft;
    /// <summary>How many rows of the bitmap stand above the baseline: the
    /// top edge, as a distance up from it.</summary>
    [FieldOffset(196)] public int BitmapTop;
}

/// <summary>A rendered glyph: rows of pixels, each of <see cref="Pitch"/>
/// bytes. A negative pitch has the rows bottom-up.</summary>
[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct FtBitmap
{
    [FieldOffset(0)] public uint Rows;
    [FieldOffset(4)] public uint Width;
    [FieldOffset(8)] public int Pitch;
    [FieldOffset(16)] public nint Buffer;
    [FieldOffset(24)] public ushort NumGrays;
    [FieldOffset(26)] public byte PixelMode;
    [FieldOffset(27)] public byte PaletteMode;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FtVector
{
    public long X;
    public long Y;
}

/// <summary>What a face's font flags say of it.</summary>
internal static class FtFaceFlags
{
    /// <summary>Outlines, which scale to any size.</summary>
    public const long Scalable = 1;

    public const long Sfnt = 1 << 3;

    /// <summary>A kerning table pairs glyphs with.</summary>
    public const long Kerning = 1 << 6;

    /// <summary>Color glyph layers or color bitmaps.</summary>
    public const long Color = 1 << 14;
}

/// <summary>What a face's style flags say of it.</summary>
internal static class FtStyleFlags
{
    public const long Italic = 1;
    public const long Bold = 1 << 1;
}

/// <summary>What to do with a glyph as it is loaded.</summary>
internal static class FtLoad
{
    public const int NoHinting = 1 << 1;
    public const int Render = 1 << 2;
    public const int NoBitmap = 1 << 3;
    public const int ForceAutohint = 1 << 5;

    /// <summary>The outline in font units, with no size applied.</summary>
    public const int NoScale = 1 << 0;

    /// <summary>Never the auto-hinter, whatever the configuration or the
    /// environment says.</summary>
    public const int NoAutohint = 1 << 15;
    public const int Color = 1 << 20;

    /// <summary>Hinted upright only: the stems of a letter are not moved
    /// to whole pixels across.</summary>
    public const int TargetLight = 1 << 16;

    /// <summary>Hinted as the font's instructions or the auto-hinter lay
    /// the stems out: the default, of value 0.</summary>
    public const int TargetNormal = 0;

    /// <summary>Black and white, for a system that has text drawn without
    /// shades of gray: with <see cref="Monochrome"/>.</summary>
    public const int TargetMono = 2 << 16;

    /// <summary>One bit per pixel: what the rasterizer makes of a glyph
    /// loaded for it.</summary>
    public const int Monochrome = 1 << 12;
}

/// <summary>How a kerning pair is scaled, as it is asked for.</summary>
internal static class FtKerning
{
    /// <summary>Scaled and rounded to whole pixels.</summary>
    public const uint Default = 0;

    /// <summary>Scaled and not rounded, at the face's size.</summary>
    public const uint Unfitted = 1;

    /// <summary>In font units, whatever the face's size is.</summary>
    public const uint Unscaled = 2;
}

/// <summary>How a bitmap's pixels are laid out.</summary>
internal static class FtPixelMode
{
    public const byte Mono = 1;
    public const byte Gray = 2;
    public const byte Gray2 = 3;
    public const byte Gray4 = 4;

    /// <summary>Blue, green, red and alpha, premultiplied.</summary>
    public const byte Bgra = 7;
}

internal static class FtTables
{
    public const int Os2 = 2;
    public const int Hhea = 3;
    public const int Post = 5;
}

/// <summary>The OS/2 table of a TrueType or OpenType face, as FreeType keeps
/// it: in this machine's byte order, with its longs of this machine's size.
/// Its height and cap height are only there from version 2 on.</summary>
[StructLayout(LayoutKind.Explicit, Size = 136)]
internal struct FtOs2
{
    [FieldOffset(0)] public ushort Version;
    [FieldOffset(26)] public short StrikeoutSize;
    [FieldOffset(28)] public short StrikeoutPosition;
    [FieldOffset(84)] public ushort Selection;
    [FieldOffset(90)] public short TypoAscender;
    [FieldOffset(92)] public short TypoDescender;
    [FieldOffset(94)] public short TypoLineGap;
    [FieldOffset(96)] public ushort WinAscent;
    [FieldOffset(98)] public ushort WinDescent;
    [FieldOffset(120)] public short XHeight;
    [FieldOffset(122)] public short CapHeight;

    /// <summary>Whether the font asks for its typographic ascent and descent
    /// to be used as the line's.</summary>
    public bool UseTypoMetrics => (Selection & (1 << 7)) != 0;
}

/// <summary>The post table's underline, in font units.</summary>
[StructLayout(LayoutKind.Explicit, Size = 64)]
internal struct FtPost
{
    [FieldOffset(16)] public short UnderlinePosition;
    [FieldOffset(18)] public short UnderlineThickness;
}

/// <summary>The horizontal header's line metrics, in font units.</summary>
[StructLayout(LayoutKind.Explicit, Size = 56)]
internal struct FtHhea
{
    [FieldOffset(8)] public short Ascender;
    [FieldOffset(10)] public short Descender;
    [FieldOffset(12)] public short LineGap;
}

internal static unsafe partial class FreeType
{
    /// <summary>FreeType's Unicode encoding: the tag 'unic'.</summary>
    internal const uint EncodingUnicode = 0x756E6963;

    // A long is 8 bytes and an enum 4, on 64-bit Unix: what each is declared as here.

    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Init_FreeType")]
    internal static partial int Init(out nint library);

    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Done_FreeType")]
    internal static partial int Done(nint library);

    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_New_Face", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int NewFace(nint library, string path, nint index, out nint face);

    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Done_Face")]
    internal static partial int DoneFace(nint face);

    /// <summary>The size of the face's glyphs to come, in 26.6 pixels, at
    /// the resolution given in dots per inch: 72 makes them pixels.</summary>
    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Set_Char_Size")]
    internal static partial int SetCharSize(nint face, long charWidth, long charHeight, uint horizontalDpi, uint verticalDpi);

    /// <summary>How much to move every glyph it renders from its origin,
    /// in 26.6 pixels: null for none.</summary>
    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Set_Transform")]
    internal static partial int SetTransform(nint face, nint matrix, FtVector* delta);

    /// <summary>Loads a glyph, and renders it with <see cref="FtLoad.Render"/>.</summary>
    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Load_Glyph")]
    internal static partial int LoadGlyph(nint face, uint glyphIndex, int loadFlags);

    /// <summary>The glyph a character maps to: zero where the face has none.</summary>
    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Get_Char_Index")]
    internal static partial uint GetCharIndex(nint face, ulong character);

    /// <summary>A glyph's advance in 16.16 pixels, at the face's size, as it
    /// is laid out: not hinted. In font units when it is asked for without
    /// scaling, whatever the face's size is.</summary>
    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Get_Advance")]
    internal static partial int GetAdvance(nint face, uint glyphIndex, int loadFlags, out long advance);

    /// <summary>What two glyphs are kerned apart by, at the face's size in
    /// 26.6 pixels, or in font units when asked for unscaled.</summary>
    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Get_Kerning")]
    internal static partial int GetKerning(nint face, uint left, uint right, uint kernMode, out FtVector kerning);

    /// <summary>One of a face's tables, as FreeType loaded it: null where the
    /// face has none of that kind.</summary>
    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Get_Sfnt_Table")]
    internal static partial nint GetSfntTable(nint face, int tag);

    [LibraryImport("libfreetype.so.6", EntryPoint = "FT_Select_Charmap")]
    internal static partial int SelectCharmap(nint face, uint encoding);
}
