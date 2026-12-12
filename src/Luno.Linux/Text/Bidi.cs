// The bidirectional algorithm as the text engine needs it: the embedding
// level of every character of a paragraph, which says which way each run
// reads, and the order the runs of a line are drawn in. FriBidi resolves
// the levels where the system has it. Otherwise they are resolved here by
// the algorithm's implicit rules (UAX #9, W1 to I2), which leave the
// explicit embeddings and isolates of a text out: the text reads as if they
// were not there.

using System;
using System.Globalization;
using Luno.Linux.Interop;

namespace Luno.Linux.Text;

internal static unsafe class Bidi
{
    /// <summary>The classes the implicit rules read beyond the table's: a
    /// letter that reads left to right, a mark that reads with the letter
    /// before it, and a character that reads with the text around it.</summary>
    private const byte Left = 8;
    private const byte Mark = 9;
    private const byte Neutral = 10;

    /// <summary>Whether FriBidi resolves the levels on this system.</summary>
    internal static bool ByFriBidi => FriBidi.Present;

    /// <summary>The embedding level of every UTF-16 code unit of a
    /// paragraph laid out in the direction <paramref name="rtl"/> asks: an
    /// odd level reads right to left.</summary>
    internal static byte[] Levels(string text, bool rtl)
    {
        if (text.Length == 0)
        {
            return [];
        }
        return ByFriBidi ? FriBidiLevels(text, rtl) ?? ImplicitLevels(text, rtl) : ImplicitLevels(text, rtl);
    }

    /// <summary>Puts <paramref name="runs"/>, which are in the order they
    /// read, in the order they are drawn, left to right: the reordering of
    /// the algorithm (L2), by the level <paramref name="level"/> gives each
    /// of them. Runs of a line are given, in the order they read.</summary>
    internal static void Reorder<T>(Span<T> runs, Func<T, int> level)
    {
        int highest = 0;
        foreach (T run in runs)
        {
            highest = Math.Max(highest, level(run));
        }
        for (int at = highest; at >= 1; at--)
        {
            int i = 0;
            while (i < runs.Length)
            {
                if (level(runs[i]) < at)
                {
                    i++;
                    continue;
                }
                int j = i;
                while (j < runs.Length && level(runs[j]) >= at)
                {
                    j++;
                }
                runs.Slice(i, j - i).Reverse();
                i = j;
            }
        }
    }

    /// <summary>The levels FriBidi resolves for a paragraph laid out in the
    /// direction <paramref name="rtl"/> asks: null where it fails, as where
    /// the text nests its embeddings too deep for it.</summary>
    internal static byte[]? FriBidiLevels(string text, bool rtl)
    {
        int length = text.Length;
        var characters = new uint[length];
        var levels = new byte[length];
        int count = 0;
        for (int i = 0; i < length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < length && char.IsLowSurrogate(text[i + 1]))
            {
                characters[count++] = (uint)char.ConvertToUtf32(c, text[i + 1]);
                i++;
            }
            else
            {
                characters[count++] = c;
            }
        }
        var resolved = new byte[count];
        fixed (uint* p = characters)
        {
            if (!FriBidi.Levels(p, count, rtl ? Fribidi.RightToLeft : Fribidi.LeftToRight, resolved))
            {
                return null;
            }
        }
        // Back to code units: the two of a surrogate pair share a level.
        for (int i = 0, j = 0; i < length; i++, j++)
        {
            levels[i] = resolved[j];
            if (char.IsHighSurrogate(text[i]) && i + 1 < length && char.IsLowSurrogate(text[i + 1]))
            {
                levels[++i] = resolved[j];
            }
        }
        return levels;
    }

    /// <summary>The levels of the implicit rules, for a paragraph in one
    /// embedding level: they are the paragraph's, or one or two above it.</summary>
    internal static byte[] ImplicitLevels(string text, bool rtl)
    {
        int length = text.Length;
        byte[] classes = new byte[length];
        var marks = new bool[length];        // the nonspacing marks, which read with the character before
        var brackets = new uint[length];     // what each bracket is the pair of
        for (int i = 0; i < length; i++)
        {
            char c = text[i];
            if (char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(text[i - 1]))
            {
                classes[i] = byte.MaxValue;   // the low half of a pair: read with its high half
                continue;
            }
            uint code = c;
            if (char.IsHighSurrogate(c) && i + 1 < length && char.IsLowSurrogate(text[i + 1]))
            {
                code = (uint)char.ConvertToUtf32(c, text[i + 1]);
            }
            classes[i] = ClassOf(code);
            marks[i] = classes[i] == Mark;
            brackets[i] = BidiTable.BracketOf(code);
        }

        byte embedding = rtl ? (byte)1 : (byte)0;
        byte start = rtl ? BidiClass.RightToLeft : Left;   // sos: the class before the text is its embedding's direction
        for (int i = 0; i < length; i++)
        {
            if (marks[i])
            {
                classes[i] = i == 0 ? start : Previous(classes, i);   // W1
            }
        }
        byte strong = start;
        for (int i = 0; i < length; i++)
        {
            byte c = classes[i];
            if (c == BidiClass.EuropeanNumber && strong == BidiClass.ArabicLetter)
            {
                classes[i] = BidiClass.ArabicNumber;   // W2
            }
            else if (c is Left or BidiClass.RightToLeft or BidiClass.ArabicLetter)
            {
                strong = c;
            }
        }
        for (int i = 0; i < length; i++)
        {
            if (classes[i] == BidiClass.ArabicLetter)
            {
                classes[i] = BidiClass.RightToLeft;   // W3
            }
            if (classes[i] == BidiClass.CommonSeparator)
            {
                byte before = Previous(classes, i), after = Next(classes, i);   // W4
                if (before == after && (after == BidiClass.EuropeanNumber || after == BidiClass.ArabicNumber))
                {
                    classes[i] = after;
                }
            }
        }
        for (int i = length - 1; i >= 0; i--)
        {
            // W5: a terminator is a European number next to one, before it...
            if (classes[i] == BidiClass.EuropeanTerminator && Next(classes, i) == BidiClass.EuropeanNumber)
            {
                classes[i] = BidiClass.EuropeanNumber;
            }
        }
        for (int i = 0; i < length; i++)
        {
            if (classes[i] == BidiClass.EuropeanTerminator && Previous(classes, i) == BidiClass.EuropeanNumber)
            {
                classes[i] = BidiClass.EuropeanNumber;   // ... and after one
            }
        }
        strong = start;
        for (int i = 0; i < length; i++)
        {
            byte c = classes[i];
            if (c is BidiClass.EuropeanSeparator or BidiClass.EuropeanTerminator or BidiClass.CommonSeparator)
            {
                classes[i] = Neutral;   // W6
            }
            else if (c == BidiClass.EuropeanNumber && strong == Left)
            {
                classes[i] = Left;   // W7
            }
            else if (c is Left or BidiClass.RightToLeft)
            {
                strong = c;
            }
        }

        byte embeddingDirection = (embedding & 1) == 0 ? Left : BidiClass.RightToLeft;

        // N0: a pair of brackets is one thing. It takes the embedding's
        // direction where the strong text in it reads that way, or where
        // the first strong text before it does; the other way where that
        // text reads the other way. A pair with nothing strong in it is
        // left: N1 and N2 give its two the same direction by themselves.
        var openers = new Stack<(uint Canonical, int At)>();
        var pairs = new List<(int Open, int Close)>();
        for (int i = 0; i < length; i++)
        {
            uint bracket = brackets[i];
            if (bracket == 0)
            {
                continue;
            }
            uint canonical = bracket & 0x7FFF_FFFF;
            if ((bracket & 0x8000_0000) != 0)
            {
                openers.Push((canonical, i));
                continue;
            }
            // A closing bracket closes the nearest of its pair still open; what was opened after that never closes.
            bool matched = false;
            foreach ((uint open, _) in openers)
            {
                if (open == canonical)
                {
                    matched = true;
                    break;
                }
            }
            if (matched)
            {
                uint open;
                int at;
                do
                {
                    (open, at) = openers.Pop();
                } while (open != canonical);
                pairs.Add((at, i));
            }
        }
        pairs.Sort((a, b) => a.Open.CompareTo(b.Open));
        foreach ((int open, int close) in pairs)
        {
            byte resolved = 0;
            bool enclosed = false;
            for (int k = open + 1; k < close; k++)
            {
                byte c = classes[k];
                if (c is Left or BidiClass.RightToLeft or BidiClass.ArabicNumber or BidiClass.EuropeanNumber)
                {
                    enclosed = true;   // numbers count as right-to-left to this rule
                    if ((embeddingDirection == Left) == (c == Left))
                    {
                        resolved = embeddingDirection;
                        break;
                    }
                }
            }
            if (!enclosed)
            {
                continue;
            }
            if (resolved == 0)
            {
                byte before = start;
                for (int k = open - 1; k >= 0; k--)
                {
                    if (classes[k] is Left or BidiClass.RightToLeft)
                    {
                        before = classes[k];
                        break;
                    }
                }
                resolved = before != embeddingDirection ? before : embeddingDirection;
            }
            classes[open] = resolved;
            classes[close] = resolved;
            for (int k = open + 1; k < length && marks[k]; k++)
            {
                classes[k] = resolved;   // the marks on a bracket read with it
            }
            for (int k = close + 1; k < length && marks[k]; k++)
            {
                classes[k] = resolved;
            }
        }

        // N1 and N2: neutrals take the direction of the strong text around
        // them where it is the same on both sides, and the embedding's
        // otherwise. Numbers count as right-to-left to them. The ends of
        // the text read as the embedding's direction.
        strong = start;
        int pending = -1;
        for (int i = 0; i <= length; i++)
        {
            byte c = i < length ? classes[i] : embeddingDirection;
            if (c == byte.MaxValue)
            {
                continue;
            }
            if (c == Neutral)
            {
                pending = pending < 0 ? i : pending;
                continue;
            }
            byte direction = c == Left ? Left : BidiClass.RightToLeft;
            if (pending >= 0)
            {
                byte resolved = strong == direction ? direction : embeddingDirection;
                for (int k = pending; k < i; k++)
                {
                    if (classes[k] == Neutral)
                    {
                        classes[k] = resolved;
                    }
                }
                pending = -1;
            }
            strong = direction;
        }

        // I1 and I2. The second half of a surrogate pair is as its first.
        byte[] levels = new byte[length];
        for (int i = 0; i < length; i++)
        {
            byte c = classes[i];
            levels[i] = c == byte.MaxValue ? levels[i - 1]
                : (embedding & 1) == 0
                    ? (byte)(c == BidiClass.RightToLeft ? embedding + 1 : c is BidiClass.ArabicNumber or BidiClass.EuropeanNumber ? embedding + 2 : embedding)
                    : (byte)(c == Left || c is BidiClass.ArabicNumber or BidiClass.EuropeanNumber ? embedding + 1 : embedding);
        }
        return levels;
    }

    /// <summary>The class of the character before <paramref name="at"/>.</summary>
    private static byte Previous(byte[] classes, int at)
    {
        for (int i = at - 1; i >= 0; i--)
        {
            if (classes[i] != byte.MaxValue)
            {
                return classes[i];
            }
        }
        return classes[at];
    }

    private static byte Next(byte[] classes, int at)
    {
        for (int i = at + 1; i < classes.Length; i++)
        {
            if (classes[i] != byte.MaxValue)
            {
                return classes[i];
            }
        }
        return classes[at];
    }

    /// <summary>The class of a character: the table's where it has one, and
    /// otherwise what .NET says of it.</summary>
    private static byte ClassOf(uint code)
    {
        byte table = BidiTable.ClassOf(code);
        if (table != BidiClass.None)
        {
            return table;
        }
        if (code == 0x200E)
        {
            return Left;   // left-to-right mark
        }
        return CharUnicodeInfo.GetUnicodeCategory((int)code) switch
        {
            UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark => Mark,
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber => Left,
            _ => Neutral,
        };
    }
}
