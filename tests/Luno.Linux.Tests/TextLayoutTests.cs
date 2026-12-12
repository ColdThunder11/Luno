// The structures and constants Luno.Linux declares for FreeType, HarfBuzz,
// Fontconfig and FriBidi, checked by CLayout against tools/verify/textlayout.c:
// on Linux where the libraries' headers are found, and otherwise against the
// values their releases gave x86-64 Linux (FreeType 2.13.2, HarfBuzz 2.7.4,
// Fontconfig 2.13.94, FriBidi 1.0.8).

using System;
using System.IO;
using Luno.Linux.Interop;

namespace Luno.Linux.Tests;

internal static class TextLayoutTests
{
    private static readonly CLayout.Member[] Members =
    [
        // FreeType: a face, the glyph it loaded last, and the size it is set to.
        new("sizeof FT_FaceRec", typeof(FtFace), "", 248),
        new("FT_FaceRec.num_faces", typeof(FtFace), "NumFaces", 0),
        new("FT_FaceRec.face_index", typeof(FtFace), "FaceIndex", 8),
        new("FT_FaceRec.face_flags", typeof(FtFace), "FaceFlags", 16),
        new("FT_FaceRec.style_flags", typeof(FtFace), "StyleFlags", 24),
        new("FT_FaceRec.num_glyphs", typeof(FtFace), "NumGlyphs", 32),
        new("FT_FaceRec.family_name", typeof(FtFace), "FamilyName", 40),
        new("FT_FaceRec.style_name", typeof(FtFace), "StyleName", 48),
        new("FT_FaceRec.num_charmaps", typeof(FtFace), "NumCharmaps", 72),
        new("FT_FaceRec.units_per_EM", typeof(FtFace), "UnitsPerEm", 136),
        new("FT_FaceRec.ascender", typeof(FtFace), "Ascender", 138),
        new("FT_FaceRec.descender", typeof(FtFace), "Descender", 140),
        new("FT_FaceRec.height", typeof(FtFace), "Height", 142),
        new("FT_FaceRec.max_advance_width", typeof(FtFace), "MaxAdvanceWidth", 144),
        new("FT_FaceRec.underline_position", typeof(FtFace), "UnderlinePosition", 148),
        new("FT_FaceRec.underline_thickness", typeof(FtFace), "UnderlineThickness", 150),
        new("FT_FaceRec.glyph", typeof(FtFace), "Glyph", 152),
        new("FT_FaceRec.size", typeof(FtFace), "Size", 160),
        new("FT_FaceRec.charmap", typeof(FtFace), "Charmap", 168),

        new("sizeof FT_GlyphSlotRec", typeof(FtGlyphSlot), "", 304),
        new("FT_GlyphSlotRec.advance", typeof(FtGlyphSlot), "Advance", 128),
        new("FT_GlyphSlotRec.metrics.width", typeof(FtGlyphSlot), "InkWidth", 48),
        new("FT_GlyphSlotRec.metrics.horiBearingY", typeof(FtGlyphSlot), "InkTop", 72),
        new("FT_GlyphSlotRec.format", typeof(FtGlyphSlot), "Format", 144),
        new("FT_GlyphSlotRec.bitmap", typeof(FtGlyphSlot), "Bitmap", 152),
        new("FT_GlyphSlotRec.bitmap_left", typeof(FtGlyphSlot), "BitmapLeft", 192),
        new("FT_GlyphSlotRec.bitmap_top", typeof(FtGlyphSlot), "BitmapTop", 196),

        new("sizeof FT_Bitmap", typeof(FtBitmap), "", 40),
        new("FT_Bitmap.rows", typeof(FtBitmap), "Rows", 0),
        new("FT_Bitmap.width", typeof(FtBitmap), "Width", 4),
        new("FT_Bitmap.pitch", typeof(FtBitmap), "Pitch", 8),
        new("FT_Bitmap.buffer", typeof(FtBitmap), "Buffer", 16),
        new("FT_Bitmap.num_grays", typeof(FtBitmap), "NumGrays", 24),
        new("FT_Bitmap.pixel_mode", typeof(FtBitmap), "PixelMode", 26),
        new("FT_Bitmap.palette_mode", typeof(FtBitmap), "PaletteMode", 27),

        new("sizeof FT_Vector", typeof(FtVector), "", 16),
        new("FT_Vector.x", typeof(FtVector), "X", 0),
        new("FT_Vector.y", typeof(FtVector), "Y", 8),

        // The tables FreeType keeps in this machine's byte order.
        new("sizeof TT_OS2", typeof(FtOs2), "", 136),
        new("TT_OS2.version", typeof(FtOs2), "Version", 0),
        new("TT_OS2.yStrikeoutSize", typeof(FtOs2), "StrikeoutSize", 26),
        new("TT_OS2.yStrikeoutPosition", typeof(FtOs2), "StrikeoutPosition", 28),
        new("TT_OS2.fsSelection", typeof(FtOs2), "Selection", 84),
        new("TT_OS2.sTypoAscender", typeof(FtOs2), "TypoAscender", 90),
        new("TT_OS2.sTypoDescender", typeof(FtOs2), "TypoDescender", 92),
        new("TT_OS2.sTypoLineGap", typeof(FtOs2), "TypoLineGap", 94),
        new("TT_OS2.usWinAscent", typeof(FtOs2), "WinAscent", 96),
        new("TT_OS2.usWinDescent", typeof(FtOs2), "WinDescent", 98),
        new("TT_OS2.sxHeight", typeof(FtOs2), "XHeight", 120),
        new("TT_OS2.sCapHeight", typeof(FtOs2), "CapHeight", 122),

        new("sizeof TT_Postscript", typeof(FtPost), "", 64),
        new("TT_Postscript.underlinePosition", typeof(FtPost), "UnderlinePosition", 16),
        new("TT_Postscript.underlineThickness", typeof(FtPost), "UnderlineThickness", 18),

        new("sizeof TT_HoriHeader", typeof(FtHhea), "", 56),
        new("TT_HoriHeader.Ascender", typeof(FtHhea), "Ascender", 8),
        new("TT_HoriHeader.Descender", typeof(FtHhea), "Descender", 10),
        new("TT_HoriHeader.Line_Gap", typeof(FtHhea), "LineGap", 12),

        // HarfBuzz: what shaping answers.
        new("sizeof hb_glyph_info_t", typeof(HbGlyphInfo), "", 20),
        new("hb_glyph_info_t.codepoint", typeof(HbGlyphInfo), "Codepoint", 0),
        new("hb_glyph_info_t.mask", typeof(HbGlyphInfo), "Mask", 4),
        new("hb_glyph_info_t.cluster", typeof(HbGlyphInfo), "Cluster", 8),
        new("hb_glyph_info_t.var1", typeof(HbGlyphInfo), "Var1", 12),
        new("hb_glyph_info_t.var2", typeof(HbGlyphInfo), "Var2", 16),
        new("sizeof hb_glyph_position_t", typeof(HbGlyphPosition), "", 20),
        new("hb_glyph_position_t.x_advance", typeof(HbGlyphPosition), "XAdvance", 0),
        new("hb_glyph_position_t.y_advance", typeof(HbGlyphPosition), "YAdvance", 4),
        new("hb_glyph_position_t.x_offset", typeof(HbGlyphPosition), "XOffset", 8),
        new("hb_glyph_position_t.y_offset", typeof(HbGlyphPosition), "YOffset", 12),
        new("hb_glyph_position_t.var", typeof(HbGlyphPosition), "Var", 16),

        // Fontconfig: a set of patterns.
        new("sizeof FcFontSet", typeof(FcFontSet), "", 16),
        new("FcFontSet.nfont", typeof(FcFontSet), "Count", 0),
        new("FcFontSet.fonts", typeof(FcFontSet), "Fonts", 8),
    ];

    private static readonly CLayout.Constant[] Constants =
    [
        new("FT_FACE_FLAG_SCALABLE", 1, (nint)FtFaceFlags.Scalable),
        new("FT_FACE_FLAG_SFNT", 8, (nint)FtFaceFlags.Sfnt),
        new("FT_FACE_FLAG_KERNING", 64, (nint)FtFaceFlags.Kerning),
        new("FT_FACE_FLAG_COLOR", 16384, (nint)FtFaceFlags.Color),
        new("FT_STYLE_FLAG_ITALIC", 1, (nint)FtStyleFlags.Italic),
        new("FT_STYLE_FLAG_BOLD", 2, (nint)FtStyleFlags.Bold),
        new("FT_LOAD_NO_HINTING", 2, FtLoad.NoHinting),
        new("FT_LOAD_NO_SCALE", 1, FtLoad.NoScale),
        new("FT_LOAD_RENDER", 4, FtLoad.Render),
        new("FT_LOAD_NO_BITMAP", 8, FtLoad.NoBitmap),
        new("FT_LOAD_FORCE_AUTOHINT", 32, FtLoad.ForceAutohint),
        new("FT_LOAD_NO_AUTOHINT", 32768, FtLoad.NoAutohint),
        new("FT_LOAD_MONOCHROME", 4096, FtLoad.Monochrome),
        new("FT_LOAD_COLOR", 1048576, FtLoad.Color),
        new("FT_LOAD_TARGET_LIGHT", 65536, FtLoad.TargetLight),
        new("FT_LOAD_TARGET_NORMAL", 0, FtLoad.TargetNormal),
        new("FT_LOAD_TARGET_MONO", 131072, FtLoad.TargetMono),
        new("FT_KERNING_DEFAULT", 0, (nint)FtKerning.Default),
        new("FT_KERNING_UNFITTED", 1, (nint)FtKerning.Unfitted),
        new("FT_KERNING_UNSCALED", 2, (nint)FtKerning.Unscaled),
        new("FT_PIXEL_MODE_MONO", 1, FtPixelMode.Mono),
        new("FT_PIXEL_MODE_GRAY", 2, FtPixelMode.Gray),
        new("FT_PIXEL_MODE_GRAY2", 3, FtPixelMode.Gray2),
        new("FT_PIXEL_MODE_GRAY4", 4, FtPixelMode.Gray4),
        new("FT_PIXEL_MODE_BGRA", 7, FtPixelMode.Bgra),
        new("FT_ENCODING_UNICODE", 1970170211, (nint)FreeType.EncodingUnicode),
        new("FT_SFNT_OS2", 2, FtTables.Os2),
        new("FT_SFNT_HHEA", 3, FtTables.Hhea),
        new("FT_SFNT_POST", 5, FtTables.Post),
        new("HB_DIRECTION_LTR", 4, HbDirection.LeftToRight),
        new("HB_DIRECTION_RTL", 5, HbDirection.RightToLeft),
        new("HB_BUFFER_CONTENT_TYPE_UNICODE", 1, HbContentType.Unicode),
        new("HB_BUFFER_FLAG_BOT", 1, (nint)HbBufferFlags.BeginningOfText),
        new("HB_BUFFER_FLAG_EOT", 2, (nint)HbBufferFlags.EndOfText),
        new("HB_BUFFER_CLUSTER_LEVEL_MONOTONE_GRAPHEMES", 0, HbClusterLevel.MonotoneGraphemes),
        new("HB_SCRIPT_COMMON", 1517910393, HbScript.Common),
        new("HB_SCRIPT_INHERITED", 1516858984, HbScript.Inherited),
        new("HB_SCRIPT_UNKNOWN", 1517976186, HbScript.Unknown),
        new("HB_SCRIPT_ARABIC", 1098015074, HbScript.Arabic),
        new("HB_SCRIPT_HEBREW", 1214603890, HbScript.Hebrew),
        new("HB_SCRIPT_HAN", 1214344809, HbScript.Han),
        new("HB_SCRIPT_HIRAGANA", 1214870113, HbScript.Hiragana),
        new("HB_SCRIPT_KATAKANA", 1264676449, HbScript.Katakana),
        new("HB_SCRIPT_HANGUL", 1214344807, HbScript.Hangul),
        new("HB_SCRIPT_LATIN", 1281455214, HbScript.Latin),
        new("FC_WEIGHT_THIN", 0, FcValue.WeightThin),
        new("FC_WEIGHT_EXTRALIGHT", 40, FcValue.WeightExtraLight),
        new("FC_WEIGHT_LIGHT", 50, FcValue.WeightLight),
        new("FC_WEIGHT_REGULAR", 80, FcValue.WeightRegular),
        new("FC_WEIGHT_MEDIUM", 100, FcValue.WeightMedium),
        new("FC_WEIGHT_SEMIBOLD", 180, FcValue.WeightSemiBold),
        new("FC_WEIGHT_BOLD", 200, FcValue.WeightBold),
        new("FC_WEIGHT_EXTRABOLD", 205, FcValue.WeightExtraBold),
        new("FC_WEIGHT_BLACK", 210, FcValue.WeightBlack),
        new("FC_SLANT_ROMAN", 0, FcValue.SlantRoman),
        new("FC_SLANT_ITALIC", 100, FcValue.SlantItalic),
        new("FC_SLANT_OBLIQUE", 110, FcValue.SlantOblique),
        new("FC_PROPORTIONAL", 0, FcValue.Proportional),
        new("FC_MONO", 100, FcValue.Mono),
        new("FcMatchPattern", 0, FcValue.MatchPattern),
        new("FcResultMatch", 0, FcValue.ResultMatch),
        new("FcResultNoMatch", 1, FcValue.ResultNoMatch),
        new("FcResultTypeMismatch", 2, FcValue.ResultTypeMismatch),
        new("FcResultNoId", 3, FcValue.ResultNoId),
        new("FC_HINT_NONE", 0, FcValue.HintNone),
        new("FC_HINT_SLIGHT", 1, FcValue.HintSlight),
        new("FC_HINT_MEDIUM", 2, FcValue.HintMedium),
        new("FC_HINT_FULL", 3, FcValue.HintFull),
        new("FC_RGBA_UNKNOWN", 0, FcValue.RgbaUnknown),
        new("FC_RGBA_RGB", 1, FcValue.RgbaRgb),
        new("FC_RGBA_VRGB", 3, FcValue.RgbaVerticalRgb),
    ];

    private static readonly CLayout.Name[] Names =
    [
        new("FC_FAMILY", "family", FcObject.Family),
        new("FC_STYLE", "style", FcObject.Style),
        new("FC_SLANT", "slant", FcObject.Slant),
        new("FC_WEIGHT", "weight", FcObject.Weight),
        new("FC_SIZE", "size", FcObject.Size),
        new("FC_FILE", "file", FcObject.File),
        new("FC_INDEX", "index", FcObject.Index),
        new("FC_SPACING", "spacing", FcObject.Spacing),
        new("FC_ANTIALIAS", "antialias", FcObject.Antialias),
        new("FC_HINT_STYLE", "hintstyle", FcObject.HintStyle),
        new("FC_HINTING", "hinting", FcObject.Hinting),
        new("FC_AUTOHINT", "autohint", FcObject.Autohint),
        new("FC_SCALABLE", "scalable", FcObject.Scalable),
        new("FC_COLOR", "color", FcObject.Color),
        new("FC_DPI", "dpi", FcObject.Dpi),
        new("FC_CHARSET", "charset", FcObject.Charset),
        new("FC_EMBEDDED_BITMAP", "embeddedbitmap", FcObject.EmbeddedBitmap),
        new("FC_LANG", "lang", FcObject.Lang),
        new("FC_WIDTH", "width", FcObject.Width),
        new("FC_PIXEL_SIZE", "pixelsize", FcObject.PixelSize),
        new("FC_RGBA", "rgba", FcObject.Rgba),
    ];

    internal static void Run()
    {
        CLayout.Check("FreeType, HarfBuzz and Fontconfig", "their development packages, or tools/verify/headers.sh",
            Members, Constants, Names, "textlayout.c", TextIncludes);
    }

    private static string[]? TextIncludes()
    {
        // The headers as tools/verify/headers.sh fetched them, in the
        // directory it names, when the test finds them nowhere else.
        return CLayout.TextIncludes();
    }
}

/// <summary>FriBidi's values are C's own types, which the interop gives as
/// its: the test is that they are as wide as the interop reads them.</summary>
internal static class FribidiLayoutTests
{
    private static readonly CLayout.Constant[] Constants =
    [
        new("sizeof FriBidiChar", 4, sizeof(uint)),
        new("sizeof FriBidiStrIndex", 4, sizeof(int)),
        new("sizeof FriBidiCharType", 4, sizeof(uint)),
        new("sizeof FriBidiParType", 4, sizeof(uint)),
        new("sizeof FriBidiLevel", 1, sizeof(byte)),
        new("FRIBIDI_PAR_LTR", 272, (nint)Fribidi.LeftToRight),
        new("FRIBIDI_PAR_RTL", 273, (nint)Fribidi.RightToLeft),
        new("FRIBIDI_PAR_ON", 64, 64),
    ];

    internal static void Run()
    {
        CLayout.Check("FriBidi", "its development package, libfribidi-dev, or tools/verify/headers.sh",
            [], Constants, [], "textlayout.c", FribidiIncludes);
    }

    /// <summary>Where FriBidi's header is, with the other text libraries':
    /// a distribution has it in its own directory, as it is included as
    /// fribidi/fribidi.h, and the sources have it in lib. Null where the
    /// text libraries' are not found.</summary>
    private static string[]? FribidiIncludes()
    {
        // With the other text libraries', which the probe includes too.
        string[]? text = CLayout.TextIncludes();
        if (text == null)
        {
            return null;
        }
        if (File.Exists("/usr/include/fribidi/fribidi.h"))
        {
            return [.. text, "/usr/include/fribidi"];
        }
        string root = Environment.GetEnvironmentVariable("LUNO_TEXT_HEADERS")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "luno-headers", "src");
        foreach (string directory in Directory.GetDirectories(root, "fribidi-*"))
        {
            string lib = Path.Join(directory, "lib");
            if (File.Exists(Path.Join(lib, "fribidi.h")))
            {
                return [.. text, lib];
            }
        }
        return null;
    }
}
