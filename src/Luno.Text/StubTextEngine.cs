// Deterministic monospace stub engine for headless platform-independent tests.

using Luno.Scene;

namespace Luno.Text;

/// <summary>A deterministic monospace <see cref="ITextEngine"/> for unit tests without OS text stacks.</summary>
public sealed class StubTextEngine : ITextEngine
{
    private readonly Dictionary<float, Font> _fonts = [];

    public Font ResolveFont(in TextStyle style)
    {
        float size = style.Size;
        if (!_fonts.TryGetValue(size, out Font? font))
        {
            font = new Font(
                size: size,
                ascent: size * 0.8f,
                descent: size * 0.2f,
                lineGap: size * 0.15f,
                nativeHandle: 1);
            _fonts[size] = font;
        }
        return font;
    }

    public ShapedLine[] ShapeParagraph(string paragraph, in TextStyle style, ReadOnlySpan<TextSpan> spans, float maxWidth, bool rtl = false)
    {
        Font font = ResolveFont(in style);
        if (paragraph.Length == 0)
        {
            return [new ShapedLine(0, 0, [], 0f)];
        }

        float advanceBase = style.Size * 0.6f;
        var lines = new List<ShapedLine>();
        int lineStart = 0;

        while (lineStart < paragraph.Length)
        {
            int lineEnd = paragraph.Length;
            if (maxWidth > 0f)
            {
                float w = 0f;
                int lastBreak = -1;
                int i = lineStart;
                while (i < paragraph.Length)
                {
                    int charLen = char.IsHighSurrogate(paragraph[i]) && i + 1 < paragraph.Length ? 2 : 1;
                    int codePoint = char.ConvertToUtf32(paragraph, i);
                    float adv = AdvanceFor(codePoint, advanceBase) + style.LetterSpacing;
                    if (i > lineStart && !char.IsWhiteSpace(paragraph[i]) && w + adv > maxWidth)
                    {
                        lineEnd = lastBreak > lineStart ? lastBreak : i;
                        break;
                    }
                    w += adv;
                    i += charLen;
                    if (char.IsWhiteSpace(paragraph[i - charLen]) || IsCjk(codePoint))
                    {
                        lastBreak = i;
                    }
                }
            }

            var glyphs = new List<ShapedGlyph>();
            float pen = 0f;
            for (int i = lineStart; i < lineEnd;)
            {
                int charLen = char.IsHighSurrogate(paragraph[i]) && i + 1 < lineEnd ? 2 : 1;
                int cp = char.ConvertToUtf32(paragraph, i);
                float adv = AdvanceFor(cp, advanceBase) + style.LetterSpacing;
                glyphs.Add(new ShapedGlyph
                {
                    Font = font,
                    GlyphId = (uint)cp,
                    X = pen,
                    Y = 0f,
                    Advance = adv,
                    Cluster = i,
                    IsRtl = rtl,
                });
                pen += adv;
                i += charLen;
            }

            var run = new ShapedRun(font, lineStart, lineEnd, glyphs.ToArray());
            lines.Add(new ShapedLine(lineStart, lineEnd, [run], pen));
            lineStart = lineEnd;
        }

        return lines.ToArray();
    }

    public GlyphBitmap RasterizeGlyph(Font font, uint glyphId, float scale, float dx, bool subpixel)
    {
        if (glyphId == ' ' || glyphId == '\t')
        {
            return default;
        }
        int w = Math.Max(1, (int)MathF.Round(font.Size * (IsCjk((int)glyphId) ? 0.9f : 0.5f) * scale));
        int h = Math.Max(1, (int)MathF.Round(font.Ascent * scale));
        byte[] pix = new byte[w * h];
        Array.Fill(pix, (byte)255);
        return new GlyphBitmap(0, -h, w, h, pix);
    }

    public int SubpixelBins(Font font, float scale, bool subpixel) => 1;
    public float SnapBaseline(float y) => MathF.Round(y);
    public (TextParams Params, bool Subpixel) GetTextParams() => (default, false);
    public void Dispose() { }

    private static float AdvanceFor(int cp, float narrow) => IsCjk(cp) ? narrow * 1.6667f : narrow;

    private static bool IsCjk(int cp) =>
        (cp >= 0x4E00 && cp <= 0x9FFF) ||
        (cp >= 0x3400 && cp <= 0x4DBF) ||
        (cp >= 0x3000 && cp <= 0x303F) ||
        (cp >= 0xFF00 && cp <= 0xFFEF);
}
