// The text engine's pure logic, which runs on every OS: where the Unicode
// line breaking rules let a line break, the order the runs of a bidi line
// are drawn in, the embedding levels the engine resolves itself, and the
// weights and families as fontconfig has them.

using System;
using Luno.Linux.Interop;
using Luno.Linux.Text;
using Luno.Testing;
using Luno.Text;

namespace Luno.Linux.Tests;

internal static class TextTests
{
    /// <summary>Where a line may start, as the indexes of the text it
    /// does: the rest are where none may.</summary>
    private static int[] BreaksBefore(string text)
    {
        var at = new List<int>();
        bool[] starts = LineBreak.Opportunities(text);
        for (int i = 0; i < starts.Length; i++)
        {
            if (starts[i])
            {
                at.Add(i);
            }
        }
        return [.. at];
    }

    private static string Show(string text, int[] at)
    {
        // "The quick|brown": a bar where a line may start.
        var shown = new System.Text.StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (Array.IndexOf(at, i) >= 0)
            {
                shown.Append('|');
            }
            shown.Append(text[i]);
        }
        return shown.ToString();
    }

    private static void AssertBreaks(string text, params int[] expected)
    {
        int[] at = BreaksBefore(text);
        Assert.Equal(string.Join(",", expected), string.Join(",", at), $"where lines may start in {Show(text, at)} ");
    }

    internal static void Run()
    {
        Test.Run("the line breaking table knows the classes of the characters", () =>
        {
            // What LineBreak.txt of the Unicode Character Database says, as tools/gen/text_tables.py put it.
            Assert.Equal(LineBreakClass.Alphabetic, LineBreakTable.ClassOf('a'), "a ");
            Assert.Equal(LineBreakClass.Alphabetic, LineBreakTable.ClassOf('é'), "é ");
            Assert.Equal(LineBreakClass.HebrewLetter, LineBreakTable.ClassOf('א'), "a Hebrew letter: the rules read it apart ");
            Assert.Equal(LineBreakClass.Space, LineBreakTable.ClassOf(' '), "space ");
            Assert.Equal(LineBreakClass.Hyphen, LineBreakTable.ClassOf('-'), "hyphen ");
            Assert.Equal(LineBreakClass.InfixSeparator, LineBreakTable.ClassOf(','), "comma ");
            Assert.Equal(LineBreakClass.InfixSeparator, LineBreakTable.ClassOf('.'), "full stop ");
            Assert.Equal(LineBreakClass.PrefixNumeric, LineBreakTable.ClassOf('$'), "dollar ");
            Assert.Equal(LineBreakClass.Numeric, LineBreakTable.ClassOf('7'), "digit ");
            Assert.Equal(LineBreakClass.Glue, LineBreakTable.ClassOf('\u00A0'), "no-break space ");
            Assert.Equal(LineBreakClass.WordJoiner, LineBreakTable.ClassOf('\u2060'), "word joiner ");
            Assert.Equal(LineBreakClass.ZeroWidthSpace, LineBreakTable.ClassOf('\u200B'), "zero width space ");
            Assert.Equal(LineBreakClass.ZeroWidthJoiner, LineBreakTable.ClassOf('\u200D'), "zero width joiner ");
            Assert.Equal(LineBreakClass.CombiningMark, LineBreakTable.ClassOf('\u0301'), "combining acute ");
            Assert.Equal(LineBreakClass.Ideographic, LineBreakTable.ClassOf('中'), "a CJK ideograph ");
            Assert.Equal(LineBreakClass.BreakAfter, LineBreakTable.ClassOf('\u3000'), "an ideographic space: a line may start after it ");
            Assert.Equal(LineBreakClass.ClosePunctuation, LineBreakTable.ClassOf('。'), "ideographic full stop ");
            Assert.Equal(LineBreakClass.OpenPunctuation, LineBreakTable.ClassOf('「'), "left corner bracket ");
            Assert.Equal(LineBreakClass.Ideographic, LineBreakTable.ClassOf('ア'), "a katakana letter ");
            Assert.Equal(LineBreakClass.HangulLV, LineBreakTable.ClassOf('\uAC00'), "a Hangul syllable with no final ");
            Assert.Equal(LineBreakClass.HangulLVT, LineBreakTable.ClassOf('\uAC01'), "a Hangul syllable with a final ");
            Assert.Equal(LineBreakClass.HangulLJamo, LineBreakTable.ClassOf('\u1100'), "a leading jamo ");
            Assert.Equal(LineBreakClass.HangulVJamo, LineBreakTable.ClassOf('\u1161'), "a vowel jamo ");
            Assert.Equal(LineBreakClass.HangulTJamo, LineBreakTable.ClassOf('\u11A8'), "a trailing jamo ");
            Assert.Equal(LineBreakClass.RegionalIndicator, LineBreakTable.ClassOf(0x1F1E6), "a regional indicator ");
            Assert.Equal(LineBreakClass.EmojiModifier, LineBreakTable.ClassOf(0x1F3FB), "an emoji modifier ");
            Assert.Equal(LineBreakClass.Ideographic, LineBreakTable.ClassOf(0x1F600), "an emoji ");
            Assert.Equal(LineBreakClass.Alphabetic, LineBreakTable.ClassOf(0x10FFFF), "what is unassigned ");
            Assert.Equal(LineBreakClass.Alphabetic, LineBreakTable.ClassOf(0xE000), "a private use character ");
        });

        Test.Run("a line breaks at spaces, after hyphens, and between ideographs, and not inside a word, a number or a bracketed pair", () =>
        {
            AssertBreaks("Hello, world! foo", 7, 14);
            AssertBreaks("Hello", []);
            AssertBreaks("foo-bar-baz", 4, 8);         // after the hyphens
            AssertBreaks("3-4");                        // not in a number
            AssertBreaks("3.14");
            AssertBreaks("1,000");
            AssertBreaks("$100");
            AssertBreaks("100%");
            AssertBreaks("www.foo.com/bar", 12);        // after the slash: not at the dots
            AssertBreaks("foo(bar) baz", 9);
            AssertBreaks("foo (bar)", 4);               // not between the space and the bracket
            AssertBreaks("a\u00A0b");                   // a no-break space
            AssertBreaks("a\u2060b");                   // a word joiner
            AssertBreaks("a\u00A0\u00A0b");
            AssertBreaks("a\u200Bb", 2);                // a zero width space: after it
            AssertBreaks("e\u0301 x", 3);                // a mark stays on its letter
            AssertBreaks("中文测试", 1, 2, 3);
            AssertBreaks("中\u3000文", 2);                // an ideographic space: after it, not before
            AssertBreaks("「日本語」", 2, 3);           // not after the opening corner bracket, nor before the closing one
            AssertBreaks("中文abc", 1, 2);              // an ideograph and a letter break apart
            AssertBreaks("한국어를", 1, 2, 3);          // between Korean syllables
            AssertBreaks("\u1100\u1161\u11A8");         // not inside one: a leading jamo, a vowel and a trailing one
            AssertBreaks("\U0001F1EF\U0001F1F5\U0001F1FA\U0001F1F8", 4);   // two flags: not inside either
            AssertBreaks("a \U0001F468\u200D\U0001F469 b", 2, 8);
            AssertBreaks("a\u0323.\u2026b", 4);         // not before the ellipsis
            AssertBreaks("a, b", 3);
            AssertBreaks("a \"b\" c", 2, 6);            // not before a quotation mark, nor after one
            AssertBreaks("(a) [b]", 4);
            AssertBreaks("foo: bar", 5);
            AssertBreaks("hello——there", 5, 7);        // not between two em dashes
        });

        Test.Run("the runs of a line are drawn from the highest level in, each the reverse of the one it reads in", () =>
        {
            // Levels of six runs, left to right as they read.
            int[] levels = [0, 1, 2, 2, 1, 0];
            int[] runs = [0, 1, 2, 3, 4, 5];
            Bidi.Reorder(runs, run => levels[run]);
            Assert.Equal("0,4,2,3,1,5", string.Join(",", runs));

            // What a right-to-left sentence with a number in it is: five runs, the number left to right inside.
            levels = [1, 1, 1, 1, 1, 2, 2, 2];
            runs = [0, 1, 2, 3, 4, 5, 6, 7];
            Bidi.Reorder(runs, run => levels[run]);
            Assert.Equal("5,6,7,4,3,2,1,0", string.Join(",", runs));

            runs = [0, 1, 2];
            Bidi.Reorder(runs, _ => 0);
            Assert.Equal("0,1,2", string.Join(",", runs));
        });

        Test.Run("the engine resolves embedding levels by the implicit rules of the bidirectional algorithm", () =>
        {
            string Levels(string text, bool rtl = false) => string.Join(",", Bidi.ImplicitLevels(text, rtl));

            Assert.Equal("0,0,0", Levels("abc"));
            Assert.Equal("1,1,1,1", Levels("שלום"));             // Hebrew letters read right to left in a left-to-right paragraph
            Assert.Equal("1,1,1,1", Levels("שלום", rtl: true));
            Assert.Equal("0,0,0,0,1,1,1,1,0,0,0,0", Levels("abc שלום def"));   // the spaces take the paragraph's direction, between two
            Assert.Equal("2,2,2,1,1,1,1,1,1,2,2,2", Levels("abc שלום def", rtl: true));
            Assert.Equal("0,0,0,0,0,0,0", Levels("abc 123"));   // digits after a left-to-right letter are left to right
            Assert.Equal("0,0,0,0,1,1,1,1", Levels("123 שלום"));
            Assert.Equal("1,1,1,1,1,2,2,2", Levels("שלום 123", rtl: true));   // in a right-to-left paragraph they read left to right in it
            Assert.Equal("1,1,1,1,1,2,2,2,2", Levels("שלום 12.5", rtl: true));   // with their separator
            Assert.Equal("1,1,1,1,2,2,2", Levels("مصر ١٢٣", rtl: true));          // Arabic letters and Arabic-Indic digits
            Assert.Equal("1,1,1", Levels("א\u05B8ל", rtl: true));               // a point stays on its letter
            Assert.Equal("1,1,1,2,2,1,1,1", Levels("אב cd אב", rtl: true));   // a space between two directions reads as the paragraph does
            Assert.Equal("0,0,0,1,1,1,1", Levels("\U0001F600 שלום"));   // a surrogate pair is one character, and a symbol is neutral
        });

        Test.Run("a pair of brackets takes the embedding's direction, or the direction of the strong text before it where that is the other one", () =>
        {
            string Levels(string text, bool rtl = false) => string.Join(",", Bidi.ImplicitLevels(text, rtl));

            // Left to right: the embedding's is the letters', whichever the text in the brackets reads.
            Assert.Equal("0,0,0,0,0", Levels("a (b)"));
            Assert.Equal("0,0,0,1,1,1,1,0,0,0", Levels("a (שלום) b"));
            Assert.Equal("1,1,1,1,0,0,0,0,0,0", Levels("שלום (abc)"));
            // Right to left, with nothing right to left before or in them: they go with what is before them.
            Assert.Equal("2,2,2,2,2", Levels("a (f)", rtl: true));
            Assert.Equal("2,2,2,2,2,2,2", Levels("a 1 (f)", rtl: true));   // a number is not strong text before them
            Assert.Equal("1,1,2,1,1,2,1", Levels("א 1 (f)", rtl: true));
            // Right to left, at the start of the text: the embedding's.
            Assert.Equal("1,2,2,2,1", Levels("(abc)", rtl: true));
            Assert.Equal("1,2,1,1,1,1,1", Levels("(f) (א)", rtl: true));
            Assert.Equal("2,1,1,1,1,1,1,2,1", Levels("a (א) (f)", rtl: true));
            // Nothing strong in them: the two resolve each by itself, to the same direction.
            Assert.Equal("2,1,1,1", Levels("a ()", rtl: true));
            Assert.Equal("0,0,0,0", Levels("a ()"));
            // Brackets that pair as the algorithm pairs them, not as they stand.
            Assert.Equal("2,2,2,2,2,2,1", Levels("a [(f])", rtl: true));   // the square ones pair over the round ones
            Assert.Equal("2,2,2,2,2,2", Levels("a ((f)", rtl: true));
            Assert.Equal("2,2,2,2,2,1", Levels("a (f))", rtl: true));
            Assert.Equal("2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2,2", Levels("x (y [z] {w} \u3008v\u3009) u", rtl: true));
            Assert.Equal("2,2,2,2,2,2,2", Levels("a \u2329f\u232A b", rtl: true));   // angle brackets that are the corner brackets' equals
            // A number in them counts as right to left to the rule on them, where it reads right to left.
            Assert.Equal("1,1,1,2,1", Levels("\u05D0 (1)", rtl: true));
            Assert.Equal("2,2,2,2,2", Levels("a (1)", rtl: true));   // after a left-to-left letter it reads left to right, and they go with the letter
            Assert.Equal("0,0,0,0,0", Levels("1 (a)"));
            Assert.Equal("1,1,2,0,0,0,0", Levels("\u05D0 2 (a)"));   // the number is right to left, the letters in the brackets left to right
        });

        Test.Run("fontconfig weights are CSS weights on its own scale", () =>
        {
            Assert.Equal(0, FontMatcher.Weight(100));
            Assert.Equal(40, FontMatcher.Weight(200));
            Assert.Equal(50, FontMatcher.Weight(300));
            Assert.Equal(80, FontMatcher.Weight(400));
            Assert.Equal(100, FontMatcher.Weight(500));
            Assert.Equal(180, FontMatcher.Weight(600));
            Assert.Equal(200, FontMatcher.Weight(700));
            Assert.Equal(205, FontMatcher.Weight(800));
            Assert.Equal(210, FontMatcher.Weight(900));
            Assert.Equal(90, FontMatcher.Weight(450));
            Assert.Equal(190, FontMatcher.Weight(650));
            Assert.Equal(0, FontMatcher.Weight(0));
            Assert.Equal(210, FontMatcher.Weight(1000));
        });

        Test.Run("a family list is asked of fontconfig with its generic families", () =>
        {
            Assert.Equal("sans-serif", FreeTypeEngine.Families("system-ui"));
            Assert.Equal("sans-serif", FreeTypeEngine.Families(" ui-sans-serif "));
            Assert.Equal("monospace", FreeTypeEngine.Families("ui-monospace"));
            Assert.Equal("serif", FreeTypeEngine.Families("serif"));
            Assert.Equal("DejaVu Sans,sans-serif", FreeTypeEngine.Families("  DejaVu Sans , sans-serif "));
            Assert.Equal("Nothing,monospace", FreeTypeEngine.Families(" \"Nothing\" , monospace "));
            Assert.Equal("sans-serif", FreeTypeEngine.Families(""));
            Assert.Equal("sans-serif", FreeTypeEngine.Families(" , "));
        });
    }
}
