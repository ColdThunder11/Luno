// The text engine on a Linux host: the fonts fontconfig has for the generic
// families, the lines it shapes, wraps and lays out, the fonts it falls back
// to, the pixels it rasterizes, and its own bidirectional levels against
// FriBidi's.

using System;
using System.Collections.Generic;
using Luno.Linux.Text;
using Luno.Testing;
using Luno.Text;

namespace Luno.Linux.Tests;

internal static class LiveTextTests
{
    private static readonly TextStyle Style = new(Family: "sans-serif", Size: 14f);

    /// <summary>The glyphs of the lines, in the order they are drawn, and
    /// the lines.</summary>
    private static (ShapedGlyph[] Glyphs, ShapedLine[] Lines) Shape(FreeTypeEngine engine, string text, float maxWidth = 0f, bool rtl = false)
    {
        ShapedLine[] lines = engine.ShapeParagraph(text, Style, [], maxWidth, rtl);
        var glyphs = new List<ShapedGlyph>();
        foreach (ShapedLine line in lines)
        {
            foreach (ShapedRun run in line.Runs)
            {
                glyphs.AddRange(run.Glyphs);
            }
        }
        return ([.. glyphs], lines);
    }

    private static int Ink(ReadOnlySpan<byte> pixels)
    {
        int ink = 0;
        foreach (byte pixel in pixels)
        {
            ink += pixel;
        }
        return ink;
    }

    internal static void Run()
    {
        Test.Run("[linux] FreeTypeEngine resolves the generic families to the fonts fontconfig has for them", () =>
        {
            using var engine = new FreeTypeEngine();
            var faces = new HashSet<nint>();
            foreach (string family in new[] { "system-ui", "sans-serif", "serif", "monospace", "DejaVu Sans", "Liberation Sans, sans-serif", "NoSuchFamilyAtAll", "" })
            {
                Font font = engine.ResolveFont(new TextStyle(Family: family, Size: 14f));
                Assert.True(font.NativeHandle != 0, $"{family}: a face ");
                Assert.Greater(font.Ascent, 0f, $"{family}: ascent ");
                Assert.Greater(font.Descent, 0f, $"{family}: descent ");
                Assert.Greater(font.LineGap, -0.01f, $"{family}: line gap ");
                Assert.Greater(font.CapHeight, 0f, $"{family}: cap height ");
                Assert.Greater(font.UnderlineThickness, 0f, $"{family}: underline thickness ");
                Assert.Greater(font.StrikeTop, 0f, $"{family}: strikeout is above the baseline ");
                Assert.True(font.UnderlineTop < 0f, $"{family}: the underline is below the baseline ");
                Assert.Greater(font.DefaultLineHeight, font.Size, $"{family}: a line is taller than its letters ");
                faces.Add(font.NativeHandle);
                Console.WriteLine($"  {family,-28} ascent {font.Ascent,6:0.00} descent {font.Descent,5:0.00} gap {font.LineGap,5:0.00} cap {font.CapHeight,5:0.00}");
            }
            Assert.Greater(faces.Count, 1, "the generic families are not all one font ");
            Assert.Equal(engine.ResolveFont(new TextStyle(Size: 14f)).NativeHandle, engine.ResolveFont(new TextStyle(Family: "system-ui", Size: 14f)).NativeHandle);

            Font regular = engine.ResolveFont(new TextStyle(Family: "sans-serif", Size: 14f));
            Font bold = engine.ResolveFont(new TextStyle(Family: "sans-serif", Size: 14f, Weight: FontWeight.Bold));
            Font italic = engine.ResolveFont(new TextStyle(Family: "sans-serif", Size: 14f, Italic: true));
            Console.WriteLine($"  bold is another file: {bold.NativeHandle != regular.NativeHandle}; italic is another file: {italic.NativeHandle != regular.NativeHandle}");
            (_, ShapedLine[] regularLines) = Shape(engine, "H");
            ShapedLine[] boldLines = engine.ShapeParagraph("H", new TextStyle(Family: "sans-serif", Size: 14f, Weight: FontWeight.Bold), [], 0f);
            Assert.Greater(boldLines[0].Width, regularLines[0].Width, "a bold capital is wider ");
            Assert.NotEqual(0u, boldLines[0].Runs[0].Glyphs[0].GlyphId);
        });

        Test.Run("[linux] FreeTypeEngine matches a font with an explicit language", () =>
        {
            using var engine = new FreeTypeEngine();
            Font font = engine.ResolveFont(Style with { Lang = "zh-cn" });
            Assert.True(font.NativeHandle != 0, "language-specific font match");
        });

        Test.Run("[linux] FreeTypeEngine shapes a paragraph into positioned glyphs on a line", () =>
        {
            using var engine = new FreeTypeEngine();
            const string text = "Hello, world!";
            (ShapedGlyph[] glyphs, ShapedLine[] lines) = Shape(engine, text);
            Assert.Equal(1, lines.Length);
            Assert.Equal(0, lines[0].Start);
            Assert.Equal(text.Length, lines[0].End);
            Assert.Equal(text.Length, glyphs.Length, "a glyph for each character ");
            for (int i = 0; i < glyphs.Length; i++)
            {
                Assert.Equal(i, glyphs[i].Cluster, $"cluster of glyph {i} ");
                Assert.NotEqual(0u, glyphs[i].GlyphId, $"glyph {i} ");
                Assert.Greater(glyphs[i].Advance, 0f, $"advance of glyph {i} ");
                Assert.False(glyphs[i].IsRtl);
                Assert.Near(0f, glyphs[i].Y, 0.01f, $"glyph {i} stands on the baseline ");
                if (i > 0)
                {
                    Assert.True(glyphs[i].X >= glyphs[i - 1].X + glyphs[i - 1].Advance - 0.02f, $"glyph {i} stands after the one before ");
                }
            }
            Assert.Near(glyphs[^1].X + glyphs[^1].Advance, lines[0].Width, 0.01f, "the line is as wide as its glyphs ");
            Assert.Greater(lines[0].Width, 60f, "the line has width ");
            Assert.Near(0f, glyphs[0].X, 0.0001f, "the first glyph is at the line's left ");

            Assert.Equal(1, engine.ShapeParagraph("", Style, [], 100f).Length, "an empty paragraph is one empty line ");
        });

        Test.Run("[linux] FreeTypeEngine wraps a paragraph at the width asked, where a line may break", () =>
        {
            using var engine = new FreeTypeEngine();
            const string text = "The quick brown fox jumps over the lazy dog, again and again, until the line is long enough to wrap.";
            const float width = 100f;
            ShapedLine[] lines = engine.ShapeParagraph(text, Style, [], width);
            Assert.Greater(lines.Length, 3, "lines ");
            bool[] opportunities = LineBreak.Opportunities(text);
            int at = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                ShapedLine line = lines[i];
                Assert.Equal(at, line.Start, $"line {i} ");
                Assert.Greater(line.End, line.Start, $"line {i} is not empty ");
                Assert.True(line.Width <= width + 0.01f, $"line {i} is {line.Width} wide, over {width} ");
                Assert.Greater(line.Width, width * 0.5f, $"line {i} is only {line.Width} wide of {width}: the one after it would have fit ");
                Assert.Equal(line.End, line.Runs[^1].End, $"line {i}: its last run ends with it ");
                at = line.End;
                if (i + 1 < lines.Length)
                {
                    Assert.True(opportunities[line.End], $"line {i} ends where no line may start ");
                    foreach (ShapedRun run in line.Runs)
                    {
                        foreach (ShapedGlyph glyph in run.Glyphs)
                        {
                            if (glyph.Cluster == line.End - 1)
                            {
                                Assert.Near(0f, glyph.Advance, 0.0001f, $"line {i}: the space it wraps at takes no room ");
                            }
                        }
                    }
                }
            }
            Assert.Equal(text.Length, at, "the lines cover the paragraph ");
            Assert.Equal(1, engine.ShapeParagraph(text, Style, [], 0f).Length, "with no width asked, one line ");
        });

        Test.Run("[linux] FreeTypeEngine draws the characters the font has no glyph of with a font that has them", () =>
        {
            using var engine = new FreeTypeEngine();
            const string text = "中文abc";
            (ShapedGlyph[] glyphs, ShapedLine[] lines) = Shape(engine, text);
            Assert.Equal(1, lines.Length);
            Assert.Equal(2, lines[0].Runs.Length, "two runs: the ideographs, and the letters ");
            ShapedRun ideographs = lines[0].Runs[0], letters = lines[0].Runs[1];
            Assert.NotEqual(ideographs.Font.NativeHandle, letters.Font.NativeHandle, "the ideographs are another font's ");
            Assert.Equal(engine.ResolveFont(Style).NativeHandle, letters.Font.NativeHandle, "the letters are the style's font's ");
            Assert.Equal(0, ideographs.Start);
            Assert.Equal(2, ideographs.End);
            Assert.Equal(2, letters.Start);
            Assert.Equal(5, letters.End);
            Assert.Equal(2, ideographs.Glyphs.Length);
            foreach (ShapedGlyph glyph in ideographs.Glyphs)
            {
                Assert.NotEqual(0u, glyph.GlyphId, "an ideograph has a glyph, not the missing one ");
            }
            Assert.Equal(0, ideographs.Glyphs[0].Cluster);
            Assert.Equal(1, ideographs.Glyphs[1].Cluster);
            Assert.True(letters.Glyphs[0].X >= ideographs.Glyphs[^1].X + ideographs.Glyphs[^1].Advance - 0.02f, "the letters stand after the ideographs ");
            Assert.Equal(text.Length, glyphs.Length);

            // A text of nothing the style's font lacks is one run.
            (_, lines) = Shape(engine, "Hello");
            Assert.Equal(1, lines[0].Runs.Length);
        });

        Test.Run("[linux] FreeTypeEngine lays a right-to-left run out from its last character, where the text around it puts it", () =>
        {
            using var engine = new FreeTypeEngine();
            (ShapedGlyph[] glyphs, _) = Shape(engine, "שלום", rtl: true);
            Assert.Equal(4, glyphs.Length);
            for (int i = 0; i < glyphs.Length; i++)
            {
                Assert.Equal(3 - i, glyphs[i].Cluster, $"glyph {i} ");
                Assert.True(glyphs[i].IsRtl, $"glyph {i} reads right to left ");
                if (i > 0)
                {
                    Assert.True(glyphs[i].X >= glyphs[i - 1].X + glyphs[i - 1].Advance - 0.02f, $"glyph {i} stands after the one before ");
                }
            }

            // In a left-to-right paragraph: the Hebrew is in the middle, its letters from its last.
            (glyphs, ShapedLine[] lines) = Shape(engine, "abc שלום def");
            Assert.Equal(3, lines[0].Runs.Length);
            Assert.Equal(0, lines[0].Runs[0].Start, "the letters before ");
            Assert.Equal(4, lines[0].Runs[1].Start, "the Hebrew ");
            Assert.Equal(8, lines[0].Runs[2].Start, "the letters after ");
            Assert.Equal("7,6,5,4", string.Join(",", GlyphClusters(lines[0].Runs[1])));
            Assert.True(lines[0].Runs[2].Glyphs[0].X >= lines[0].Runs[1].Glyphs[^1].X, "the letters after stand to the right of the Hebrew ");

            // In a right-to-left one, the end of the text is at the left, and the spaces go with the Hebrew.
            (_, lines) = Shape(engine, "abc שלום def", rtl: true);
            Assert.Equal(3, lines[0].Runs.Length);
            Assert.Equal(9, lines[0].Runs[0].Start, "the letters after ");
            Assert.Equal(3, lines[0].Runs[1].Start, "the Hebrew, with the spaces ");
            Assert.Equal(0, lines[0].Runs[2].Start, "the letters before ");
            Assert.True(lines[0].Runs[0].Glyphs[0].X < lines[0].Runs[1].Glyphs[0].X, "at the left ");
            Assert.Equal("8,7,6,5,4,3", string.Join(",", GlyphClusters(lines[0].Runs[1])));
        });

        Test.Run("[linux] FreeTypeEngine rasterizes a glyph to shades of gray, a fraction of a pixel over where the text is positioned", () =>
        {
            using var engine = new FreeTypeEngine();
            Font font = engine.ResolveFont(Style);
            (ShapedGlyph[] glyphs, _) = Shape(engine, "H");
            uint capital = glyphs[0].GlyphId;
            GlyphBitmap bitmap = engine.RasterizeGlyph(font, capital, 1f, 0f, false);
            Assert.False(bitmap.IsEmpty, "H has ink ");
            Assert.False(bitmap.IsColor);
            Assert.Greater(bitmap.Width, 5);
            Assert.Greater(bitmap.Height, 5);
            Assert.Equal(bitmap.Width * bitmap.Height, bitmap.Pixels.Length, "a byte a pixel ");
            Assert.True(bitmap.Top < 0, "the ink is above the baseline ");
            Assert.Near(font.CapHeight, -bitmap.Top, 1.5f, "as far as a capital is tall ");
            Assert.Greater(Ink(bitmap.Pixels), 0);
            Assert.True(Array.Exists(bitmap.Pixels, pixel => pixel is > 0 and < 255), "shades of gray at its edges ");
            Assert.True(bitmap.Left is >= -1 and <= 2, $"the ink starts at {bitmap.Left} from the origin ");

            (glyphs, _) = Shape(engine, " ");
            Assert.True(engine.RasterizeGlyph(font, glyphs[0].GlyphId, 1f, 0f, false).IsEmpty, "a space has no ink ");
            Assert.True(engine.RasterizeGlyph(font, 0xFFFFFF, 1f, 0f, false).IsEmpty, "a glyph the font has not ");

            if (engine.SubpixelBins(font, 1f, false) > 1)
            {
                GlyphBitmap half = engine.RasterizeGlyph(font, capital, 1f, 0.5f, false);
                Assert.False(half.IsEmpty);
                Assert.False(bitmap.Pixels.AsSpan().SequenceEqual(half.Pixels), "half a pixel over is another bitmap ");
                Assert.Near(Ink(bitmap.Pixels), Ink(half.Pixels), Ink(bitmap.Pixels) * 0.02f, "with the same ink ");
            }

            GlyphBitmap large = engine.RasterizeGlyph(font, capital, 2f, 0f, false);
            Assert.Greater(large.Width * large.Height, bitmap.Width * bitmap.Height, "twice the scale is more pixels ");
            Assert.Near(font.CapHeight * 2f, -large.Top, 2.5f, "twice as tall ");
            Assert.Greater(Ink(large.Pixels), Ink(bitmap.Pixels) * 3, "nearly four times the ink ");
        });

        Test.Run("[linux] the embedding levels the engine resolves itself are FriBidi's, for a text with no embeddings in it", () =>
        {
            if (!Bidi.ByFriBidi)
            {
                Console.WriteLine("  skipped: FriBidi is not on this system");
                return;
            }
            string[] texts =
            [
                "abc", "שלום", "abc שלום def", "שלום 123", "שלום 12.5", "מחיר: 1,234.50 שקל", "مصر ١٢٣", "א\u05B8ל", "123 שלום",
                "Hello, world! 100% (foo)", "עברית ו-English, כולל 42 וגם 3.14", "السلام عليكم 1234", "مرحبا ١٢٣ world",
                "\U0001F600 שלום", "a_b 123-456", "«שלום»", "לא! כן?", "2 < 3 && 4 > 1",
                // Brackets: the pairs of the algorithm's rule on them.
                "(a)", "a (f)", "a 1 (f)", "א 1 (f)", "a (א) (f)", "(f) (א)", "a ()", "א (a) b", "a (ב) a", "a (f))", "a ((f)",
                "a [(f])", "x (y [z] {w} \u3008v\u3009) u", "א (ב (ג) ד) ה", "x\u0301 (y\u0315) z", "a \u2329f\u232A b", "a (1)", "א (1)", "1 (a)", "א 2 (a)",
            ];
            foreach (string text in texts)
            {
                foreach (bool rtl in new[] { false, true })
                {
                    byte[] own = Bidi.ImplicitLevels(text, rtl);
                    byte[]? fribidi = Bidi.FriBidiLevels(text, rtl);
                    Assert.NotNull(fribidi);
                    Assert.Equal(string.Join(",", fribidi!), string.Join(",", own), $"{(rtl ? "rtl" : "ltr")} '{text}' ");
                }
            }
        });

        Test.Run("[linux] a disposed FreeTypeEngine refuses to work, and may be disposed again", () =>
        {
            var engine = new FreeTypeEngine();
            _ = Shape(engine, "disposed 中文");
            engine.Dispose();
            engine.Dispose();
            Assert.Throws<ObjectDisposedException>(() => engine.ResolveFont(Style));
        });
    }

    private static int[] GlyphClusters(ShapedRun run)
    {
        var clusters = new int[run.Glyphs.Length];
        for (int i = 0; i < clusters.Length; i++)
        {
            clusters[i] = run.Glyphs[i].Cluster;
        }
        return clusters;
    }
}
