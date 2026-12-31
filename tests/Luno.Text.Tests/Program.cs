// Unit tests for platform-independent Luno.Text: multi-paragraph layout, wrapping,
// alignment, ellipsis truncation, caret/hit-test/selection, word navigation, and atlas painting.

using Luno.Core;
using Luno.Scene;
using Luno.Testing;
using Luno.Text;

namespace Luno.Text.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("Multi-paragraph layout and alignment", () =>
        {
            using var sys = new TextSystem(new StubTextEngine());
            var style = new TextStyle("system-ui", Size: 16f);
            TextLayout layout = sys.Layout("Hello\r\n世界\n", style, maxWidth: 200f, align: TextAlign.Center);

            Assert.Equal(3, layout.Lines.Length, "3 lines including trailing empty ");
            Assert.Equal(0, layout.Lines[0].Start, "line 0 start ");
            Assert.Equal(5, layout.Lines[0].End, "line 0 end ");
            Assert.Equal(7, layout.Lines[1].Start, "line 1 start after CRLF ");
            Assert.Equal(9, layout.Lines[1].End, "line 1 end ");
            Assert.Equal(10, layout.Lines[2].Start, "line 2 start ");
            Assert.True(layout.Lines[0].OffsetX > 0f, "centered line 0 has positive OffsetX");
            Assert.True(layout.Height > 0f, "layout height positive");
        });

        Test.Run("Wrapping and max-lines ellipsis truncation", () =>
        {
            using var sys = new TextSystem(new StubTextEngine());
            var style = new TextStyle("system-ui", Size: 16f);
            TextLayout layout = sys.Layout("Alpha Beta Gamma Delta Epsilon", style, maxWidth: 100f, maxLines: 2, ellipsis: true);

            Assert.Equal(2, layout.Lines.Length, "clamped to 2 lines ");
            Assert.True(layout.IsTruncated, "marked truncated");
            Assert.True(layout.Lines[1].Runs.Length > 0, "ellipsis run appended");
        });

        Test.Run("Caret, hit testing, and selection rectangles", () =>
        {
            using var sys = new TextSystem(new StubTextEngine());
            var style = new TextStyle("system-ui", Size: 20f);
            TextLayout layout = sys.Layout("Hi 世界", style);

            CaretInfo c0 = layout.CaretAt(0);
            CaretInfo c3 = layout.CaretAt(3);
            CaretInfo cEnd = layout.CaretAt(5);
            Assert.Equal(0f, c0.X, "caret at 0 ");
            Assert.Greater(c3.X, c0.X, "caret advances ");
            Assert.Greater(cEnd.X, c3.X, "caret advances across CJK ");

            Assert.Equal(0, layout.HitTest(-10f, 5f), "hit left of line ");
            Assert.Equal(5, layout.HitTest(1000f, 5f), "hit right of line ");
            Assert.Equal(3, layout.HitTest(c3.X + 0.5f, 5f), "hit at index 3 ");

            Rect[] sel = layout.SelectionRects(1, 4);
            Assert.Equal(1, sel.Length, "single-line selection rect ");
            Assert.Greater(sel[0].W, 0f, "selection width ");
        });

        Test.Run("Cluster and word navigation", () =>
        {
            using var sys = new TextSystem(new StubTextEngine());
            TextLayout layout = sys.Layout("hello world", new TextStyle(Size: 14f));

            Assert.Equal(5, layout.MoveNextWord(0), "next word from 0 ");
            Assert.Equal(11, layout.MoveNextWord(5), "next word from 5 ");
            Assert.Equal(6, layout.MovePrevWord(11), "prev word from 11 ");
            Assert.Equal(0, layout.MovePrevWord(6), "prev word from 6 ");
        });

        Test.Run("Paint populates Scene glyphs and MaskAtlas", () =>
        {
            using var sys = new TextSystem(new StubTextEngine());
            TextLayout layout = sys.Layout("Luno 中文", new TextStyle(Size: 16f));
            var scene = new Scene.Scene { Width = 200, Height = 60 };

            sys.Paint(scene, layout, xDip: 10f, yDip: 10f, scale: 1f, color: new Color(255, 255, 255, 255));

            Assert.Equal(1, scene.Ops.Count, "single OpKind.Glyphs op ");
            Assert.Equal(OpKind.Glyphs, scene.Ops[0].Kind, "op kind ");
            Assert.Equal(6, scene.Glyphs.Count, "6 non-space glyphs (L,u,n,o,中,文) ");
            Assert.True(ReferenceEquals(scene.MaskAtlas, sys.MaskAtlas), "scene wired to MaskAtlas");
        });

        Test.Run("Optical selection bounds stay tight and aligned with caret for tall line heights", () =>
        {
            using var sys = new TextSystem(new StubTextEngine());
            var style = new TextStyle("system-ui", Size: 14f, LineHeight: 28f);
            TextLayout layout = sys.Layout("First line\nSecond line", style);

            LayoutLine line0 = layout.Lines[0];
            LayoutLine line1 = layout.Lines[1];
            Assert.Equal(28f, line0.Height, "full line height preserved ");
            Assert.True(line0.SelectionHeight < line0.Height, "selection tighter than 2x line height");
            Assert.True(line0.SelectionTop >= line0.Top, "selection top inside line box");
            Assert.True(line0.SelectionTop + line0.SelectionHeight <= line0.Top + line0.Height, "selection bottom inside line box");
            Assert.True(line1.SelectionTop > line0.SelectionTop + line0.SelectionHeight, "consecutive lines do not overlap");

            Rect[] sel = layout.SelectionRects(0, 5);
            CaretInfo caret = layout.CaretAt(5);
            Assert.Equal(1, sel.Length, "selection rect count ");
            Assert.Near(sel[0].Y, caret.Y, 1e-3f, "caret Y matches selection Y ");
            Assert.Near(sel[0].H, caret.Height, 1e-3f, "caret height matches selection height ");
        });

        Test.Run("Selection and caret interpolate inside multi-char ligature cluster", () =>
        {
            // Simulate a 2-char ligature ("fi") followed by 'n' in one run.
            var font = new Font(14f, 11f, 3f, 0f, 1, capHeight: 10f);
            var glyphs = new[]
            {
                new ShapedGlyph { Font = font, GlyphId = 1, X = 0f, Y = 0f, Advance = 12f, Cluster = 0 },
                new ShapedGlyph { Font = font, GlyphId = 2, X = 12f, Y = 0f, Advance = 8f, Cluster = 2 },
            };
            var eng = new LigatureStubEngine(font, glyphs);
            using var ligSys = new TextSystem(eng);
            TextLayout layout = ligSys.Layout("fin", new TextStyle(Size: 14f));
            CaretInfo mid = layout.CaretAt(1);
            Assert.Near(6f, mid.X, 1e-2f, "mid-ligature caret interpolates to half advance (not line end) ");
            Rect[] sel = layout.SelectionRects(1, 3);
            Assert.Equal(1, sel.Length, "ligature selection count ");
            Assert.Near(6f, sel[0].X, 1e-2f, "ligature selection starts at 6 ");
            Assert.Near(14f, sel[0].W, 1e-2f, "ligature selection width ");
        });

        Test.Run("Short-text LRU layout cache reuses TextLayout and bounds capacity", () =>
        {
            var counting = new CountingEngine(new StubTextEngine());
            using var ts = new TextSystem(counting);
            var st = new TextStyle(Size: 14f);

            TextLayout l1 = ts.Layout("Save", in st, maxWidth: 0f);
            TextLayout l2 = ts.Layout("Save", in st, maxWidth: 0f);
            Assert.True(ReferenceEquals(l1, l2), "repeated short text hits LRU cache");
            Assert.Equal(1, counting.ShapeCalls, "ShapeParagraph called only once for cached short text");

            // Different maxWidth misses cache
            TextLayout l3 = ts.Layout("Save", in st, maxWidth: 100f);
            Assert.False(ReferenceEquals(l1, l3));
            Assert.Equal(2, counting.ShapeCalls);

            // Long text (> 64 chars) bypasses short-text LRU
            string longText = new string('a', 80);
            _ = ts.Layout(longText, in st);
            _ = ts.Layout(longText, in st);
            Assert.Equal(4, counting.ShapeCalls, "long text is not inserted into short-text LRU");

            // Eviction past capacity (256): pushing 260 distinct keys evicts oldest
            for (int i = 0; i < 260; i++)
            {
                _ = ts.Layout($"k{i}", in st);
            }
            int beforeRecheck = counting.ShapeCalls;
            _ = ts.Layout("k259", in st);
            Assert.Equal(beforeRecheck, counting.ShapeCalls, "MRU entry k259 stays cached");
            _ = ts.Layout("Save", in st, maxWidth: 0f);
            Assert.Equal(beforeRecheck + 1, counting.ShapeCalls, "evicted oldest entry recomputed");
        });

        Test.Run("LayoutAppend shapes only appended tail paragraph and matches full Layout", () =>
        {
            var counting = new CountingEngine(new StubTextEngine());
            using var ts = new TextSystem(counting);
            var st = new TextStyle(Size: 14f, LineHeight: 20f);

            string p1 = "Line 1: alpha\nLine 2: beta\nLine 3: gamma\n";
            TextLayout prev = ts.Layout(p1, in st, maxWidth: 200f);
            int callsAfterInit = counting.ShapeCalls;

            string p2 = p1 + "Line 4: delta\n";
            TextLayout inc = ts.LayoutAppend(prev, p2, in st, maxWidth: 200f);
            // Only the newly appended tail ("Line 4: delta\n" => 2 paras incl empty trailing) is shaped, NOT lines 1..3!
            Assert.True(counting.ShapeCalls - callsAfterInit <= 2, $"expected <=2 tail shape calls, got {counting.ShapeCalls - callsAfterInit}");

            TextLayout full = ts.Layout(p2, in st, maxWidth: 200f);
            Assert.Equal(full.Lines.Length, inc.Lines.Length, "line count matches full layout");
            Assert.Near(full.Width, inc.Width, 0.01f, "width matches full layout");
            Assert.Near(full.Height, inc.Height, 0.01f, "height matches full layout");
            for (int i = 0; i < full.Lines.Length; i++)
            {
                Assert.Equal(full.Lines[i].Start, inc.Lines[i].Start, $"line {i} Start");
                Assert.Equal(full.Lines[i].End, inc.Lines[i].End, $"line {i} End");
                Assert.Near(full.Lines[i].Top, inc.Lines[i].Top, 0.01f, $"line {i} Top");
                Assert.Near(full.Lines[i].Baseline, inc.Lines[i].Baseline, 0.01f, $"line {i} Baseline");
            }
        });

        return Test.Exit();
    }

    private sealed class CountingEngine(ITextEngine inner) : ITextEngine
    {
        public int ShapeCalls { get; private set; }
        public Font ResolveFont(in TextStyle style) => inner.ResolveFont(in style);
        public ShapedLine[] ShapeParagraph(string paragraph, in TextStyle style, ReadOnlySpan<TextSpan> spans, float maxWidth, bool rtl = false)
        {
            ShapeCalls++;
            return inner.ShapeParagraph(paragraph, in style, spans, maxWidth, rtl);
        }
        public GlyphBitmap RasterizeGlyph(Font f, uint glyphId, float scale, float dx, bool subpixel) => inner.RasterizeGlyph(f, glyphId, scale, dx, subpixel);
        public int SubpixelBins(Font f, float scale, bool subpixel) => inner.SubpixelBins(f, scale, subpixel);
        public float SnapBaseline(float y) => inner.SnapBaseline(y);
        public (TextParams Params, bool Subpixel) GetTextParams() => inner.GetTextParams();
        public void Dispose() => inner.Dispose();
    }

    private sealed class LigatureStubEngine(Font font, ShapedGlyph[] glyphs) : ITextEngine
    {
        public Font ResolveFont(in TextStyle style) => font;
        public ShapedLine[] ShapeParagraph(string paragraph, in TextStyle style, ReadOnlySpan<TextSpan> spans, float maxWidth, bool rtl = false) =>
            [new ShapedLine(0, paragraph.Length, [new ShapedRun(font, 0, paragraph.Length, glyphs)], 20f)];
        public GlyphBitmap RasterizeGlyph(Font f, uint glyphId, float scale, float dx, bool subpixel) => default;
        public int SubpixelBins(Font f, float scale, bool subpixel) => 1;
        public float SnapBaseline(float y) => MathF.Round(y);
        public (TextParams Params, bool Subpixel) GetTextParams() => (default, false);
        public void Dispose() { }
    }
}
