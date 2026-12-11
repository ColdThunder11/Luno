// Native macOS CoreText + CoreGraphics text engine (ITextEngine, zero third-party deps).
// Supports system-ui / monospace / serif fonts, CJK fallback, Apple Color Emoji, and bitmap rasterization.

using System;
using System.Collections.Generic;
using System.Numerics;
using Luno.MacOS.Interop;
using Luno.Scene;
using Luno.Text;

namespace Luno.MacOS.Text;

/// <summary>CoreText + CoreGraphics implementation of <see cref="ITextEngine"/> for macOS.</summary>
public sealed unsafe class CoreTextEngine : ITextEngine
{
    private const uint CTFontColorGlyphsTrait = 1u << 13;
    private const uint CTRunStatusRightToLeft = 1u << 0;
    private const uint CGImageAlphaOnly = 7u;
    private const uint CGImageAlphaPremultipliedLast = 1u;
    private const uint CGBitmapByteOrder32Big = 4u << 12;

    private readonly Dictionary<(string Family, float Size, FontWeight Weight, bool Italic), Font> _fontCache = [];
    private readonly Dictionary<nint, Font> _handleCache = [];
    private readonly List<nint> _ownedFonts = [];
    private readonly nint _srgbSpace;
    private bool _disposed;

    public CoreTextEngine()
    {
        ObjC.EnsureLoaded();
        _srgbSpace = ObjC.CGColorSpaceCreateWithName(ObjC.KCGColorSpaceSRGB);
    }

    public Font ResolveFont(in TextStyle style)
    {
        string fam = string.IsNullOrWhiteSpace(style.Family) ? "system-ui" : style.Family.Trim();
        float size = style.Size > 0f ? style.Size : 14f;
        var key = (fam, size, style.Weight, style.Italic);
        if (_fontCache.TryGetValue(key, out Font? cached)) return cached;

        nint pool = ObjC.PushPool();
        try
        {
            nint ctFont = CreateNativeFont(fam, size, style.Weight, style.Italic);
            Font font = WrapFont(ctFont, size, takeOwnership: true);
            _fontCache[key] = font;
            return font;
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public ShapedLine[] ShapeParagraph(string paragraph, in TextStyle baseStyle, ReadOnlySpan<TextSpan> spans, float maxWidth, bool rtl = false)
    {
        _ = spans;
        _ = rtl;
        if (string.IsNullOrEmpty(paragraph))
        {
            return [new ShapedLine(0, 0, [], 0f)];
        }

        nint pool = ObjC.PushPool();
        try
        {
            Font baseFont = ResolveFont(in baseStyle);
            nint cfStr;
            fixed (char* pChars = paragraph)
            {
                cfStr = ObjC.CFStringCreateWithCharacters(0, pChars, paragraph.Length);
            }

            nint k = ObjC.KCTFontAttributeName;
            nint v = baseFont.NativeHandle;
            nint attrs = ObjC.CFDictionaryCreate(0, &k, &v, 1, ObjC.KCFTypeDictionaryKeyCallBacks, ObjC.KCFTypeDictionaryValueCallBacks);
            nint attrStr = ObjC.CFAttributedStringCreate(0, cfStr, attrs);
            nint typesetter = ObjC.CTTypesetterCreateWithAttributedString(attrStr);

            try
            {
                var result = new List<ShapedLine>();
                nint start = 0;
                double limit = maxWidth > 0f ? maxWidth : 1e9;

                while (start < paragraph.Length)
                {
                    nint count = maxWidth > 0f
                        ? ObjC.CTTypesetterSuggestLineBreak(typesetter, start, limit)
                        : paragraph.Length - start;
                    if (count <= 0) count = 1;

                    nint line = ObjC.CTTypesetterCreateLine(typesetter, new CFRange(start, count));
                    try
                    {
                        double asc = 0, desc = 0, lead = 0;
                        double width = ObjC.CTLineGetTypographicBounds(line, &asc, &desc, &lead);

                        nint runsArr = ObjC.CTLineGetGlyphRuns(line);
                        nint runCount = runsArr != 0 ? ObjC.CFArrayGetCount(runsArr) : 0;
                        var runs = new List<ShapedRun>((int)runCount);

                        for (nint ri = 0; ri < runCount; ri++)
                        {
                            nint run = ObjC.CFArrayGetValueAtIndex(runsArr, ri);
                            nint gCount = ObjC.CTRunGetGlyphCount(run);
                            if (gCount <= 0) continue;

                            nint runAttrs = ObjC.CTRunGetAttributes(run);
                            nint runCtFont = runAttrs != 0 ? ObjC.CFDictionaryGetValue(runAttrs, ObjC.KCTFontAttributeName) : baseFont.NativeHandle;
                            if (runCtFont == 0) runCtFont = baseFont.NativeHandle;
                            Font runFont = GetOrWrapFallbackFont(runCtFont, baseFont.Size);

                            ushort[] gIds = new ushort[gCount];
                            CGPoint[] gPos = new CGPoint[gCount];
                            CGSize[] gAdv = new CGSize[gCount];
                            nint[] gIdx = new nint[gCount];

                            fixed (ushort* pG = gIds)
                            fixed (CGPoint* pP = gPos)
                            fixed (CGSize* pA = gAdv)
                            fixed (nint* pI = gIdx)
                            {
                                var all = new CFRange(0, gCount);
                                ObjC.CTRunGetGlyphs(run, all, pG);
                                ObjC.CTRunGetPositions(run, all, pP);
                                ObjC.CTRunGetAdvances(run, all, pA);
                                ObjC.CTRunGetStringIndices(run, all, pI);
                            }

                            bool isRunRtl = (ObjC.CTRunGetStatus(run) & CTRunStatusRightToLeft) != 0;
                            var shapedGlyphs = new ShapedGlyph[gCount];
                            int runStart = int.MaxValue, runEnd = 0;
                            for (int gi = 0; gi < gCount; gi++)
                            {
                                int textIdx = (int)gIdx[gi];
                                if (textIdx < runStart) runStart = textIdx;
                                if (textIdx + 1 > runEnd) runEnd = textIdx + 1;
                                shapedGlyphs[gi] = new ShapedGlyph
                                {
                                    Font = runFont,
                                    GlyphId = gIds[gi],
                                    X = (float)gPos[gi].X,
                                    Y = -(float)gPos[gi].Y,
                                    Advance = (float)gAdv[gi].Width,
                                    Cluster = textIdx,
                                    IsRtl = isRunRtl,
                                };
                            }

                            runs.Add(new ShapedRun(runFont, runStart, Math.Max(runStart, runEnd), shapedGlyphs));
                        }

                        result.Add(new ShapedLine((int)start, (int)(start + count), [.. runs], (float)width));
                    }
                    finally
                    {
                        ObjC.CFRelease(line);
                    }

                    start += count;
                }

                return [.. result];
            }
            finally
            {
                ObjC.CFRelease(typesetter);
                ObjC.CFRelease(attrStr);
                ObjC.CFRelease(attrs);
                ObjC.CFRelease(cfStr);
            }
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public GlyphBitmap RasterizeGlyph(Font font, uint glyphId, float scale, float subpixelX, bool subpixel)
    {
        _ = subpixel;
        if (font.NativeHandle == 0 || glyphId > ushort.MaxValue) return default;
        scale = MathF.Max(0.5f, scale);

        ushort gid = (ushort)glyphId;
        CGRect bounds = default;
        ObjC.CTFontGetBoundingRectsForGlyphs(font.NativeHandle, 0, &gid, &bounds, 1);

        int pad = 2;
        int minX = (int)MathF.Floor((float)(bounds.Origin.X * scale + subpixelX)) - pad;
        int minY = (int)MathF.Floor((float)(bounds.Origin.Y * scale)) - pad;
        int maxX = (int)MathF.Ceiling((float)((bounds.Origin.X + bounds.Size.Width) * scale + subpixelX)) + pad;
        int maxY = (int)MathF.Ceiling((float)((bounds.Origin.Y + bounds.Size.Height) * scale)) + pad;
        int w = Math.Max(0, maxX - minX);
        int h = Math.Max(0, maxY - minY);
        if (w == 0 || h == 0 || w > 2048 || h > 2048) return default;

        bool isColor = font.IsColor;
        int bpp = isColor ? 4 : 1;
        byte[] pixels = new byte[w * h * bpp];
        nint cs = isColor ? _srgbSpace : 0;
        uint info = isColor ? (CGBitmapByteOrder32Big | CGImageAlphaPremultipliedLast) : CGImageAlphaOnly;

        fixed (byte* p = pixels)
        {
            nint ctx = ObjC.CGBitmapContextCreate(p, (nuint)w, (nuint)h, 8, (nuint)(w * bpp), cs, info);
            if (ctx == 0) return default;
            try
            {
                ObjC.CGContextSetShouldAntialias(ctx, 1);
                ObjC.CGContextSetAllowsFontSmoothing(ctx, 1);
                ObjC.CGContextSetShouldSmoothFonts(ctx, 1);
                ObjC.CGContextSetAllowsFontSubpixelPositioning(ctx, 1);
                ObjC.CGContextSetShouldSubpixelPositionFonts(ctx, 1);

                if (isColor)
                {
                    ObjC.CGContextSetRGBFillColor(ctx, 1.0, 1.0, 1.0, 1.0);
                }
                else
                {
                    ObjC.CGContextSetGrayFillColor(ctx, 1.0, 1.0);
                }

                ObjC.CGContextScaleCTM(ctx, scale, scale);
                var drawPt = new CGPoint((-minX + subpixelX) / scale, -minY / scale);
                ObjC.CTFontDrawGlyphs(font.NativeHandle, &gid, &drawPt, 1, ctx);
            }
            finally
            {
                ObjC.CGContextRelease(ctx);
            }
        }

        // CoreGraphics bitmap origin is bottom-left; top-left bearing Y is -maxY.
        return new GlyphBitmap(minX, -maxY, w, h, pixels, isColor: isColor, isSubpixel: false);
    }

    public int SubpixelBins(Font font, float scale, bool subpixel) => font.IsColor ? 1 : 4;

    public float SnapBaseline(float y) => MathF.Round(y);

    public (TextParams Params, bool Subpixel) GetTextParams() =>
        (new TextParams { GammaRatios = new Vector4(0.148f, -0.494f, 0.369f, -0.099f), Contrast = 0.5f }, false);

    private static nint CreateNativeFont(string family, float size, FontWeight weight, bool italic)
    {
        _ = italic;
        double nsWeight = MapNSFontWeight(weight);
        nint nsFontCls = ObjC.GetClass("NSFont");
        nint font = 0;

        if (family.Equals("system-ui", StringComparison.OrdinalIgnoreCase) || family.Equals("sans-serif", StringComparison.OrdinalIgnoreCase))
        {
            font = ObjC.SendNint(nsFontCls, ObjC.Sel("systemFontOfSize:weight:"), (double)size, nsWeight);
        }
        else if (family.Equals("monospace", StringComparison.OrdinalIgnoreCase))
        {
            font = ObjC.SendNint(nsFontCls, ObjC.Sel("monospacedSystemFontOfSize:weight:"), (double)size, nsWeight);
        }
        else
        {
            nint name = ObjC.NSString(family);
            font = ObjC.CTFontCreateWithName(name, size, null);
            if (font != 0) return font;
            font = ObjC.SendNint(nsFontCls, ObjC.Sel("systemFontOfSize:weight:"), (double)size, nsWeight);
        }

        if (font != 0)
        {
            ObjC.CFRetain(font);
            return font;
        }
        return ObjC.CTFontCreateUIFontForLanguage(2, size, 0); // kCTFontUIFontSystem
    }

    private Font GetOrWrapFallbackFont(nint ctFont, float size)
    {
        if (_handleCache.TryGetValue(ctFont, out Font? existing)) return existing;
        ObjC.CFRetain(ctFont);
        return WrapFont(ctFont, size, takeOwnership: true);
    }

    private Font WrapFont(nint ctFont, float size, bool takeOwnership)
    {
        if (takeOwnership) _ownedFonts.Add(ctFont);
        float asc = (float)ObjC.CTFontGetAscent(ctFont);
        float desc = (float)ObjC.CTFontGetDescent(ctFont);
        float lead = (float)ObjC.CTFontGetLeading(ctFont);
        float cap = (float)ObjC.CTFontGetCapHeight(ctFont);
        bool isColor = (ObjC.CTFontGetSymbolicTraits(ctFont) & CTFontColorGlyphsTrait) != 0;
        var font = new Font(size, asc, desc, lead, ctFont, isColor, capHeight: cap);
        _handleCache[ctFont] = font;
        return font;
    }

    private static double MapNSFontWeight(FontWeight weight) => weight switch
    {
        FontWeight.Thin => -0.8,
        FontWeight.ExtraLight => -0.6,
        FontWeight.Light => -0.4,
        FontWeight.Regular => 0.0,
        FontWeight.Medium => 0.23,
        FontWeight.SemiBold => 0.3,
        FontWeight.Bold => 0.4,
        FontWeight.ExtraBold => 0.56,
        FontWeight.Black => 0.62,
        _ => 0.0,
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (nint f in _ownedFonts) ObjC.CFRelease(f);
        _ownedFonts.Clear();
        _fontCache.Clear();
        _handleCache.Clear();
        if (_srgbSpace != 0) ObjC.CGColorSpaceRelease(_srgbSpace);
    }
}
