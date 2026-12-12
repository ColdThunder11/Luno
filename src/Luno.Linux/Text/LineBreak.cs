// Line breaking as the text engine needs it: where a paragraph may be cut
// into lines. It is the default pair table of the Unicode line breaking
// algorithm (UAX #14), as its rules LB2 to LB31 give it over the classes of
// LineBreakTable: a line may start before a character where no rule forbids
// it, and never at the start of the text. The mandatory breaks (LB4, LB5)
// are not looked for, as a paragraph has no line breaks in it.

using System;

namespace Luno.Linux.Text;

internal static class LineBreak
{
    /// <summary>The class before the first character: none.</summary>
    private const byte Start = byte.MaxValue;

    /// <summary>Where a line may start: whether one may before each UTF-16
    /// code unit of <paramref name="text"/>. The second half of a surrogate
    /// pair never has one.</summary>
    internal static bool[] Opportunities(ReadOnlySpan<char> text)
    {
        var starts = new bool[text.Length];
        byte last = Start;             // the class of the character before, as LB9 reads it
        byte beforeSpaces = Start;     // the class before the last run of spaces
        int indicators = 0;            // regional indicator characters in a row before
        bool afterJoiner = false;      // whether the character just before is a zero width joiner
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(text[i - 1]))
            {
                continue;
            }
            uint code = c;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                code = (uint)char.ConvertToUtf32(c, text[i + 1]);
            }
            byte cls = LineBreakTable.ClassOf(code);
            if (cls == LineBreakClass.CombiningMark || cls == LineBreakClass.ZeroWidthJoiner)
            {
                if (last is not (Start or LineBreakClass.Mandatory or LineBreakClass.CarriageReturn or LineBreakClass.LineFeed
                    or LineBreakClass.NextLine or LineBreakClass.Space or LineBreakClass.ZeroWidthSpace))
                {
                    afterJoiner = cls == LineBreakClass.ZeroWidthJoiner;
                    continue;   // LB9: it reads with the character before
                }
                cls = LineBreakClass.Alphabetic;   // LB10: with none that counts before, it is a letter
            }
            if (i > 0)
            {
                starts[i] = !afterJoiner && Allowed(beforeSpaces, last, cls, indicators);   // LB8a: nothing starts after a joiner
            }
            afterJoiner = false;
            indicators = cls == LineBreakClass.RegionalIndicator ? indicators + 1 : 0;
            if (cls != LineBreakClass.Space)
            {
                beforeSpaces = cls;
            }
            last = cls;
        }
        return starts;
    }

    /// <summary>LB2 to LB31: whether a line may start before a character of
    /// class <paramref name="next"/>, after one of class <paramref name="last"/>
    /// and, where that is a space, one of class <paramref name="before"/>.</summary>
    private static bool Allowed(byte before, byte last, byte next, int indicators)
    {
        if (Hard(next))
        {
            return false;   // LB6
        }
        if (Hard(last))
        {
            return last != LineBreakClass.CarriageReturn || next != LineBreakClass.LineFeed;   // LB3, LB5
        }
        if (next is LineBreakClass.Space or LineBreakClass.ZeroWidthSpace)
        {
            return false;   // LB7
        }
        if (last == LineBreakClass.Space)
        {
            // LB18 breaks after spaces, which the rules before it hold back.
            if (before == LineBreakClass.OpenPunctuation   // LB14
                || (before == LineBreakClass.Quotation && next == LineBreakClass.OpenPunctuation)   // LB15
                || (before is LineBreakClass.ClosePunctuation or LineBreakClass.CloseParenthesis && next == LineBreakClass.NonStarter)   // LB16
                || (before == LineBreakClass.BreakOpportunity && next == LineBreakClass.BreakOpportunity))   // LB17
            {
                return false;
            }
            return !ClosesOrSeparates(next);
        }
        if (last == LineBreakClass.ZeroWidthSpace)
        {
            return true;   // LB8
        }
        if (next == LineBreakClass.WordJoiner || last == LineBreakClass.WordJoiner)
        {
            return false;   // LB11
        }
        if (last == LineBreakClass.Glue)
        {
            return false;   // LB12
        }
        if (next == LineBreakClass.Glue)
        {
            return last is LineBreakClass.BreakAfter or LineBreakClass.Hyphen;   // LB12a
        }
        if (ClosesOrSeparates(next))
        {
            return false;   // LB13
        }
        if (last == LineBreakClass.OpenPunctuation   // LB14
            || (last == LineBreakClass.Quotation && next == LineBreakClass.OpenPunctuation)   // LB15
            || (last is LineBreakClass.ClosePunctuation or LineBreakClass.CloseParenthesis && next == LineBreakClass.NonStarter)   // LB16
            || (last == LineBreakClass.BreakOpportunity && next == LineBreakClass.BreakOpportunity))   // LB17
        {
            return false;
        }
        if (next == LineBreakClass.Quotation || last == LineBreakClass.Quotation)
        {
            return false;   // LB19
        }
        if (next == LineBreakClass.Contingent || last == LineBreakClass.Contingent)
        {
            return true;   // LB20
        }
        if (next is LineBreakClass.BreakAfter or LineBreakClass.Hyphen or LineBreakClass.NonStarter || last == LineBreakClass.BreakBefore)
        {
            return false;   // LB21
        }
        if (last == LineBreakClass.HebrewLetter && (next == LineBreakClass.Hyphen || next == LineBreakClass.BreakAfter))
        {
            return false;   // LB21a
        }
        if ((last == LineBreakClass.BreakAfterSymbol || last == LineBreakClass.HebrewLetter) && next == LineBreakClass.HebrewLetter)
        {
            return false;   // LB21b
        }
        if (next == LineBreakClass.Inseparable)
        {
            return false;   // LB22
        }
        bool letter = last is LineBreakClass.Alphabetic or LineBreakClass.HebrewLetter;
        bool letterNext = next is LineBreakClass.Alphabetic or LineBreakClass.HebrewLetter;
        bool numberBefore = last is LineBreakClass.PrefixNumeric or LineBreakClass.PostfixNumeric;
        bool numberNext = next is LineBreakClass.PrefixNumeric or LineBreakClass.PostfixNumeric;
        bool ideographic = last is LineBreakClass.Ideographic or LineBreakClass.EmojiBase or LineBreakClass.EmojiModifier;
        bool ideographicNext = next is LineBreakClass.Ideographic or LineBreakClass.EmojiBase or LineBreakClass.EmojiModifier;
        if ((letter && next == LineBreakClass.Numeric) || (last == LineBreakClass.Numeric && letterNext)   // LB23
            || (last == LineBreakClass.PrefixNumeric && ideographicNext) || (ideographic && next == LineBreakClass.PostfixNumeric)   // LB23a
            || (numberBefore && letterNext) || (letter && numberNext))   // LB24
        {
            return false;
        }
        // LB25.
        if (next == LineBreakClass.Numeric && (last == LineBreakClass.Numeric || last == LineBreakClass.Hyphen
            || last == LineBreakClass.InfixSeparator || last == LineBreakClass.BreakAfterSymbol || numberBefore))
        {
            return false;
        }
        if (numberNext && (last is LineBreakClass.ClosePunctuation or LineBreakClass.CloseParenthesis or LineBreakClass.Numeric))
        {
            return false;
        }
        if (next == LineBreakClass.OpenPunctuation && numberBefore)
        {
            return false;
        }
        // LB26 and LB27: a Korean syllable is never cut.
        bool syllable = last is LineBreakClass.HangulLJamo or LineBreakClass.HangulVJamo or LineBreakClass.HangulTJamo
            or LineBreakClass.HangulLV or LineBreakClass.HangulLVT;
        bool syllableNext = next is LineBreakClass.HangulLJamo or LineBreakClass.HangulVJamo or LineBreakClass.HangulTJamo
            or LineBreakClass.HangulLV or LineBreakClass.HangulLVT;
        if ((last == LineBreakClass.HangulLJamo && syllableNext)   // LB26
            || (last is LineBreakClass.HangulVJamo or LineBreakClass.HangulLV && (next == LineBreakClass.HangulVJamo || next == LineBreakClass.HangulTJamo))
            || (last is LineBreakClass.HangulTJamo or LineBreakClass.HangulLVT && next == LineBreakClass.HangulTJamo)
            || (syllable && next == LineBreakClass.PostfixNumeric)   // LB27
            || (last == LineBreakClass.PrefixNumeric && syllableNext))
        {
            return false;
        }
        if (letter && letterNext)
        {
            return false;   // LB28
        }
        if (last == LineBreakClass.InfixSeparator && letterNext)
        {
            return false;   // LB29
        }
        if ((letter || last == LineBreakClass.Numeric) && next == LineBreakClass.OpenPunctuation   // LB30
            || last == LineBreakClass.CloseParenthesis && (letter || next == LineBreakClass.Numeric))
        {
            return false;
        }
        if (last == LineBreakClass.RegionalIndicator && next == LineBreakClass.RegionalIndicator && (indicators & 1) == 1)
        {
            return false;   // LB30a: two make a flag
        }
        if (last == LineBreakClass.EmojiBase && next == LineBreakClass.EmojiModifier)
        {
            return false;   // LB30b
        }
        return true;   // LB31
    }

    /// <summary>Whether a line always ends at the character: the hard line
    /// breaks.</summary>
    private static bool Hard(byte cls)
    {
        return cls is LineBreakClass.Mandatory or LineBreakClass.CarriageReturn or LineBreakClass.LineFeed or LineBreakClass.NextLine;
    }

    /// <summary>What no line starts with after anything: the closing and
    /// the separating punctuation of LB13.</summary>
    private static bool ClosesOrSeparates(byte cls)
    {
        return cls is LineBreakClass.ClosePunctuation or LineBreakClass.CloseParenthesis or LineBreakClass.Exclamation
            or LineBreakClass.InfixSeparator or LineBreakClass.BreakAfterSymbol;
    }
}
