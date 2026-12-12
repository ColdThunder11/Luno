// Fontconfig (libfontconfig) is called through source-generated imports: it
// finds the font files of the system for a family, a weight, a slant, and
// for the characters a text has that the font of its style has no glyphs
// for. Everything it gives is an opaque pointer. Its enums are C ints.

using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

/// <summary>A set of patterns: the fonts of a sort, in its order.</summary>
[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct FcFontSet
{
    [FieldOffset(0)] public int Count;
    [FieldOffset(8)] public nint Fonts; // FcPattern*[]
}

/// <summary>The names of what a pattern says of a font.</summary>
internal static class FcObject
{
    public const string Family = "family";
    public const string Style = "style";
    public const string Slant = "slant";
    public const string Weight = "weight";
    public const string Size = "size";
    public const string PixelSize = "pixelsize";
    public const string File = "file";
    public const string Index = "index";
    public const string Spacing = "spacing";
    public const string Antialias = "antialias";
    public const string HintStyle = "hintstyle";
    public const string Hinting = "hinting";
    public const string Autohint = "autohint";
    public const string Scalable = "scalable";
    public const string Color = "color";
    public const string Dpi = "dpi";
    public const string Charset = "charset";
    public const string EmbeddedBitmap = "embeddedbitmap";
    public const string Lang = "lang";
    public const string Width = "width";
    public const string Rgba = "rgba";
}

/// <summary>The values a pattern's properties take.</summary>
internal static class FcValue
{
    public const int False = 0;
    public const int True = 1;

    public const int MatchPattern = 0;
    public const int ResultMatch = 0;
    public const int ResultNoMatch = 1;
    public const int ResultTypeMismatch = 2;
    public const int ResultNoId = 3;

    public const int WeightThin = 0;
    public const int WeightExtraLight = 40;
    public const int WeightLight = 50;
    public const int WeightRegular = 80;
    public const int WeightMedium = 100;
    public const int WeightSemiBold = 180;
    public const int WeightBold = 200;
    public const int WeightExtraBold = 205;
    public const int WeightBlack = 210;

    public const int SlantRoman = 0;
    public const int SlantItalic = 100;
    public const int SlantOblique = 110;

    public const int Proportional = 0;
    public const int Mono = 100;

    public const int HintNone = 0;
    public const int HintSlight = 1;
    public const int HintMedium = 2;
    public const int HintFull = 3;

    public const int RgbaUnknown = 0;
    public const int RgbaRgb = 1;
    public const int RgbaVerticalRgb = 3;
}

internal static unsafe partial class FontConfig
{
    /// <summary>The system's font configuration with its fonts loaded: it
    /// loads them from the system's and the user's configuration, which
    /// takes the first of it a moment.</summary>
    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcInitLoadConfigAndFonts")]
    internal static partial nint InitLoadConfigAndFonts();

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcConfigDestroy")]
    internal static partial void ConfigDestroy(nint config);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternCreate")]
    internal static partial nint PatternCreate();

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternDestroy")]
    internal static partial void PatternDestroy(nint pattern);

    /// <summary>Adds a value to a property: the second of a property is
    /// after the first, as a second choice.</summary>
    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternAddString", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int PatternAddString(nint pattern, string property, string value);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternAddInteger", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int PatternAddInteger(nint pattern, string property, int value);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternAddDouble", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int PatternAddDouble(nint pattern, string property, double value);

    /// <summary>The n-th string of a property: a value the pattern owns,
    /// as UTF-8. Null where the pattern has no such value.</summary>
    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternGetString", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int PatternGetString(nint pattern, string property, int n, out nint value);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternGetInteger", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int PatternGetInteger(nint pattern, string property, int n, out int value);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternGetBool", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int PatternGetBool(nint pattern, string property, int n, out int value);

    /// <summary>Rewrites a pattern by the configuration: generic families
    /// become the system's fonts for them.</summary>
    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcConfigSubstitute", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int ConfigSubstitute(nint config, nint pattern, int kind);

    /// <summary>Adds to a pattern what it leaves out: the rendering the
    /// system is configured for, and a size.</summary>
    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcDefaultSubstitute")]
    internal static partial void DefaultSubstitute(nint pattern);

    /// <summary>The font that fits a pattern best: null where none is loaded.</summary>
    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcFontMatch")]
    internal static partial nint FontMatch(nint config, nint pattern, out int result);

    /// <summary>All the fonts that fit a pattern, the best first: a set to
    /// destroy, or null.</summary>
    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcFontSort")]
    internal static partial nint FontSort(nint config, nint pattern, int trim, nint charset, out int result);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcFontSetDestroy")]
    internal static partial void FontSetDestroy(nint set);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcLangSetCreate")]
    internal static partial nint LangSetCreate();

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcLangSetDestroy")]
    internal static partial void LangSetDestroy(nint langSet);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcLangSetAddLang", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int LangSetAddLang(nint langSet, string lang);

    [LibraryImport("libfontconfig.so.1", EntryPoint = "FcPatternAddLangSet", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int PatternAddLangSet(nint pattern, string property, nint langSet);
}
