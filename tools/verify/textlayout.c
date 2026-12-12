/* Prints the sizes, offsets and constants of FreeType, HarfBuzz, Fontconfig
   and FriBidi that Luno.Linux's text engine declares, as the C compiler makes
   of their headers. The layout test of Luno.Linux.Tests compiles and runs
   this where it finds the libraries' headers, and reads the values from
   here; elsewhere it takes the values recorded from their releases.

       cc -o /tmp/textlayout tools/verify/textlayout.c \
          -I<freetype>/include -I<harfbuzz>/src -I<fontconfig> [-I<fribidi>]

   The distribution of a desktop has the runtime libraries and usually not
   the headers: LUNO_TEXT_HEADERS names a directory with the sources
   (freetype-<version>, harfbuzz-<version>, fontconfig-<version>,
   fribidi-<version>), which tools/verify/headers.sh fetches. FriBidi's
   part is printed only where its header is found. */

#include <stddef.h>
#include <stdio.h>
#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_MODULE_H
#include FT_TRUETYPE_TABLES_H
#include <hb.h>
#include <hb-ft.h>
#include <fontconfig/fontconfig.h>

#define SIZE(type) printf("sizeof %s = %d\n", #type, (int)sizeof(type))
#define OFFSET(type, field) printf("%s.%s = %d\n", #type, #field, (int)offsetof(type, field))
#define VALUE(name) printf("%s = %d\n", #name, (int)(name))
#define TAG(name) printf("%s = %d\n", #name, (int)(long)(name))
#define NAME(object) printf("%s = %s\n", #object, (const char *)(object))

int main(void)
{
    /* FreeType: a face, the glyph it loaded last, and the size it is set to. */
    SIZE(FT_FaceRec);
    OFFSET(FT_FaceRec, num_faces);
    OFFSET(FT_FaceRec, face_index);
    OFFSET(FT_FaceRec, face_flags);
    OFFSET(FT_FaceRec, style_flags);
    OFFSET(FT_FaceRec, num_glyphs);
    OFFSET(FT_FaceRec, family_name);
    OFFSET(FT_FaceRec, style_name);
    OFFSET(FT_FaceRec, num_charmaps);
    OFFSET(FT_FaceRec, units_per_EM);
    OFFSET(FT_FaceRec, ascender);
    OFFSET(FT_FaceRec, descender);
    OFFSET(FT_FaceRec, height);
    OFFSET(FT_FaceRec, max_advance_width);
    OFFSET(FT_FaceRec, underline_position);
    OFFSET(FT_FaceRec, underline_thickness);
    OFFSET(FT_FaceRec, glyph);
    OFFSET(FT_FaceRec, size);
    OFFSET(FT_FaceRec, charmap);

    SIZE(FT_GlyphSlotRec);
    OFFSET(FT_GlyphSlotRec, format);
    OFFSET(FT_GlyphSlotRec, bitmap);
    OFFSET(FT_GlyphSlotRec, bitmap_left);
    OFFSET(FT_GlyphSlotRec, bitmap_top);
    OFFSET(FT_GlyphSlotRec, metrics);
    OFFSET(FT_GlyphSlotRec, metrics.width);
    OFFSET(FT_GlyphSlotRec, metrics.horiBearingY);
    OFFSET(FT_GlyphSlotRec, advance);

    SIZE(FT_Bitmap);
    OFFSET(FT_Bitmap, rows);
    OFFSET(FT_Bitmap, width);
    OFFSET(FT_Bitmap, pitch);
    OFFSET(FT_Bitmap, buffer);
    OFFSET(FT_Bitmap, num_grays);
    OFFSET(FT_Bitmap, pixel_mode);
    OFFSET(FT_Bitmap, palette_mode);
    OFFSET(FT_Bitmap, palette);

    SIZE(FT_SizeRec);
    OFFSET(FT_SizeRec, face);
    OFFSET(FT_SizeRec, metrics);

    SIZE(FT_Size_Metrics);
    OFFSET(FT_Size_Metrics, x_ppem);
    OFFSET(FT_Size_Metrics, y_ppem);
    OFFSET(FT_Size_Metrics, x_scale);
    OFFSET(FT_Size_Metrics, y_scale);
    OFFSET(FT_Size_Metrics, ascender);
    OFFSET(FT_Size_Metrics, descender);
    OFFSET(FT_Size_Metrics, height);
    OFFSET(FT_Size_Metrics, max_advance);

    SIZE(FT_Vector);
    OFFSET(FT_Vector, x);
    OFFSET(FT_Vector, y);

    SIZE(TT_OS2);
    OFFSET(TT_OS2, version);
    OFFSET(TT_OS2, fsSelection);
    OFFSET(TT_OS2, yStrikeoutSize);
    OFFSET(TT_OS2, yStrikeoutPosition);
    OFFSET(TT_OS2, sTypoAscender);
    OFFSET(TT_OS2, sTypoDescender);
    OFFSET(TT_OS2, sTypoLineGap);
    OFFSET(TT_OS2, usWinAscent);
    OFFSET(TT_OS2, usWinDescent);
    OFFSET(TT_OS2, sxHeight);
    OFFSET(TT_OS2, sCapHeight);

    SIZE(TT_Postscript);
    OFFSET(TT_Postscript, underlinePosition);
    OFFSET(TT_Postscript, underlineThickness);

    SIZE(TT_HoriHeader);
    OFFSET(TT_HoriHeader, Ascender);
    OFFSET(TT_HoriHeader, Descender);
    OFFSET(TT_HoriHeader, Line_Gap);

    VALUE(FT_FACE_FLAG_SCALABLE);
    VALUE(FT_FACE_FLAG_KERNING);
    VALUE(FT_FACE_FLAG_SFNT);
    VALUE(FT_FACE_FLAG_COLOR);
    VALUE(FT_STYLE_FLAG_ITALIC);
    VALUE(FT_STYLE_FLAG_BOLD);
    VALUE(FT_LOAD_DEFAULT);
    VALUE(FT_LOAD_NO_HINTING);
    VALUE(FT_LOAD_RENDER);
    VALUE(FT_LOAD_NO_BITMAP);
    VALUE(FT_LOAD_FORCE_AUTOHINT);
    VALUE(FT_LOAD_COLOR);
    VALUE(FT_LOAD_TARGET_LIGHT);
    VALUE(FT_LOAD_TARGET_NORMAL);
    VALUE(FT_LOAD_TARGET_LCD);
    VALUE(FT_LOAD_TARGET_MONO);
    VALUE(FT_KERNING_DEFAULT);
    VALUE(FT_KERNING_UNSCALED);
    VALUE(FT_LOAD_NO_SCALE);
    VALUE(FT_LOAD_VERTICAL_LAYOUT);
    VALUE(FT_LOAD_IGNORE_TRANSFORM);
    VALUE(FT_LOAD_MONOCHROME);
    VALUE(FT_LOAD_LINEAR_DESIGN);
    VALUE(FT_LOAD_NO_AUTOHINT);
    VALUE(FT_PIXEL_MODE_MONO);
    VALUE(FT_PIXEL_MODE_GRAY);
    VALUE(FT_PIXEL_MODE_GRAY2);
    VALUE(FT_PIXEL_MODE_GRAY4);
    VALUE(FT_PIXEL_MODE_BGRA);
    VALUE(FT_KERNING_UNFITTED);
    VALUE(FT_ENCODING_UNICODE);
    TAG(FT_SFNT_OS2);
    TAG(FT_SFNT_POST);
    TAG(FT_SFNT_HHEA);

    /* HarfBuzz: what shaping answers, and what a font is asked. */
    SIZE(hb_glyph_info_t);
    OFFSET(hb_glyph_info_t, codepoint);
    OFFSET(hb_glyph_info_t, mask);
    OFFSET(hb_glyph_info_t, cluster);
    OFFSET(hb_glyph_info_t, var1);
    OFFSET(hb_glyph_info_t, var2);
    SIZE(hb_glyph_position_t);
    OFFSET(hb_glyph_position_t, x_advance);
    OFFSET(hb_glyph_position_t, y_advance);
    OFFSET(hb_glyph_position_t, x_offset);
    OFFSET(hb_glyph_position_t, y_offset);
    OFFSET(hb_glyph_position_t, var);
    SIZE(hb_glyph_extents_t);
    OFFSET(hb_glyph_extents_t, x_bearing);
    OFFSET(hb_glyph_extents_t, y_bearing);
    OFFSET(hb_glyph_extents_t, width);
    OFFSET(hb_glyph_extents_t, height);
    SIZE(hb_font_extents_t);
    OFFSET(hb_font_extents_t, ascender);
    OFFSET(hb_font_extents_t, descender);
    OFFSET(hb_font_extents_t, line_gap);
    VALUE(HB_DIRECTION_LTR);
    VALUE(HB_DIRECTION_RTL);
    VALUE(HB_BUFFER_CONTENT_TYPE_UNICODE);
    VALUE(HB_BUFFER_FLAG_BOT);
    VALUE(HB_BUFFER_FLAG_EOT);
    VALUE(HB_BUFFER_FLAG_REMOVE_DEFAULT_IGNORABLES);
    VALUE(HB_BUFFER_CLUSTER_LEVEL_MONOTONE_GRAPHEMES);
    VALUE(HB_MEMORY_MODE_READONLY);
    VALUE(HB_SCRIPT_COMMON);
    VALUE(HB_SCRIPT_INHERITED);
    VALUE(HB_SCRIPT_UNKNOWN);
    VALUE(HB_SCRIPT_ARABIC);
    VALUE(HB_SCRIPT_HEBREW);
    VALUE(HB_SCRIPT_HAN);
    VALUE(HB_SCRIPT_HIRAGANA);
    VALUE(HB_SCRIPT_KATAKANA);
    VALUE(HB_SCRIPT_HANGUL);
    VALUE(HB_SCRIPT_LATIN);
    VALUE(HB_SCRIPT_CYRILLIC);
    VALUE(HB_SCRIPT_GREEK);
    VALUE(HB_SCRIPT_THAI);
    VALUE(HB_SCRIPT_DEVANAGARI);
    TAG(HB_TAG('n', 'o', 'r', 'm'));

    /* Fontconfig: what a pattern names, and the values it takes. */
    SIZE(FcFontSet);
    OFFSET(FcFontSet, nfont);
    OFFSET(FcFontSet, fonts);
    NAME(FC_FAMILY);
    NAME(FC_STYLE);
    NAME(FC_SLANT);
    NAME(FC_WEIGHT);
    NAME(FC_SIZE);
    NAME(FC_FILE);
    NAME(FC_INDEX);
    NAME(FC_SPACING);
    NAME(FC_ANTIALIAS);
    NAME(FC_HINT_STYLE);
    NAME(FC_HINTING);
    NAME(FC_AUTOHINT);
    NAME(FC_SCALABLE);
    NAME(FC_COLOR);
    NAME(FC_DPI);
    NAME(FC_RGBA);
    NAME(FC_CHARSET);
    NAME(FC_EMBOLDEN);
    NAME(FC_EMBEDDED_BITMAP);
    NAME(FC_LANG);
    NAME(FC_FONT_FEATURES);
    NAME(FC_WIDTH);
    NAME(FC_PIXEL_SIZE);
    NAME(FC_FULLNAME);
    NAME(FC_POSTSCRIPT_NAME);
    VALUE(FC_HINT_NONE);
    VALUE(FC_HINT_SLIGHT);
    VALUE(FC_HINT_MEDIUM);
    VALUE(FC_HINT_FULL);
    VALUE(FC_RGBA_UNKNOWN);
    VALUE(FC_RGBA_RGB);
    VALUE(FC_RGBA_VRGB);
    VALUE(FcResultTypeMismatch);
    VALUE(FcResultNoId);
    VALUE(FcResultOutOfMemory);

    /* FriBidi: where its headers are. A distribution's have their own
       configuration header; the sources' are told to do without it. */
#if __has_include(<fribidi.h>)
    printf("fribidi = present\n");
#define DONT_HAVE_FRIBIDI_CONFIG_H
#include <fribidi.h>
    SIZE(FriBidiChar);
    SIZE(FriBidiStrIndex);
    SIZE(FriBidiCharType);
    SIZE(FriBidiParType);
    SIZE(FriBidiLevel);
    VALUE(FRIBIDI_PAR_LTR);
    VALUE(FRIBIDI_PAR_RTL);
    VALUE(FRIBIDI_PAR_ON);
#else
    printf("fribidi = absent\n");
#endif
    NAME(FC_FONTVERSION);
    VALUE(FC_WEIGHT_THIN);
    VALUE(FC_WEIGHT_EXTRALIGHT);
    VALUE(FC_WEIGHT_LIGHT);
    VALUE(FC_WEIGHT_MEDIUM);
    VALUE(FC_WEIGHT_SEMIBOLD);
    VALUE(FC_WEIGHT_EXTRABOLD);
    VALUE(FC_WEIGHT_BLACK);
    VALUE(HB_MEMORY_MODE_DUPLICATE);
    VALUE(HB_SCRIPT_UNKNOWN);
    VALUE(FC_WEIGHT_REGULAR);
    VALUE(FC_WEIGHT_BOLD);
    VALUE(FC_SLANT_ROMAN);
    VALUE(FC_SLANT_ITALIC);
    VALUE(FC_SLANT_OBLIQUE);
    VALUE(FC_PROPORTIONAL);
    VALUE(FC_MONO);
    VALUE(FC_WIDTH_NORMAL);
    VALUE(FcMatchPattern);
    VALUE(FcResultMatch);
    VALUE(FcResultNoMatch);
    return 0;
}
