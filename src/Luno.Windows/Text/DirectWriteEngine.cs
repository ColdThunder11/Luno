// Hand-written DirectWrite implementation of Luno.Text.ITextEngine.
// Uses IDWriteTextLayout + custom COM IDWriteTextRenderer ([UnmanagedCallersOnly])
// for font fallback (CJK, Latin, Emoji, RTL), shaping, and line breaking, and
// IDWriteGlyphRunAnalysis + IDWriteFactory2.TranslateColorGlyphRun for rasterization.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.Scene;
using Luno.Text;

namespace Luno.Windows.Text;

/// <summary>Windows DirectWrite implementation of <see cref="ITextEngine"/>.</summary>
public sealed unsafe class DirectWriteEngine : ITextEngine
{
    private static readonly Dictionary<string, string[]> GenericFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["system-ui"] = ["Segoe UI", "Microsoft YaHei UI", "Tahoma", "Arial"],
        ["sans-serif"] = ["Segoe UI", "Microsoft YaHei UI", "Arial"],
        ["serif"] = ["Georgia", "Times New Roman", "SimSun"],
        ["monospace"] = ["Cascadia Mono", "Consolas", "Courier New"],
    };

    // Custom COM IDWriteTextRenderer backed by static [UnmanagedCallersOnly] callbacks.
    private static readonly nint RendererComObject = CreateTextRendererComObject();
    private static readonly object DrawGate = new();
    private static List<CollectedRun>? _activeRuns;

    private nint _factory;
    private nint _factory2;
    private nint _factory3;
    private nint _systemCollection;
    private nint _renderingParams;
    private readonly string _defaultLocale;

    private readonly Dictionary<string, bool> _familyExists = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(nint Face, float Size), Font> _fonts = [];
    private readonly Dictionary<(string Family, FontWeight Weight, bool Italic, float Size), Font> _styleFonts = [];
    private readonly List<nint> _ownedFaces = [];

    private TextParams _textParams;
    private float _clearTypeLevel = 1f;
    private bool _clearTypeEnabled;
    private bool _isBgr;
    private bool _isAliased;
    private byte[] _scratch = [];
    private bool _disposed;

    public DirectWriteEngine()
    {
        Guid iid = DwGuids.IDWriteFactory;
        nint factory = 0;
        int hr = DwNative.DWriteCreateFactory(DwConst.FactoryTypeShared, &iid, &factory);
        if (hr < 0 || factory == 0)
        {
            throw new InvalidOperationException($"DWriteCreateFactory failed (HRESULT 0x{hr:X8})");
        }
        _factory = factory;
        _factory2 = DwNative.QueryInterface(_factory, in DwGuids.IDWriteFactory2);
        _factory3 = DwNative.QueryInterface(_factory, in DwGuids.IDWriteFactory3);

        nint collection = 0;
        hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int, int>)DwNative.Vtbl(_factory, 3))(_factory, &collection, 0);
        if (hr < 0 || collection == 0)
        {
            Dispose();
            throw new InvalidOperationException($"GetSystemFontCollection failed (HRESULT 0x{hr:X8})");
        }
        _systemCollection = collection;
        _defaultLocale = ResolveDefaultLocale();
        ReadRenderingSettings();
    }

    internal string DefaultLocale => _defaultLocale;

    private static string ResolveDefaultLocale()
    {
        // Query Windows directly so <InvariantGlobalization>true</InvariantGlobalization> (common in NativeAOT)
        // does not collapse CurrentUICulture to "" and force DirectWrite into en-US / Yu Gothic CJK fallback.
        const int maxLen = 85; // LOCALE_NAME_MAX_LENGTH
        char* buf = stackalloc char[maxLen];
        int len = DwNative.GetUserDefaultLocaleName(buf, maxLen);
        if (len > 1)
        {
            string nativeLoc = new(buf, 0, len - 1);
            if (!string.IsNullOrWhiteSpace(nativeLoc))
            {
                return nativeLoc;
            }
        }
        return CultureInfo.CurrentUICulture.Name is { Length: > 0 } loc ? loc : "en-US";
    }

    public Font ResolveFont(in TextStyle style)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string family = PickFamily(style.Family);
        var key = (family, style.Weight, style.Italic, style.Size);
        if (_styleFonts.TryGetValue(key, out Font? cached))
        {
            return cached;
        }

        nint face = MatchFontFace(family, (uint)style.Weight, style.Italic);
        if (face == 0)
        {
            face = MatchFontFace("Segoe UI", (uint)style.Weight, style.Italic);
        }
        if (face == 0)
        {
            face = MatchFontFace("Arial", (uint)FontWeight.Regular, false);
        }
        if (face == 0)
        {
            throw new InvalidOperationException($"DirectWrite could not resolve font family '{family}'.");
        }

        Font font = GetOrCreateFont(face, style.Size);
        DwNative.Release(face);
        _styleFonts[key] = font;
        return font;
    }

    public ShapedLine[] ShapeParagraph(string paragraph, in TextStyle style, ReadOnlySpan<TextSpan> spans, float maxWidth, bool rtl = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (paragraph.Length == 0)
        {
            return [new ShapedLine(0, 0, [], 0f)];
        }

        string family = PickFamily(style.Family);
        string locale = string.IsNullOrEmpty(style.Lang) ? _defaultLocale : style.Lang;

        nint format = CreateTextFormat(family, style.Size, (uint)style.Weight, style.Italic, locale);
        try
        {
            ((delegate* unmanaged[Stdcall]<nint, uint, int>)DwNative.Vtbl(format, 5))(
                format, maxWidth > 0f ? DwConst.WordWrappingEmergencyBreak : DwConst.WordWrappingNoWrap);
            ((delegate* unmanaged[Stdcall]<nint, uint, int>)DwNative.Vtbl(format, 6))(
                format, rtl ? DwConst.ReadingDirectionRtl : DwConst.ReadingDirectionLtr);

            float layoutW = maxWidth > 0f ? maxWidth : DwConst.MaxLayoutHeight;
            nint layout = CreateTextLayout(paragraph, format, layoutW, DwConst.MaxLayoutHeight);
            try
            {
                ApplySpans(layout, paragraph.Length, spans);
                DwLineMetrics[] lineMetrics = GetLineMetrics(layout);
                List<CollectedRun> rawRuns = CollectGlyphRuns(layout);
                return AssembleLines(paragraph.Length, lineMetrics, rawRuns);
            }
            finally
            {
                DwNative.Release(layout);
            }
        }
        finally
        {
            DwNative.Release(format);
        }
    }

    public GlyphBitmap RasterizeGlyph(Font font, uint glyphId, float scale, float dx, bool subpixel)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ushort index = (ushort)glyphId;
        float advance = 0f;
        var run = new DwGlyphRun
        {
            FontFace = font.NativeHandle,
            FontEmSize = font.Size * scale,
            GlyphCount = 1,
            GlyphIndices = &index,
            GlyphAdvances = &advance,
        };

        if (font.IsColor && TryRasterizeColorGlyph(ref run, dx, out GlyphBitmap colorBmp))
        {
            return colorBmp;
        }

        uint mode = _isAliased ? DwConst.RenderingModeAliased : DwConst.RenderingModeNaturalSymmetric;
        bool useSubpixel = subpixel && _clearTypeEnabled && !_isAliased;
        if (!TryAnalyzeRun(ref run, dx, 0f, mode, useSubpixel, out nint analysis, out DwRect bounds))
        {
            return default;
        }

        try
        {
            int w = bounds.Right - bounds.Left;
            int h = bounds.Bottom - bounds.Top;
            if (useSubpixel)
            {
                byte[]? sub = ReadSubpixelTexture(analysis, bounds, w, h);
                return sub is null ? default : new GlyphBitmap(bounds.Left, bounds.Top, w, h, sub, isColor: false, isSubpixel: true);
            }
            byte[]? alpha = ReadAlphaTexture(analysis, bounds, w, h);
            return alpha is null ? default : new GlyphBitmap(bounds.Left, bounds.Top, w, h, alpha);
        }
        finally
        {
            DwNative.Release(analysis);
        }
    }

    public int SubpixelBins(Font font, float scale, bool subpixel)
    {
        if (_isAliased) return 1;
        return subpixel && _clearTypeEnabled ? 6 : 4;
    }

    public float SnapBaseline(float y) => MathF.Round(y);

    public (TextParams Params, bool Subpixel) GetTextParams() =>
        _isAliased ? (default, false) : (_textParams, _clearTypeEnabled);

    private void ReadRenderingSettings()
    {
        nint rp = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)DwNative.Vtbl(_factory, 10))(_factory, &rp);
        if (hr >= 0 && rp != 0)
        {
            _renderingParams = rp;
            float gamma = ((delegate* unmanaged[Stdcall]<nint, float>)DwNative.Vtbl(rp, 3))(rp);
            float contrast = ((delegate* unmanaged[Stdcall]<nint, float>)DwNative.Vtbl(rp, 4))(rp);
            float grayContrast = contrast;
            nint rp1 = DwNative.QueryInterface(rp, in DwGuids.IDWriteRenderingParams1);
            if (rp1 != 0)
            {
                grayContrast = ((delegate* unmanaged[Stdcall]<nint, float>)DwNative.Vtbl(rp1, 8))(rp1);
                DwNative.Release(rp1);
            }
            _clearTypeLevel = ((delegate* unmanaged[Stdcall]<nint, float>)DwNative.Vtbl(rp, 5))(rp);
            uint geometry = ((delegate* unmanaged[Stdcall]<nint, uint>)DwNative.Vtbl(rp, 6))(rp);
            uint mode = ((delegate* unmanaged[Stdcall]<nint, uint>)DwNative.Vtbl(rp, 7))(rp);

            _textParams = new TextParams
            {
                GammaRatios = Scene.Scene.GammaRatios(gamma),
                Contrast = grayContrast,
                SubpixelContrast = contrast,
            };
            _isBgr = geometry == DwConst.PixelGeometryBgr;

            int smooth = 1;
            uint smoothType = DwConst.FeFontSmoothingClearType;
            DwNative.SystemParametersInfoW(DwConst.SpiGetFontSmoothing, 0, &smooth, 0);
            DwNative.SystemParametersInfoW(DwConst.SpiGetFontSmoothingType, 0, &smoothType, 0);

            _isAliased = smooth == 0 || mode == DwConst.RenderingModeAliased;
            _clearTypeEnabled = !_isAliased && smoothType == DwConst.FeFontSmoothingClearType && geometry != DwConst.PixelGeometryFlat;
        }
    }

    private string PickFamily(string familyList)
    {
        if (string.IsNullOrWhiteSpace(familyList))
        {
            familyList = "system-ui";
        }
        foreach (string raw in familyList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string name = raw.Trim('"', '\'');
            if (GenericFamilies.TryGetValue(name, out string[]? candidates))
            {
                foreach (string c in candidates)
                {
                    if (HasSystemFamily(c)) return c;
                }
            }
            else if (HasSystemFamily(name))
            {
                return name;
            }
        }
        return "Segoe UI";
    }

    private bool HasSystemFamily(string family)
    {
        if (_familyExists.TryGetValue(family, out bool exists))
        {
            return exists;
        }
        fixed (char* name = family)
        {
            uint index = 0;
            int found = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)DwNative.Vtbl(_systemCollection, 5))(
                _systemCollection, name, &index, &found);
            exists = hr >= 0 && found != 0;
        }
        _familyExists[family] = exists;
        return exists;
    }

    private nint MatchFontFace(string family, uint weight, bool italic)
    {
        uint index = 0;
        int exists = 0;
        fixed (char* name = family)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)DwNative.Vtbl(_systemCollection, 5))(
                _systemCollection, name, &index, &exists);
            if (hr < 0 || exists == 0) return 0;
        }
        nint fam = 0;
        if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)DwNative.Vtbl(_systemCollection, 4))(_systemCollection, index, &fam) < 0 || fam == 0)
        {
            return 0;
        }
        try
        {
            nint font = 0;
            uint style = italic ? DwConst.FontStyleItalic : DwConst.FontStyleNormal;
            if (((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, nint*, int>)DwNative.Vtbl(fam, 7))(
                fam, weight, DwConst.FontStretchNormal, style, &font) < 0 || font == 0)
            {
                return 0;
            }
            try
            {
                nint face = 0;
                if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)DwNative.Vtbl(font, 13))(font, &face) < 0)
                {
                    return 0;
                }
                return face;
            }
            finally
            {
                DwNative.Release(font);
            }
        }
        finally
        {
            DwNative.Release(fam);
        }
    }

    private Font GetOrCreateFont(nint face, float size)
    {
        var key = (face, size);
        if (_fonts.TryGetValue(key, out Font? existing))
        {
            return existing;
        }

        DwNative.AddRef(face);
        _ownedFaces.Add(face);

        DwFontMetrics m = default;
        ((delegate* unmanaged[Stdcall]<nint, DwFontMetrics*, void>)DwNative.Vtbl(face, 8))(face, &m);
        float em = size / Math.Max(m.DesignUnitsPerEm, (ushort)1);

        bool isColor = false;
        nint face2 = DwNative.QueryInterface(face, in DwGuids.IDWriteFontFace2);
        if (face2 != 0)
        {
            isColor = ((delegate* unmanaged[Stdcall]<nint, int>)DwNative.Vtbl(face2, 30))(face2) != 0;
            DwNative.Release(face2);
        }

        var font = new Font(
            size: size,
            ascent: m.Ascent * em,
            descent: m.Descent * em,
            lineGap: m.LineGap * em,
            nativeHandle: face,
            isColor: isColor,
            isThin: false,
            underlineTop: m.UnderlinePosition * em,
            underlineThickness: m.UnderlineThickness * em,
            strikeTop: m.StrikethroughPosition * em,
            strikeThickness: m.StrikethroughThickness * em,
            capHeight: m.CapHeight * em);
        _fonts[key] = font;
        return font;
    }

    private nint CreateTextFormat(string family, float size, uint weight, bool italic, string locale)
    {
        fixed (char* famPtr = family)
        fixed (char* locPtr = locale)
        {
            nint fmt = 0;
            uint style = italic ? DwConst.FontStyleItalic : DwConst.FontStyleNormal;
            int hr = ((delegate* unmanaged[Stdcall]<nint, char*, nint, uint, uint, uint, float, char*, nint*, int>)DwNative.Vtbl(_factory, 15))(
                _factory, famPtr, _systemCollection, weight, style, DwConst.FontStretchNormal, size, locPtr, &fmt);
            if (hr < 0 || fmt == 0)
            {
                throw new InvalidOperationException($"CreateTextFormat failed (HRESULT 0x{hr:X8})");
            }
            return fmt;
        }
    }

    private nint CreateTextLayout(string text, nint format, float maxWidth, float maxHeight)
    {
        fixed (char* textPtr = text)
        {
            nint layout = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, char*, uint, nint, float, float, nint*, int>)DwNative.Vtbl(_factory, 18))(
                _factory, textPtr, (uint)text.Length, format, maxWidth, maxHeight, &layout);
            if (hr < 0 || layout == 0)
            {
                throw new InvalidOperationException($"CreateTextLayout failed (HRESULT 0x{hr:X8})");
            }
            return layout;
        }
    }

    private void ApplySpans(nint layout, int textLength, ReadOnlySpan<TextSpan> spans)
    {
        int from = 0;
        foreach (TextSpan sp in spans)
        {
            int to = Math.Clamp(sp.End, from, textLength);
            int len = to - from;
            from = to;
            if (len <= 0) continue;

            ulong range = DwNative.TextRange(to - len, len);
            if (!string.IsNullOrEmpty(sp.Family))
            {
                string fam = PickFamily(sp.Family);
                fixed (char* fPtr = fam)
                {
                    ((delegate* unmanaged[Stdcall]<nint, char*, ulong, int>)DwNative.Vtbl(layout, 31))(layout, fPtr, range);
                }
            }
            if (sp.Weight != 0)
            {
                ((delegate* unmanaged[Stdcall]<nint, uint, ulong, int>)DwNative.Vtbl(layout, 32))(layout, (uint)sp.Weight, range);
            }
            if (sp.Italic is bool italic)
            {
                ((delegate* unmanaged[Stdcall]<nint, uint, ulong, int>)DwNative.Vtbl(layout, 33))(
                    layout, italic ? DwConst.FontStyleItalic : DwConst.FontStyleNormal, range);
            }
            if (sp.Size > 0f)
            {
                ((delegate* unmanaged[Stdcall]<nint, float, ulong, int>)DwNative.Vtbl(layout, 35))(layout, sp.Size, range);
            }
        }
    }

    private static DwLineMetrics[] GetLineMetrics(nint layout)
    {
        uint count = 0;
        ((delegate* unmanaged[Stdcall]<nint, DwLineMetrics*, uint, uint*, int>)DwNative.Vtbl(layout, 59))(layout, null, 0, &count);
        if (count == 0) return [];
        var metrics = new DwLineMetrics[count];
        fixed (DwLineMetrics* p = metrics)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, DwLineMetrics*, uint, uint*, int>)DwNative.Vtbl(layout, 59))(layout, p, count, &count);
            if (hr < 0) return [];
        }
        return metrics;
    }

    private static List<CollectedRun> CollectGlyphRuns(nint layout)
    {
        var runs = new List<CollectedRun>();
        lock (DrawGate)
        {
            _activeRuns = runs;
            try
            {
                ((delegate* unmanaged[Stdcall]<nint, void*, nint, float, float, int>)DwNative.Vtbl(layout, 58))(
                    layout, null, RendererComObject, 0f, 0f);
            }
            finally
            {
                _activeRuns = null;
            }
        }
        return runs;
    }

    private ShapedLine[] AssembleLines(int textLength, DwLineMetrics[] lineMetrics, List<CollectedRun> rawRuns)
    {
        if (lineMetrics.Length == 0)
        {
            return [new ShapedLine(0, textLength, [], 0f)];
        }

        // Compute UTF-16 range [start, end) of each visual line from DirectWrite line metrics.
        int lineCount = lineMetrics.Length;
        var lineStarts = new int[lineCount];
        var lineEnds = new int[lineCount];
        var perLineRuns = new List<ShapedRun>[lineCount];
        int cursor = 0;
        for (int i = 0; i < lineCount; i++)
        {
            lineStarts[i] = cursor;
            int len = (int)lineMetrics[i].Length;
            lineEnds[i] = Math.Min(textLength, cursor + len);
            cursor += len;
            perLineRuns[i] = [];
        }

        foreach (CollectedRun cr in rawRuns)
        {
            // Locate which visual line this run belongs to by its text position.
            int li = 0;
            while (li + 1 < lineCount && cr.TextPosition >= lineEnds[li])
            {
                li++;
            }

            Font font = GetOrCreateFont(cr.FontFace, cr.EmSize);
            int n = cr.Glyphs.Length;
            if (n == 0) continue;

            // Map each glyph index to the first UTF-16 code unit in its cluster.
            var firstUnit = new int[n];
            if (cr.ClusterMap.Length > 0)
            {
                int k = 0;
                while (k < cr.ClusterMap.Length)
                {
                    int g0 = cr.ClusterMap[k];
                    int k1 = k + 1;
                    while (k1 < cr.ClusterMap.Length && cr.ClusterMap[k1] == g0)
                    {
                        k1++;
                    }
                    int g1 = k1 < cr.ClusterMap.Length ? cr.ClusterMap[k1] : n;
                    for (int g = g0; g < Math.Min(g1, n); g++)
                    {
                        firstUnit[g] = k;
                    }
                    k = k1;
                }
            }

            var shapedGlyphs = new ShapedGlyph[n];
            float pen = cr.OriginX;
            for (int i = 0; i < n; i++)
            {
                float adv = cr.Advances[i];
                DwGlyphOffset off = cr.Offsets.Length == n ? cr.Offsets[i] : default;
                int cluster = Math.Min(textLength, cr.TextPosition + firstUnit[i]);

                float gx;
                if (cr.IsRtl)
                {
                    pen -= adv;
                    gx = pen - off.AdvanceOffset;
                }
                else
                {
                    gx = pen + off.AdvanceOffset;
                    pen += adv;
                }

                shapedGlyphs[i] = new ShapedGlyph
                {
                    Font = font,
                    GlyphId = cr.Glyphs[i],
                    X = gx,
                    Y = -off.AscenderOffset,
                    Advance = adv,
                    Cluster = cluster,
                    IsRtl = cr.IsRtl,
                };
            }

            if (cr.IsRtl)
            {
                Array.Reverse(shapedGlyphs);
            }

            perLineRuns[li].Add(new ShapedRun(font, cr.TextPosition, cr.TextPosition + cr.TextLength, shapedGlyphs));
        }

        var result = new ShapedLine[lineCount];
        for (int i = 0; i < lineCount; i++)
        {
            perLineRuns[i].Sort(static (a, b) =>
            {
                float ax = a.Glyphs.Length > 0 ? a.Glyphs[0].X : 0f;
                float bx = b.Glyphs.Length > 0 ? b.Glyphs[0].X : 0f;
                return ax.CompareTo(bx);
            });

            float lineWidth = 0f;
            foreach (ShapedRun run in perLineRuns[i])
            {
                foreach (ShapedGlyph g in run.Glyphs)
                {
                    float right = g.X + g.Advance;
                    if (right > lineWidth) lineWidth = right;
                }
            }
            result[i] = new ShapedLine(lineStarts[i], lineEnds[i], perLineRuns[i].ToArray(), lineWidth);
        }
        return result;
    }

    private bool TryAnalyzeRun(ref DwGlyphRun run, float x, float y, uint mode, bool clearType, out nint analysis, out DwRect bounds)
    {
        analysis = 0;
        bounds = default;
        int hr;
        fixed (DwGlyphRun* runPtr = &run)
        {
            if (_factory3 != 0 || _factory2 != 0)
            {
                nint f = _factory3 != 0 ? _factory3 : _factory2;
                int slot = _factory3 != 0 ? 31 : 30;
                uint aa = clearType ? DwConst.AntialiasModeClearType : DwConst.AntialiasModeGrayscale;
                nint a = 0;
                hr = ((delegate* unmanaged[Stdcall]<nint, DwGlyphRun*, void*, uint, uint, uint, uint, float, float, nint*, int>)DwNative.Vtbl(f, slot))(
                    f, runPtr, null, mode, DwConst.MeasuringModeNatural, DwConst.GridFitModeDefault, aa, x, y, &a);
                analysis = a;
            }
            else
            {
                nint a = 0;
                hr = ((delegate* unmanaged[Stdcall]<nint, DwGlyphRun*, float, void*, uint, uint, float, float, nint*, int>)DwNative.Vtbl(_factory, 23))(
                    _factory, runPtr, 1f, null, mode, DwConst.MeasuringModeNatural, x, y, &a);
                analysis = a;
            }
        }
        if (hr < 0 || analysis == 0)
        {
            return false;
        }

        uint texType = (mode == DwConst.RenderingModeAliased || (_factory2 != 0 && !clearType))
            ? DwConst.TextureAliased1x1
            : DwConst.TextureClearType3x1;
        DwRect r = default;
        hr = ((delegate* unmanaged[Stdcall]<nint, uint, DwRect*, int>)DwNative.Vtbl(analysis, 3))(analysis, texType, &r);
        if (hr < 0 || r.Right <= r.Left || r.Bottom <= r.Top)
        {
            DwNative.Release(analysis);
            analysis = 0;
            return false;
        }
        bounds = r;
        return true;
    }

    private byte[]? ReadAlphaTexture(nint analysis, DwRect bounds, int w, int h)
    {
        byte[] output = new byte[w * h];
        if (_factory2 != 0 || _isAliased)
        {
            fixed (byte* p = output)
            {
                int hr = ((delegate* unmanaged[Stdcall]<nint, uint, DwRect*, byte*, uint, int>)DwNative.Vtbl(analysis, 4))(
                    analysis, DwConst.TextureAliased1x1, &bounds, p, (uint)output.Length);
                return hr >= 0 ? output : null;
            }
        }
        int needed = 3 * w * h;
        if (_scratch.Length < needed) _scratch = new byte[needed];
        fixed (byte* p = _scratch)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, uint, DwRect*, byte*, uint, int>)DwNative.Vtbl(analysis, 4))(
                analysis, DwConst.TextureClearType3x1, &bounds, p, (uint)needed);
            if (hr < 0) return null;
        }
        for (int i = 0; i < output.Length; i++)
        {
            output[i] = (byte)((_scratch[3 * i] + _scratch[3 * i + 1] + _scratch[3 * i + 2] + 1) / 3);
        }
        return output;
    }

    private byte[]? ReadSubpixelTexture(nint analysis, DwRect bounds, int w, int h)
    {
        int needed = 3 * w * h;
        if (_scratch.Length < needed) _scratch = new byte[needed];
        fixed (byte* p = _scratch)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, uint, DwRect*, byte*, uint, int>)DwNative.Vtbl(analysis, 4))(
                analysis, DwConst.TextureClearType3x1, &bounds, p, (uint)needed);
            if (hr < 0) return null;
        }
        byte[] output = new byte[4 * w * h];
        float level = Math.Clamp(_clearTypeLevel, 0f, 1f);
        for (int i = 0; i < w * h; i++)
        {
            byte r = _scratch[3 * i];
            byte g = _scratch[3 * i + 1];
            byte b = _scratch[3 * i + 2];
            if (_isBgr) (r, b) = (b, r);
            float mean = (r + g + b) / 3f;
            output[4 * i] = (byte)(mean + (r - mean) * level + 0.5f);
            output[4 * i + 1] = (byte)(mean + (g - mean) * level + 0.5f);
            output[4 * i + 2] = (byte)(mean + (b - mean) * level + 0.5f);
            output[4 * i + 3] = (byte)(mean + 0.5f);
        }
        return output;
    }

    private bool TryRasterizeColorGlyph(ref DwGlyphRun run, float dx, out GlyphBitmap result)
    {
        result = default;
        if (_factory2 == 0) return false;

        nint layersEnum = 0;
        fixed (DwGlyphRun* runPtr = &run)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, float, float, DwGlyphRun*, void*, uint, void*, uint, nint*, int>)DwNative.Vtbl(_factory2, 28))(
                _factory2, dx, 0f, runPtr, null, DwConst.MeasuringModeNatural, null, 0, &layersEnum);
            if (hr < 0 || layersEnum == 0) return false;
        }

        try
        {
            var layers = new List<(DwRect Bounds, byte[] Alpha, float R, float G, float B, float A)>();
            DwRect union = default;
            uint mode = _isAliased ? DwConst.RenderingModeAliased : DwConst.RenderingModeNaturalSymmetric;

            while (true)
            {
                int hasMore = 0;
                if (((delegate* unmanaged[Stdcall]<nint, int*, int>)DwNative.Vtbl(layersEnum, 3))(layersEnum, &hasMore) < 0 || hasMore == 0)
                {
                    break;
                }
                DwColorGlyphRun* cr = null;
                if (((delegate* unmanaged[Stdcall]<nint, DwColorGlyphRun**, int>)DwNative.Vtbl(layersEnum, 4))(layersEnum, &cr) < 0 || cr == null)
                {
                    break;
                }
                DwGlyphRun layerRun = cr->GlyphRun;
                if (!TryAnalyzeRun(ref layerRun, cr->BaselineOriginX, cr->BaselineOriginY, mode, clearType: false, out nint a, out DwRect rect))
                {
                    continue;
                }
                byte[]? alpha = ReadAlphaTexture(a, rect, rect.Right - rect.Left, rect.Bottom - rect.Top);
                DwNative.Release(a);
                if (alpha is null) continue;

                float r = cr->R, g = cr->G, b = cr->B, al = cr->A;
                if (cr->PaletteIndex == DwConst.PaletteIndexForeground)
                {
                    r = g = b = 0f; al = 1f;
                }
                if (layers.Count == 0)
                {
                    union = rect;
                }
                else
                {
                    union.Left = Math.Min(union.Left, rect.Left);
                    union.Top = Math.Min(union.Top, rect.Top);
                    union.Right = Math.Max(union.Right, rect.Right);
                    union.Bottom = Math.Max(union.Bottom, rect.Bottom);
                }
                layers.Add((rect, alpha, r, g, b, al));
            }

            if (layers.Count == 0)
            {
                return true;
            }

            int w = union.Right - union.Left;
            int h = union.Bottom - union.Top;
            byte[] rgba = new byte[4 * w * h];
            foreach (var layer in layers)
            {
                int lw = layer.Bounds.Right - layer.Bounds.Left;
                int lh = layer.Bounds.Bottom - layer.Bounds.Top;
                int ox = layer.Bounds.Left - union.Left;
                int oy = layer.Bounds.Top - union.Top;
                for (int y = 0; y < lh; y++)
                {
                    for (int x = 0; x < lw; x++)
                    {
                        float cov = layer.Alpha[y * lw + x] / 255f;
                        if (cov <= 0f) continue;
                        float sa = layer.A * cov;
                        float sr = layer.R * sa;
                        float sg = layer.G * sa;
                        float sb = layer.B * sa;
                        int di = ((oy + y) * w + (ox + x)) * 4;
                        float inv = 1f - sa;
                        rgba[di] = (byte)Math.Clamp((int)((sr + rgba[di] / 255f * inv) * 255f + 0.5f), 0, 255);
                        rgba[di + 1] = (byte)Math.Clamp((int)((sg + rgba[di + 1] / 255f * inv) * 255f + 0.5f), 0, 255);
                        rgba[di + 2] = (byte)Math.Clamp((int)((sb + rgba[di + 2] / 255f * inv) * 255f + 0.5f), 0, 255);
                        rgba[di + 3] = (byte)Math.Clamp((int)((sa + rgba[di + 3] / 255f * inv) * 255f + 0.5f), 0, 255);
                    }
                }
            }

            result = new GlyphBitmap(union.Left, union.Top, w, h, rgba, isColor: true, isSubpixel: false);
            return true;
        }
        finally
        {
            DwNative.Release(layersEnum);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (nint face in _ownedFaces)
        {
            DwNative.Release(face);
        }
        _ownedFaces.Clear();
        _fonts.Clear();
        _styleFonts.Clear();

        DwNative.Release(_renderingParams); _renderingParams = 0;
        DwNative.Release(_systemCollection); _systemCollection = 0;
        DwNative.Release(_factory3); _factory3 = 0;
        DwNative.Release(_factory2); _factory2 = 0;
        DwNative.Release(_factory); _factory = 0;
    }

    // --- Custom COM IDWriteTextRenderer (allocated once in unmanaged memory, NativeAOT safe) ---

    private static nint CreateTextRendererComObject()
    {
        nint* vtbl = (nint*)NativeMemory.Alloc(10, (nuint)sizeof(nint));
        vtbl[0] = (nint)(delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)&OnQueryInterface;
        vtbl[1] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&OnAddRefRelease;
        vtbl[2] = (nint)(delegate* unmanaged[Stdcall]<nint, uint>)&OnAddRefRelease;
        vtbl[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, int*, int>)&OnIsPixelSnappingDisabled;
        vtbl[4] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float*, int>)&OnGetCurrentTransform;
        vtbl[5] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float*, int>)&OnGetPixelsPerDip;
        vtbl[6] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float, float, uint, DwGlyphRun*, DwGlyphRunDescription*, nint, int>)&OnDrawGlyphRun;
        vtbl[7] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float, float, void*, nint, int>)&OnDrawDecoration;
        vtbl[8] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float, float, void*, nint, int>)&OnDrawDecoration;
        vtbl[9] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, float, float, nint, int, int, nint, int>)&OnDrawInlineObject;

        nint* obj = (nint*)NativeMemory.Alloc(1, (nuint)sizeof(nint));
        *obj = (nint)vtbl;
        return (nint)obj;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnQueryInterface(nint self, Guid* iid, nint* outObj)
    {
        Guid g = *iid;
        if (g == DwGuids.IUnknown || g == DwGuids.IDWritePixelSnapping || g == DwGuids.IDWriteTextRenderer)
        {
            *outObj = self;
            return 0;
        }
        *outObj = 0;
        return DwConst.ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint OnAddRefRelease(nint self) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnIsPixelSnappingDisabled(nint self, nint ctx, int* isDisabled)
    {
        *isDisabled = 1;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnGetCurrentTransform(nint self, nint ctx, float* m)
    {
        m[0] = 1f; m[1] = 0f; m[2] = 0f; m[3] = 1f; m[4] = 0f; m[5] = 0f;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnGetPixelsPerDip(nint self, nint ctx, float* ppd)
    {
        *ppd = 1f;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnDrawGlyphRun(
        nint self, nint ctx, float baselineOriginX, float baselineOriginY,
        uint measuringMode, DwGlyphRun* run, DwGlyphRunDescription* desc, nint effect)
    {
        if (_activeRuns is null || run == null || desc == null)
        {
            return 0;
        }
        int n = (int)run->GlyphCount;
        ushort[] glyphs = n > 0 && run->GlyphIndices != null
            ? new ReadOnlySpan<ushort>(run->GlyphIndices, n).ToArray()
            : [];
        float[] advances = n > 0 && run->GlyphAdvances != null
            ? new ReadOnlySpan<float>(run->GlyphAdvances, n).ToArray()
            : [];
        DwGlyphOffset[] offsets = n > 0 && run->GlyphOffsets != null
            ? new ReadOnlySpan<DwGlyphOffset>(run->GlyphOffsets, n).ToArray()
            : [];
        int textLen = (int)desc->TextLength;
        ushort[] clusterMap = textLen > 0 && desc->ClusterMap != null
            ? new ReadOnlySpan<ushort>(desc->ClusterMap, textLen).ToArray()
            : [];

        _activeRuns.Add(new CollectedRun(
            run->FontFace,
            run->FontEmSize,
            (run->BidiLevel & 1) != 0,
            baselineOriginX,
            (int)desc->TextPosition,
            textLen,
            glyphs,
            advances,
            offsets,
            clusterMap));
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnDrawDecoration(nint self, nint ctx, float x, float y, void* deco, nint effect) => 0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnDrawInlineObject(nint self, nint ctx, float x, float y, nint inlineObj, int sideways, int rtl, nint effect) => 0;

    private sealed record CollectedRun(
        nint FontFace,
        float EmSize,
        bool IsRtl,
        float OriginX,
        int TextPosition,
        int TextLength,
        ushort[] Glyphs,
        float[] Advances,
        DwGlyphOffset[] Offsets,
        ushort[] ClusterMap);
}
