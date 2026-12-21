// FreeType + Fontconfig + HarfBuzz + FriBidi implementation of ITextEngine
// for Linux: the system's fonts as fontconfig matches them, cut into runs by
// direction, script and font, shaped by HarfBuzz where the system has it and
// glyph by glyph otherwise, wrapped where the Unicode line breaking rules let
// a line break, and rasterized by FreeType. Zero third-party dependencies:
// every binding is hand-written, in Interop.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Luno.Linux.Interop;
using Luno.Scene;
using Luno.Text;

namespace Luno.Linux.Text;

/// <summary>FreeType implementation of <see cref="ITextEngine"/> for Linux,
/// with Fontconfig, HarfBuzz and FriBidi.</summary>
public sealed unsafe class FreeTypeEngine : ITextEngine
{
    private const int BitmapFormat = 0x62697473;    // 'bits': a glyph rendered to pixels
    private const float ShapingUnit = 1f / 64f;     // shaping positions are in 26.6
    private const int LargestGlyph = 4096;

    /// <summary>Luno's generic families as fontconfig names them: it has no
    /// system-ui, which is the desktop's sans-serif.</summary>
    private static readonly Dictionary<string, string> Generics = new(StringComparer.OrdinalIgnoreCase)
    {
        ["system-ui"] = "sans-serif",
        ["ui-sans-serif"] = "sans-serif",
        ["ui-serif"] = "serif",
        ["ui-monospace"] = "monospace",
    };

    private readonly object _gate = new();
    private readonly FontMatcher _matcher;
    private readonly Dictionary<(string Path, long Index), Face> _faces = [];
    private readonly Dictionary<nint, Face> _faceByHandle = [];
    private readonly Dictionary<(Face Face, float Size), Font> _fonts = [];
    private readonly Dictionary<Font, FontMatcher.Match> _rendering = [];
    private readonly Dictionary<(FontMatcher.Match Match, uint Character), Face> _fallbackFaces = [];
    private readonly Dictionary<string, nint> _languages = [];
    private nint _library;
    private nint _buffer;              // HarfBuzz's, shaped in again and again
    private readonly nint _language;   // the environment's, as HarfBuzz keeps it
    private nint _sizedFace;           // the face whose size was set last
    private int _sizedSize;
    private int _lastScript;           // of the item made last: what one of no script of its own reads with
    private bool _disposed;

    /// <summary>A font file's face as FreeType opened it, at every size: a
    /// size is set as its glyphs are loaded.</summary>
    private sealed class Face(nint handle, nint glyphSlot, ushort unitsPerEm, bool color, bool kerning)
    {
        public nint Handle { get; } = handle;
        public nint GlyphSlot { get; } = glyphSlot;
        public nint HarfBuzzFace;
        public ushort UnitsPerEm { get; } = unitsPerEm;
        public bool Color { get; } = color;
        public bool Kerning { get; } = kerning;
        public Metrics Metrics;
        public readonly Dictionary<int, nint> ShapingFonts = [];
    }

    /// <summary>A face's metrics, as fractions of its em.</summary>
    private struct Metrics
    {
        public float Ascent, Descent, LineGap;
        public float UnderlineTop, UnderlineThickness, StrikeTop, StrikeThickness, CapHeight;
    }

    /// <summary>A run of text shaped one at a time: of one direction, one
    /// script, one style and one font.</summary>
    private sealed class Item(Face face, Font font, int script, byte level, TextStyle style, int from, int to)
    {
        public Face Face { get; } = face;
        public Font Font { get; } = font;
        public int Script { get; } = script;
        public byte Level { get; } = level;
        public string Lang { get; } = style.Lang ?? "";
        public float LetterSpacing { get; } = style.LetterSpacing;
        public int Start { get; } = from;
        public int End { get; } = to;
        public LaidGlyph[] Glyphs { get; set; } = [];
    }

    /// <summary>A glyph as shaping laid it, in the order its text reads.</summary>
    private struct LaidGlyph
    {
        public uint Id;
        public float Advance, OffsetX, OffsetY;
        public int Cluster;
    }

    /// <summary>The glyphs an item put on one line.</summary>
    private readonly record struct Part(Item Item, int First, int Last);

    public FreeTypeEngine()
    {
        NativeProbe.Require("libfreetype.so.6",
            "FT_Init_FreeType", "FT_Done_FreeType", "FT_New_Face", "FT_Done_Face", "FT_Set_Char_Size",
            "FT_Set_Transform", "FT_Load_Glyph", "FT_Get_Char_Index", "FT_Get_Advance", "FT_Get_Kerning",
            "FT_Get_Sfnt_Table", "FT_Select_Charmap");
        NativeProbe.Require("libfontconfig.so.1",
            "FcInitLoadConfigAndFonts", "FcConfigDestroy", "FcPatternCreate", "FcPatternDestroy",
            "FcPatternAddString", "FcPatternAddInteger", "FcPatternAddDouble", "FcPatternGetString",
            "FcPatternGetInteger", "FcPatternGetBool", "FcConfigSubstitute", "FcDefaultSubstitute",
            "FcFontMatch", "FcFontSort", "FcFontSetDestroy", "FcLangSetCreate", "FcLangSetDestroy",
            nameof(FontConfig.FcLangSetAdd), "FcPatternAddLangSet");
        if (FreeType.Init(out nint library) != 0 || library == 0)
        {
            throw new InvalidOperationException("FreeType could not start.");
        }
        _library = library;
        try
        {
            _matcher = new FontMatcher();
        }
        catch
        {
            _ = FreeType.Done(library);
            _library = 0;
            throw;
        }
        if (HarfBuzz.Present)
        {
            _buffer = HarfBuzz.CreateBuffer();
            _language = HarfBuzz.DefaultLanguage();
        }
    }

    public Font ResolveFont(in TextStyle style)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return FontOf(Match(in style), style.Size);
        }
    }

    public ShapedLine[] ShapeParagraph(string paragraph, in TextStyle style, ReadOnlySpan<TextSpan> spans, float maxWidth, bool rtl = false)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (paragraph.Length == 0)
            {
                return [new ShapedLine(0, 0, [], 0f)];
            }
            List<Item> items = Itemize(paragraph, style, spans, Bidi.Levels(paragraph, rtl));
            foreach (Item item in items)
            {
                Shape(item, paragraph);
            }
            return LayOut(paragraph, items, maxWidth > 0f ? LineBreak.Opportunities(paragraph) : [], maxWidth);
        }
    }

    public GlyphBitmap RasterizeGlyph(Font font, uint glyphId, float scale, float dx, bool subpixel)
    {
        _ = subpixel;   // text is drawn in shades of gray, on every screen
        lock (_gate)
        {
            if (scale <= 0f || !_faceByHandle.TryGetValue(font.NativeHandle, out Face? face)
                || !_rendering.TryGetValue(font, out FontMatcher.Match? match))
            {
                return default;
            }
            int size = (int)MathF.Round(font.Size * scale * 64f);
            if (size <= 0)
            {
                return default;
            }
            if (face.Handle != _sizedFace || size != _sizedSize)
            {
                _ = FreeType.SetCharSize(face.Handle, size, size, 72, 72);
                _sizedFace = face.Handle;
                _sizedSize = size;
            }
            bool positioned = match.Positioned && !face.Color;
            FtVector delta = default;
            if (positioned && dx != 0f)
            {
                delta.X = (long)MathF.Round(dx * 64f);
            }
            FreeType.SetTransform(face.Handle, 0, positioned ? &delta : null);
            int flags = FtLoad.Render | match.LoadFlags | (face.Color ? FtLoad.Color : FtLoad.NoBitmap);
            if (FreeType.LoadGlyph(face.Handle, glyphId, flags) != 0)
            {
                return default;
            }
            FtGlyphSlot slot = *(FtGlyphSlot*)face.GlyphSlot;
            return slot.Format == BitmapFormat ? ReadBitmap(in slot) : default;
        }
    }

    public int SubpixelBins(Font font, float scale, bool subpixel)
    {
        _ = scale;
        _ = subpixel;
        lock (_gate)
        {
            return !font.IsColor && _rendering.TryGetValue(font, out FontMatcher.Match? match) && match.Positioned ? 4 : 1;
        }
    }

    public float SnapBaseline(float y) => MathF.Round(y);

    /// <summary>FreeType's gray has no gamma of its own: the text is blended
    /// as the sRGB one, with the contrast a screen of shades of gray is given.</summary>
    public (TextParams Params, bool Subpixel) GetTextParams() =>
        (new TextParams { GammaRatios = Luno.Scene.Scene.GammaRatios(2.2f), Contrast = 0.5f }, false);

    // Fonts.

    /// <summary>The font fontconfig has for the style.</summary>
    private FontMatcher.Match Match(in TextStyle style)
    {
        return _matcher.For(Families(style.Family), FontMatcher.Weight((int)style.Weight), style.Italic, style.Lang ?? "", style.Size);
    }

    /// <summary>The families of a request as fontconfig names them, the
    /// first first, as one comma-separated list: Luno's generic families
    /// are its, and a list with nothing in it is the sans-serif.</summary>
    internal static string Families(string familyList)
    {
        if (string.IsNullOrWhiteSpace(familyList))
        {
            return "sans-serif";
        }
        var names = new List<string>();
        foreach (string raw in familyList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string name = raw.Trim('"', '\'');
            names.Add(Generics.TryGetValue(name, out string? generic) ? generic : name);
        }
        return names.Count != 0 ? string.Join(',', names) : "sans-serif";
    }

    private Font FontOf(FontMatcher.Match match, float size)
    {
        return FontOf(OpenFace(match.Path, match.Index), size, match);
    }

    /// <summary>The face of a font file, opened once for the engine.</summary>
    private Face OpenFace(string path, long index)
    {
        var key = (path, index);
        if (_faces.TryGetValue(key, out Face? face))
        {
            return face;
        }
        if (FreeType.NewFace(_library, path, (nint)index, out nint handle) != 0 || handle == 0)
        {
            throw new InvalidOperationException($"FreeType could not open the font '{path}'.");
        }
        try
        {
            FtFace info = *(FtFace*)handle;
            if (info.Charmap == 0)
            {
                _ = FreeType.SelectCharmap(handle, FreeType.EncodingUnicode);
            }
            ushort unitsPerEm = info.UnitsPerEm > 0 ? info.UnitsPerEm : (ushort)1000;
            face = new Face(handle, info.Glyph, unitsPerEm, (info.FaceFlags & FtFaceFlags.Color) != 0, (info.FaceFlags & FtFaceFlags.Kerning) != 0)
            {
                Metrics = ReadMetrics(handle, info, unitsPerEm),
                HarfBuzzFace = HarfBuzz.Present ? HarfBuzz.FaceFor(handle) : 0,
            };
        }
        catch
        {
            _ = FreeType.DoneFace(handle);
            throw;
        }
        _faces[key] = face;
        _faceByHandle[handle] = face;
        return face;
    }

    /// <summary>A face's metrics as fractions of its em. The line's are the
    /// ones the font asks for in its OS/2 table, or its header's; the
    /// underline is its post table's; a strike and a capital's height are
    /// looked for where the font has them, and measured or estimated where
    /// it has none.</summary>
    private static Metrics ReadMetrics(nint handle, FtFace info, ushort unitsPerEm)
    {
        nint os2 = FreeType.GetSfntTable(handle, FtTables.Os2);
        nint header = FreeType.GetSfntTable(handle, FtTables.Hhea);
        nint post = FreeType.GetSfntTable(handle, FtTables.Post);
        float ascent = info.Ascender, descent = -info.Descender, lineGap = info.Height - info.Ascender + info.Descender;
        float underlineTop = info.UnderlinePosition, underlineThickness = info.UnderlineThickness;
        float strikeTop = 0f, strikeThickness = 0f, capHeight = 0f;
        if (os2 != 0)
        {
            FtOs2 table = *(FtOs2*)os2;
            if (table.UseTypoMetrics)
            {
                ascent = table.TypoAscender;
                descent = -table.TypoDescender;
                lineGap = table.TypoLineGap;
            }
            else
            {
                ascent = table.WinAscent;
                descent = table.WinDescent;
                lineGap = header != 0 ? ((FtHhea*)header)->LineGap : table.TypoLineGap;
            }
            strikeTop = table.StrikeoutPosition;
            strikeThickness = table.StrikeoutSize;
            if (table.Version >= 2)
            {
                capHeight = table.CapHeight;
            }
        }
        else if (header != 0)
        {
            FtHhea h = *(FtHhea*)header;
            ascent = h.Ascender;
            descent = -h.Descender;
            lineGap = h.LineGap;
        }
        if (post != 0)
        {
            FtPost p = *(FtPost*)post;
            underlineTop = p.UnderlinePosition;
            underlineThickness = p.UnderlineThickness;
        }
        if (underlineThickness <= 0f)
        {
            underlineThickness = unitsPerEm / 14f;
        }
        if (capHeight <= 0f)
        {
            // What the ink of a capital stands above the baseline, in font units.
            uint capital = FreeType.GetCharIndex(handle, 'H');
            if (capital != 0 && FreeType.LoadGlyph(handle, capital, FtLoad.NoScale) == 0)
            {
                capHeight = (*(FtGlyphSlot*)info.Glyph).InkTop;
            }
        }
        if (capHeight <= 0f)
        {
            capHeight = unitsPerEm * 0.7f;
        }
        if (strikeThickness <= 0f)
        {
            strikeThickness = underlineThickness;
        }
        if (strikeTop <= 0f)
        {
            strikeTop = capHeight * 0.36f;
        }
        if (ascent <= 0f && descent <= 0f)
        {
            ascent = unitsPerEm * 0.8f;
            descent = unitsPerEm * 0.2f;
        }
        float em = 1f / unitsPerEm;
        return new Metrics
        {
            Ascent = ascent * em,
            Descent = descent * em,
            LineGap = lineGap * em,
            UnderlineTop = underlineTop * em,
            UnderlineThickness = underlineThickness * em,
            StrikeTop = strikeTop * em,
            StrikeThickness = strikeThickness * em,
            CapHeight = capHeight * em,
        };
    }

    // Cutting text into what is shaped one at a time.

    private List<Item> Itemize(string text, in TextStyle style, ReadOnlySpan<TextSpan> spans, byte[] levels)
    {
        var items = new List<Item>();
        int from = 0;
        foreach (TextSpan span in spans)
        {
            int to = Math.Clamp(span.End, from, text.Length);
            if (to > from)
            {
                AddItems(items, text, from, to, With(span, style), levels);
            }
            from = to;
        }
        if (from < text.Length)
        {
            AddItems(items, text, from, text.Length, style, levels);
        }
        return items;
    }

    /// <summary>The style of the text a span is over: the span's on top of
    /// the paragraph's, where it says anything.</summary>
    private static TextStyle With(TextSpan span, TextStyle style)
    {
        return style with
        {
            Family = string.IsNullOrEmpty(span.Family) ? style.Family : span.Family,
            Size = span.Size > 0f ? span.Size : style.Size,
            Weight = span.Weight != 0 ? span.Weight : style.Weight,
            Italic = span.Italic ?? style.Italic,
        };
    }

    /// <summary>Cuts a styled range by direction, and each of those by font
    /// and by script: a character of no script of its own reads with the
    /// ones before it.</summary>
    private void AddItems(List<Item> items, string text, int from, int to, TextStyle style, byte[] levels)
    {
        FontMatcher.Match match = Match(in style);
        Face primary = OpenFace(match.Path, match.Index);
        var codes = new List<uint>();
        var starts = new List<int>();
        for (int i = from; i < to; i++)
        {
            starts.Add(i);
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < to && char.IsLowSurrogate(text[i + 1]))
            {
                codes.Add((uint)char.ConvertToUtf32(c, text[i + 1]));
                i++;
            }
            else
            {
                codes.Add(c);
            }
        }

        int levelStart = 0;
        while (levelStart < codes.Count)
        {
            byte level = levels[starts[levelStart]];
            int levelEnd = levelStart;
            while (levelEnd < codes.Count && levels[starts[levelEnd]] == level)
            {
                levelEnd++;
            }
            int itemAt = levelStart;
            Face itemFace = primary;
            int script = 0, itemScript = _lastScript;
            for (int k = levelStart; k < levelEnd; k++)
            {
                int characterScript = Scripts.Of(codes[k]);
                Face face = FaceFor(match, primary, codes[k]);
                if (k == itemAt)
                {
                    itemFace = face;   // the first character of an item decides its font
                }
                else if (face != itemFace || (characterScript != 0 && script != 0 && characterScript != script))
                {
                    AddItem(items, starts[itemAt], starts[k], itemFace, style, match, level, script != 0 ? script : itemScript);
                    itemAt = k;
                    itemFace = face;
                    itemScript = _lastScript;
                    script = 0;
                }
                if (characterScript != 0)
                {
                    script = characterScript;
                }
            }
            AddItem(items, starts[itemAt], levelEnd < codes.Count ? starts[levelEnd] : to, itemFace, style, match, level, script != 0 ? script : itemScript);
            levelStart = levelEnd;
        }
    }

    private void AddItem(List<Item> items, int from, int to, Face face, TextStyle style, FontMatcher.Match match, byte level, int script)
    {
        items.Add(new Item(face, FontOf(face, style.Size, match), script, level, style, from, to));
        _lastScript = script;
    }

    private Font FontOf(Face face, float size, FontMatcher.Match match)
    {
        var key = (face, size);
        if (_fonts.TryGetValue(key, out Font? font))
        {
            return font;
        }
        Metrics m = face.Metrics;
        float thickness = m.UnderlineThickness * size;
        font = new Font(size, m.Ascent * size, m.Descent * size, m.LineGap * size, face.Handle, face.Color,
            underlineTop: m.UnderlineTop * size,
            underlineThickness: thickness > 0f ? thickness : 1f,
            strikeTop: m.StrikeTop * size,
            strikeThickness: m.StrikeThickness * size > 0f ? m.StrikeThickness * size : thickness,
            capHeight: m.CapHeight * size);
        _fonts[key] = font;
        _rendering[font] = match;
        return font;
    }

    /// <summary>The face that has a glyph for the character: the style's
    /// where it has one, and otherwise the first of the fonts the system
    /// sorts after it for the style that does.</summary>
    private Face FaceFor(FontMatcher.Match match, Face primary, uint code)
    {
        if (CharUnicodeInfo.GetUnicodeCategory((int)code) is UnicodeCategory.Control or UnicodeCategory.Format
            || code is >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF)
        {
            return primary;   // it draws nothing, or says how the character before it is drawn
        }
        var key = (match, code);
        if (_fallbackFaces.TryGetValue(key, out Face? face))
        {
            return face;
        }
        face = primary;
        if (FreeType.GetCharIndex(primary.Handle, code) == 0)
        {
            foreach ((string path, long index) in match.Fallbacks(_matcher))
            {
                Face candidate = OpenFace(path, index);
                if (candidate != primary && FreeType.GetCharIndex(candidate.Handle, code) != 0)
                {
                    face = candidate;
                    break;
                }
            }
        }
        _fallbackFaces[key] = face;
        return face;
    }

    // Shaping.

    /// <summary>Lays the glyphs of the item out, in the order its text reads.</summary>
    private void Shape(Item item, string text)
    {
        int length = item.End - item.Start;
        bool rtl = (item.Level & 1) == 1;
        var glyphs = new LaidGlyph[length];
        int count = 0;
        nint font = HarfBuzz.Present ? ShapingFont(item.Face, item.Font.Size) : 0;
        if (font != 0)
        {
            fixed (char* characters = text)
            {
                HarfBuzz.PutText(_buffer, (ushort*)characters + item.Start, length, item.Script, rtl, Language(item.Lang), item.Start == 0, item.End == text.Length);
            }
            HarfBuzz.Shape(font, _buffer);
            HarfBuzz.GlyphsOf(_buffer, out HbGlyphInfo* infos, out HbGlyphPosition* positions, out count);
            if (count > glyphs.Length)
            {
                glyphs = new LaidGlyph[count];
            }
            for (int i = 0; i < count; i++)
            {
                // Shaping gives the glyphs as they are drawn, left to right: the order a right-to-left run reads in is the reverse of that.
                int at = rtl ? count - 1 - i : i;
                glyphs[i] = new LaidGlyph
                {
                    Id = infos[at].Codepoint,
                    Advance = positions[at].XAdvance * ShapingUnit,
                    OffsetX = positions[at].XOffset * ShapingUnit,
                    OffsetY = -positions[at].YOffset * ShapingUnit,
                    Cluster = item.Start + (int)infos[at].Cluster,
                };
            }
        }
        else
        {
            // Without HarfBuzz: the glyph the character maps to, as far as its advance, and its kerning with the one before, put it.
            float em = item.Font.Size / item.Face.UnitsPerEm;
            uint previous = 0;
            for (int i = 0; i < length; i++)
            {
                char c = text[item.Start + i];
                if (char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(text[item.Start + i - 1]))
                {
                    continue;
                }
                uint code = c;
                if (char.IsHighSurrogate(c) && i + 1 < length && char.IsLowSurrogate(text[item.Start + i + 1]))
                {
                    code = (uint)char.ConvertToUtf32(c, text[item.Start + i + 1]);
                }
                uint id = FreeType.GetCharIndex(item.Face.Handle, code);
                float advance = 0f;
                if (id != 0 && FreeType.GetAdvance(item.Face.Handle, id, FtLoad.NoScale, out long units) == 0)
                {
                    advance = units * em;
                    if (item.Face.Kerning && previous != 0 && FreeType.GetKerning(item.Face.Handle, previous, id, FtKerning.Unscaled, out FtVector kerning) == 0)
                    {
                        advance += kerning.X * em;
                    }
                }
                glyphs[count++] = new LaidGlyph { Id = id, Advance = advance, Cluster = item.Start + i };
                previous = id;
            }
        }
        Array.Resize(ref glyphs, count);
        item.Glyphs = glyphs;
    }

    /// <summary>A HarfBuzz font of the face at the size, with the em 64
    /// times the size in units: made once for the two.</summary>
    private static nint ShapingFont(Face face, float size)
    {
        int scale = (int)MathF.Round(size * 64f);
        if (face.ShapingFonts.TryGetValue(scale, out nint font))
        {
            return font;
        }
        font = face.HarfBuzzFace != 0 ? HarfBuzz.FontFor(face.HarfBuzzFace, scale) : 0;
        face.ShapingFonts[scale] = font;
        return font;
    }

    private nint Language(string tag)
    {
        if (tag.Length == 0)
        {
            return _language;
        }
        if (!_languages.TryGetValue(tag, out nint language))
        {
            _languages[tag] = language = HarfBuzz.Language(tag);
        }
        return language;
    }

    // Lines.

    /// <summary>Cuts the items into lines at most <paramref name="maxWidth"/>
    /// wide, at the break opportunities of <paramref name="breaks"/>: each
    /// line ends at the last one that fits, or, where none does, at the
    /// first after the line has overflowed. Lays the glyphs of each line
    /// out from its left edge.</summary>
    private static ShapedLine[] LayOut(string text, List<Item> items, bool[] breaks, float maxWidth)
    {
        int length = text.Length;
        var cursors = new int[items.Count];    // the glyph each item is at
        var lines = new List<ShapedLine>();
        var parts = new List<Part>();
        int lineStart = 0;
        while (true)
        {
            float pen = 0f;
            bool overflowed = false;
            int breakAt = -1, overflowAt = -1;
            for (int i = 0; i < items.Count && overflowAt < 0; i++)
            {
                Item item = items[i];
                LaidGlyph[] glyphs = item.Glyphs;
                for (int g = cursors[i]; g < glyphs.Length; g++)
                {
                    LaidGlyph glyph = glyphs[g];
                    if (overflowed)
                    {
                        if (glyph.Cluster > lineStart && breaks.Length > 0 && breaks[glyph.Cluster])
                        {
                            overflowAt = glyph.Cluster;
                            break;
                        }
                    }
                    else if (glyph.Cluster > lineStart && breaks.Length > 0 && breaks[glyph.Cluster])
                    {
                        breakAt = glyph.Cluster;
                    }
                    pen += glyph.Advance + item.LetterSpacing;
                    if (pen > maxWidth)
                    {
                        overflowed = true;
                    }
                }
            }
            int lineEnd = !overflowed ? length : breakAt > lineStart ? breakAt : overflowAt > lineStart ? overflowAt : length;

            parts.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                Item item = items[i];
                int first = cursors[i];
                int last = FirstGlyphAt(item.Glyphs, first, lineEnd);
                cursors[i] = last;
                if (last > first)
                {
                    parts.Add(new Part(item, first, last));
                }
            }
            lines.Add(Compose(text, lineStart, lineEnd, parts, lineEnd < length));
            if (lineEnd >= length)
            {
                return [.. lines];
            }
            lineStart = lineEnd;
        }
    }

    /// <summary>The first glyph of <paramref name="glyphs"/>, from <paramref name="from"/>,
    /// whose cluster is at or after <paramref name="cluster"/>. Clusters
    /// are in the order the text reads, so it is the rest's first.</summary>
    private static int FirstGlyphAt(LaidGlyph[] glyphs, int from, int cluster)
    {
        int i = from;
        while (i < glyphs.Length && glyphs[i].Cluster < cluster)
        {
            i++;
        }
        return i;
    }

    /// <summary>The glyphs the items put on one line, <paramref name="parts"/>,
    /// in the order they are drawn in, from the line's left edge.</summary>
    private static ShapedLine Compose(string text, int lineStart, int lineEnd, List<Part> parts, bool wrapped)
    {
        // The spaces a line that wraps ends in hang past its end: they take no room.
        int hangFrom = lineEnd;
        while (wrapped && hangFrom > lineStart && text[hangFrom - 1] == ' ')
        {
            hangFrom--;
        }
        Bidi.Reorder(CollectionsMarshal.AsSpan(parts), static part => part.Item.Level);

        var runs = new ShapedRun[parts.Count];
        float pen = 0f;
        for (int i = 0; i < parts.Count; i++)
        {
            Part part = parts[i];
            Item item = part.Item;
            bool rtl = (item.Level & 1) == 1;
            int count = part.Last - part.First;
            var shaped = new ShapedGlyph[count];
            float advance = 0f;
            for (int k = 0; k < count; k++)
            {
                // A right-to-left run is drawn from its last glyph back.
                LaidGlyph glyph = item.Glyphs[rtl ? part.Last - 1 - k : part.First + k];
                float width = glyph.Cluster >= hangFrom ? 0f : glyph.Advance + item.LetterSpacing;
                shaped[k] = new ShapedGlyph
                {
                    Font = item.Font,
                    GlyphId = glyph.Id,
                    X = pen + advance + glyph.OffsetX,
                    Y = glyph.OffsetY,
                    Advance = width,
                    Cluster = glyph.Cluster,
                    IsRtl = rtl,
                };
                advance += width;
            }
            pen += advance;
            runs[i] = new ShapedRun(item.Font, Math.Max(item.Start, lineStart), Math.Min(item.End, lineEnd), shaped);
        }
        return new ShapedLine(lineStart, lineEnd, runs, pen);
    }

    // Rasterizing.

    /// <summary>The pixels of the glyph FreeType rendered last.</summary>
    private static GlyphBitmap ReadBitmap(in FtGlyphSlot slot)
    {
        FtBitmap bitmap = slot.Bitmap;
        int width = (int)bitmap.Width, height = (int)bitmap.Rows;
        if (bitmap.Buffer == 0 || width <= 0 || height <= 0 || width > LargestGlyph || height > LargestGlyph)
        {
            return default;
        }
        byte* source = (byte*)bitmap.Buffer;
        int pitch = bitmap.Pitch;
        bool bottomUp = pitch < 0;
        if (bottomUp)
        {
            pitch = -pitch;
        }
        byte* Row(int y) => source + (bottomUp ? height - 1 - y : y) * pitch;

        bool color = bitmap.PixelMode == FtPixelMode.Bgra;
        var pixels = new byte[width * height * (color ? 4 : 1)];
        fixed (byte* target = pixels)
        {
            if (color)
            {
                for (int y = 0; y < height; y++)
                {
                    // Blue, green, red and alpha to red, green, blue and alpha: premultiplied both ways.
                    byte* from = Row(y);
                    byte* to = target + y * width * 4;
                    for (int x = 0; x < width; x++)
                    {
                        to[0] = from[2];
                        to[1] = from[1];
                        to[2] = from[0];
                        to[3] = from[3];
                        from += 4;
                        to += 4;
                    }
                }
            }
            else
            {
                for (int y = 0; y < height; y++)
                {
                    byte* from = Row(y);
                    byte* to = target + y * width;
                    switch (bitmap.PixelMode)
                    {
                        case FtPixelMode.Gray:
                            for (int x = 0; x < width; x++)
                            {
                                to[x] = from[x];
                            }
                            break;
                        case FtPixelMode.Mono:
                            for (int x = 0; x < width; x++)
                            {
                                to[x] = (from[x >> 3] & (0x80 >> (x & 7))) != 0 ? (byte)255 : (byte)0;
                            }
                            break;
                        case FtPixelMode.Gray2:
                            for (int x = 0; x < width; x++)
                            {
                                to[x] = (byte)(((from[x >> 2] >> (6 - (x & 3) * 2)) & 3) * 85);
                            }
                            break;
                        case FtPixelMode.Gray4:
                            for (int x = 0; x < width; x++)
                            {
                                to[x] = (byte)(((from[x >> 1] >> (4 - (x & 1) * 4)) & 15) * 17);
                            }
                            break;
                        default:
                            return default;
                    }
                }
            }
        }
        // FreeType says how far the bitmap's top stands above the baseline: Luno counts down from it.
        return new GlyphBitmap(slot.BitmapLeft, -slot.BitmapTop, width, height, pixels, color, false);
    }

    // Lifetime.

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_buffer != 0)
            {
                HarfBuzz.DestroyBuffer(_buffer);
                _buffer = 0;
            }
            foreach (Face face in _faces.Values)
            {
                foreach (nint font in face.ShapingFonts.Values)
                {
                    HarfBuzz.DestroyFont(font);
                }
                if (face.HarfBuzzFace != 0)
                {
                    HarfBuzz.DestroyFace(face.HarfBuzzFace);
                }
                _ = FreeType.DoneFace(face.Handle);
            }
            _faces.Clear();
            _faceByHandle.Clear();
            _fonts.Clear();
            _rendering.Clear();
            _fallbackFaces.Clear();
            _languages.Clear();
            if (_library != 0)
            {
                _ = FreeType.Done(_library);
                _library = 0;
            }
            _matcher.Dispose();
        }
    }
}
