// HarfBuzz (libharfbuzz) is called through source-generated imports where
// the system has it: it shapes text, which is laying ligatures, kerning and
// the letters of scripts that join or stack on each other, and it says what
// script a character is in. Without it, the text engine places a font's glyph
// for each character by itself. Its structures are documented as they are
// here, and are checked by the layout tests of Luno.Linux.Tests against
// tools/verify/textlayout.c.

using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

/// <summary>A glyph as shaping output it: which glyph, and at which text
/// index its cluster begins.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct HbGlyphInfo
{
    public uint Codepoint;
    public uint Mask;
    public uint Cluster;
    public uint Var1;
    public uint Var2;
}

/// <summary>How far a glyph moves the pen, and where it stands off it, in
/// the scale the font was given: 26.6 for the engine's fonts.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct HbGlyphPosition
{
    public int XAdvance;
    public int YAdvance;
    public int XOffset;
    public int YOffset;
    public uint Var;
}

/// <summary>How a buffer's text reads.</summary>
internal static class HbDirection
{
    public const int LeftToRight = 4;
    public const int RightToLeft = 5;

    internal static int Of(bool rtl) => rtl ? RightToLeft : LeftToRight;
}

/// <summary>What a buffer holds.</summary>
internal static class HbContentType
{
    public const int Unicode = 1;
}

/// <summary>Where a buffer's text stands in its text.</summary>
internal static class HbBufferFlags
{
    public const uint BeginningOfText = 1;
    public const uint EndOfText = 2;
}

/// <summary>How clusters are numbered in a buffer's output: by grapheme,
/// each cluster holding whole grapheme clusters and their numbers moving
/// one way.</summary>
internal static class HbClusterLevel
{
    public const int MonotoneGraphemes = 0;
}

/// <summary>Scripts as HarfBuzz names them: ISO 15924 tags.</summary>
internal static class HbScript
{
    /// <summary>A character that reads with the script around it.</summary>
    public const int Common = 0x5A797979;     // Zyyy

    /// <summary>A mark that reads with the letter it is on.</summary>
    public const int Inherited = 0x5A696E68;  // Zinh

    public const int Unknown = 0x5A7A7A7A;    // Zzzz
    public const int Arabic = 0x41726162;     // Arab
    public const int Hebrew = 0x48656272;     // Hebr
    public const int Han = 0x48616E69;        // Hani
    public const int Hiragana = 0x48697261;   // Hira
    public const int Katakana = 0x4B616E61;   // Kana
    public const int Hangul = 0x48616E67;     // Hang
    public const int Latin = 0x4C61746E;      // Latn
}

internal static unsafe partial class HarfBuzz
{
    [LibraryImport("libharfbuzz.so.0")]
    private static partial nint hb_language_get_default();

    internal static bool Present { get; } = NativeProbe.HasExports("libharfbuzz.so.0",
        nameof(hb_language_get_default), nameof(hb_language_from_string),
        nameof(hb_script_from_string), nameof(hb_ft_face_create), nameof(hb_face_destroy),
        nameof(hb_font_create), nameof(hb_font_destroy), nameof(hb_font_set_scale),
        nameof(hb_buffer_create), nameof(hb_buffer_destroy), nameof(hb_buffer_clear_contents),
        nameof(hb_buffer_pre_allocate), nameof(hb_buffer_set_cluster_level),
        nameof(hb_buffer_set_content_type), nameof(hb_buffer_set_direction),
        nameof(hb_buffer_set_script), nameof(hb_buffer_set_language), nameof(hb_buffer_set_flags),
        nameof(hb_buffer_add_utf16), nameof(hb_shape), nameof(hb_buffer_get_glyph_infos),
        nameof(hb_buffer_get_glyph_positions))
        && hb_language_get_default() != 0;

    /// <summary>The language of the environment, as HarfBuzz keeps it.</summary>
    internal static nint DefaultLanguage() => hb_language_get_default();

    [LibraryImport("libharfbuzz.so.0")]
    private static partial nint hb_language_from_string(byte* language, int length);

    /// <summary>A language as HarfBuzz keeps it, of a BCP 47 tag: it keeps
    /// the strings it has made, so the value is good until the process
    /// ends.</summary>
    internal static nint Language(string tag)
    {
        fixed (byte* text = System.Text.Encoding.UTF8.GetBytes(tag))
        {
            return hb_language_from_string(text, -1);
        }
    }

    [LibraryImport("libharfbuzz.so.0")]
    private static partial int hb_script_from_string(byte* text, int length);

    /// <summary>The script of a character: a tag, as <see cref="HbScript"/>
    /// names them.</summary>
    internal static int ScriptOf(uint character)
    {
        Span<byte> utf8 = stackalloc byte[4];
        int length = new System.Text.Rune(character).EncodeToUtf8(utf8);
        fixed (byte* text = utf8)
        {
            return hb_script_from_string(text, length);
        }
    }

    // Faces and fonts.

    [LibraryImport("libharfbuzz.so.0")]
    private static partial nint hb_ft_face_create(nint face, nint destroy);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_face_destroy(nint face);

    /// <summary>A HarfBuzz face reading the tables of a FreeType face,
    /// through FreeType: to destroy, before the FreeType face is.</summary>
    internal static nint FaceFor(nint face) => hb_ft_face_create(face, 0);

    internal static void DestroyFace(nint face) => hb_face_destroy(face);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial nint hb_font_create(nint face);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_font_destroy(nint font);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_font_set_scale(nint font, int xScale, int yScale);

    /// <summary>A font of the face at a scale: the em is <paramref name="scale"/>
    /// units, so that positions come out in it. To destroy.</summary>
    internal static nint FontFor(nint face, int scale)
    {
        nint font = hb_font_create(face);
        if (font != 0)
        {
            hb_font_set_scale(font, scale, scale);
        }
        return font;
    }

    internal static void DestroyFont(nint font) => hb_font_destroy(font);

    // Buffers and shaping.

    [LibraryImport("libharfbuzz.so.0")]
    private static partial nint hb_buffer_create();

    /// <summary>A buffer to shape in: to destroy. It numbers its clusters by
    /// grapheme, as text is cut at graphemes.</summary>
    internal static nint CreateBuffer()
    {
        nint buffer = hb_buffer_create();
        if (buffer != 0)
        {
            hb_buffer_set_cluster_level(buffer, HbClusterLevel.MonotoneGraphemes);
            hb_buffer_set_content_type(buffer, HbContentType.Unicode);
        }
        return buffer;
    }

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_destroy(nint buffer);

    internal static void DestroyBuffer(nint buffer) => hb_buffer_destroy(buffer);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_clear_contents(nint buffer);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial int hb_buffer_pre_allocate(nint buffer, uint size);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_set_cluster_level(nint buffer, int level);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_set_content_type(nint buffer, int type);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_set_direction(nint buffer, int direction);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_set_script(nint buffer, int script);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_set_language(nint buffer, nint language);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_set_flags(nint buffer, uint flags);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_buffer_add_utf16(nint buffer, ushort* text, int textLength, uint itemOffset, int itemLength);

    /// <summary>Puts a run of text in the buffer, in UTF-16 code units: its
    /// clusters are numbered in code units from the run's start. The glyphs
    /// come out in the order they are drawn in, left to right.</summary>
    internal static void PutText(nint buffer, ushort* text, int length, int script, bool rtl, nint language, bool startsText, bool endsText)
    {
        hb_buffer_clear_contents(buffer);
        _ = hb_buffer_pre_allocate(buffer, (uint)length + 8);
        hb_buffer_set_direction(buffer, HbDirection.Of(rtl));
        hb_buffer_set_script(buffer, script);
        hb_buffer_set_language(buffer, language);
        hb_buffer_set_flags(buffer, (startsText ? HbBufferFlags.BeginningOfText : 0) | (endsText ? HbBufferFlags.EndOfText : 0));
        hb_buffer_add_utf16(buffer, text, length, 0, length);
    }

    [LibraryImport("libharfbuzz.so.0")]
    private static partial void hb_shape(nint font, nint buffer, nint features, uint featureCount);

    /// <summary>Shapes what the buffer holds for the font.</summary>
    internal static void Shape(nint font, nint buffer) => hb_shape(font, buffer, 0, 0);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial HbGlyphInfo* hb_buffer_get_glyph_infos(nint buffer, out uint length);

    [LibraryImport("libharfbuzz.so.0")]
    private static partial HbGlyphPosition* hb_buffer_get_glyph_positions(nint buffer, out uint length);

    /// <summary>The glyphs the buffer came to, with their positions, as
    /// many as <paramref name="count"/> says.</summary>
    internal static void GlyphsOf(nint buffer, out HbGlyphInfo* infos, out HbGlyphPosition* positions, out int count)
    {
        infos = hb_buffer_get_glyph_infos(buffer, out uint length);
        positions = hb_buffer_get_glyph_positions(buffer, out _);
        count = (int)length;
    }
}
