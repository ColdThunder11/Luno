// Fontconfig (libfontconfig) as the text engine asks it for fonts: which
// font file and face a family, a weight and a slant are, in the order the
// system prefers them, and how the system has them rendered. A generic
// family is fontconfig's to answer: it knows what the desktop's is.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Luno.Linux.Interop;

namespace Luno.Linux.Text;

/// <summary>Asks fontconfig for the fonts of a request, and keeps what it
/// answered.</summary>
internal sealed unsafe class FontMatcher : IDisposable
{
    /// <summary>The font fontconfig chose for a request: its file and its
    /// face, with how the system has it rendered.</summary>
    internal sealed class Match(nint pattern, string path, long index)
    {
        /// <summary>The request as fontconfig rewrote it: what its fonts
        /// are sorted by, and what it says of the rendering.</summary>
        private readonly nint _pattern = pattern;
        private (string Path, long Index)[]? _fallbacks;

        public string Path { get; } = path;
        public long Index { get; } = index;

        /// <summary>What glyphs of it are loaded with, beyond rendering
        /// them: how far they are hinted.</summary>
        public int LoadFlags { get; internal init; }

        /// <summary>Whether a glyph may stand a fraction of a pixel from
        /// the last: it is where nothing snaps it to whole pixels.</summary>
        public bool Positioned { get; internal init; }

        internal (string Path, long Index)[] Fallbacks(FontMatcher matcher)
        {
            return _fallbacks ??= matcher.Sort(_pattern);
        }

        /// <summary>Gives the request back to fontconfig: it is what kept
        /// the pattern alive.</summary>
        internal void Release() => FontConfig.PatternDestroy(_pattern);
    }

    private nint _config;
    private readonly Dictionary<string, Match> _matches = [];

    internal FontMatcher()
    {
        _config = FontConfig.InitLoadConfigAndFonts();
        if (_config == 0)
        {
            throw new InvalidOperationException("Fontconfig could not load its configuration.");
        }
    }

    /// <summary>The font of the families, the first of which is preferred:
    /// a weight as fontconfig gives it (<see cref="Weight"/>), and a slant.
    /// What it says of the rendering is for the pixel size, which the
    /// configuration may go by.</summary>
    internal Match For(string families, int weight, bool italic, string lang, float pixelSize)
    {
        string key = string.Create(CultureInfo.InvariantCulture, $"{families}\n{weight}\n{italic}\n{lang}");
        if (_matches.TryGetValue(key, out Match? match))
        {
            return match;
        }
        nint pattern = FontConfig.PatternCreate();
        try
        {
            foreach (string family in families.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                _ = FontConfig.PatternAddString(pattern, FcObject.Family, family);
            }
            _ = FontConfig.PatternAddInteger(pattern, FcObject.Weight, weight);
            _ = FontConfig.PatternAddInteger(pattern, FcObject.Slant, italic ? FcValue.SlantItalic : FcValue.SlantRoman);
            _ = FontConfig.PatternAddDouble(pattern, FcObject.PixelSize, pixelSize);
            if (lang.Length != 0)
            {
                nint languages = FontConfig.LangSetCreate();
                if (languages == 0) throw new InvalidOperationException("Fontconfig could not create a language set.");
                try
                {
                    if (FontConfig.FcLangSetAdd(languages, lang) == 0 ||
                        FontConfig.PatternAddLangSet(pattern, FcObject.Lang, languages) == 0)
                        throw new InvalidOperationException($"Fontconfig could not add language '{lang}'.");
                }
                finally
                {
                    FontConfig.LangSetDestroy(languages);
                }
            }
            _ = FontConfig.ConfigSubstitute(_config, pattern, FcValue.MatchPattern);
            FontConfig.DefaultSubstitute(pattern);
            nint found = FontConfig.FontMatch(_config, pattern, out int result);
            if (found == 0)
            {
                throw new InvalidOperationException("Fontconfig has no font for the text.");
            }
            try
            {
                if (Read(found, out string? path, out long index) || Read(pattern, out path, out index))
                {
                    match = new Match(pattern, path!, index)
                    {
                        LoadFlags = LoadFlags(found, out bool positioned),
                        Positioned = positioned,
                    };
                    pattern = 0;   // the match keeps it
                }
            }
            finally
            {
                FontConfig.PatternDestroy(found);
            }
        }
        finally
        {
            if (pattern != 0)
            {
                FontConfig.PatternDestroy(pattern);
            }
        }
        if (match == null)
        {
            throw new InvalidOperationException("Fontconfig answered with no font file.");
        }
        _matches[key] = match;
        return match;
    }

    /// <summary>A weight as CSS gives it, 100 thin to 900 black, as
    /// fontconfig gives it: its own at the nine steps of CSS, and between
    /// two steps as far between them as the weight is.</summary>
    internal static int Weight(int css)
    {
        // The steps of fontconfig, for the weights 100, 200, ... 900.
        ReadOnlySpan<int> steps = [0, 40, 50, 80, 100, 180, 200, 205, 210];
        css = Math.Clamp(css, 100, 900);
        int below = (css - 100) / 100, above = Math.Min(below + 1, steps.Length - 1);
        return steps[below] + (steps[above] - steps[below]) * (css - 100 - below * 100) / 100;
    }

    /// <summary>What glyphs are loaded with, as the system has the font
    /// rendered: without shades of gray, or unhinted, or hinted upright
    /// only. The last two let a glyph stand a fraction of a pixel from the
    /// last one, which is what a line laid out in points of its own needs
    /// at whatever scale it is drawn: a system asking for more hinting
    /// than that has the upright only.</summary>
    private static int LoadFlags(nint pattern, out bool positioned)
    {
        bool antialias = FontConfig.PatternGetBool(pattern, FcObject.Antialias, 0, out int value) != FcValue.ResultMatch || value != 0;
        bool hinting = FontConfig.PatternGetBool(pattern, FcObject.Hinting, 0, out value) == FcValue.ResultMatch && value != 0;
        bool autohint = FontConfig.PatternGetBool(pattern, FcObject.Autohint, 0, out value) == FcValue.ResultMatch && value != 0;
        _ = FontConfig.PatternGetInteger(pattern, FcObject.HintStyle, 0, out int hintStyle);
        if (!antialias)
        {
            positioned = false;
            return FtLoad.TargetMono | FtLoad.Monochrome;
        }
        positioned = true;
        if (!hinting || hintStyle == FcValue.HintNone)
        {
            return FtLoad.NoHinting;
        }
        return FtLoad.TargetLight | (autohint ? FtLoad.ForceAutohint : 0);
    }

    /// <summary>The fonts of the request in the order the system prefers
    /// them for it: the best first, as candidates for the characters the
    /// best has no glyph of.</summary>
    private (string Path, long Index)[] Sort(nint pattern)
    {
        nint set = FontConfig.FontSort(_config, pattern, 1, 0, out int result);
        var sorted = new List<(string Path, long Index)>();
        if (set != 0)
        {
            try
            {
                var fonts = *(FcFontSet*)set;
                var entries = (nint*)fonts.Fonts;
                for (int i = 0; i < fonts.Count; i++)
                {
                    if (Read(entries[i], out string? path, out long index))
                    {
                        sorted.Add((path!, index));
                    }
                }
            }
            finally
            {
                FontConfig.FontSetDestroy(set);
            }
        }
        return [.. sorted];
    }

    /// <summary>The file and the face of a pattern: false where it has no
    /// file, as a pattern fontconfig made up has none.</summary>
    private static bool Read(nint pattern, out string? path, out long index)
    {
        path = null;
        index = 0;
        if (FontConfig.PatternGetString(pattern, FcObject.File, 0, out nint file) != FcValue.ResultMatch || file == 0)
        {
            return false;
        }
        path = Marshal.PtrToStringUTF8(file);
        if (FontConfig.PatternGetInteger(pattern, FcObject.Index, 0, out int face) == FcValue.ResultMatch && face > 0)
        {
            index = face;
        }
        return path != null;
    }

    public void Dispose()
    {
        foreach (Match match in _matches.Values)
        {
            match.Release();
        }
        _matches.Clear();
        if (_config != 0)
        {
            FontConfig.ConfigDestroy(_config);
            _config = 0;
        }
    }
}
