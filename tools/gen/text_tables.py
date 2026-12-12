#!/usr/bin/env python3
"""Generates the text engine's character tables from the data it is given:
the Unicode line breaking classes (LineBreak.txt of the Unicode Character
Database) and what tools/gen/bididump.c printed of FriBidi's classes and
brackets. tools/gen/text_tables.sh runs it.

    python3 text_tables.py <LineBreak.txt> <bidi.txt> <directory to write>

It writes LineBreakTable.cs and BidiTable.cs. A table is, for each of its
lookups, where every run of code points of one value starts and the value it
has up to the next start: a binary search reads them."""

import sys

LINE_BREAK_CLASSES = [
    # (class of LineBreak.txt, name), with LB1 applied: AI, SA, SG and the
    # unknown (XX) are alphabetic, and CJ is ideographic.
    ("AL", "Alphabetic"), ("AI", "Alphabetic"), ("SA", "Alphabetic"), ("SG", "Alphabetic"), ("XX", "Alphabetic"),
    ("BK", "Mandatory"), ("CR", "CarriageReturn"), ("LF", "LineFeed"), ("NL", "NextLine"),
    ("SP", "Space"), ("ZW", "ZeroWidthSpace"), ("CM", "CombiningMark"), ("ZWJ", "ZeroWidthJoiner"), ("WJ", "WordJoiner"),
    ("GL", "Glue"), ("CL", "ClosePunctuation"), ("CP", "CloseParenthesis"), ("EX", "Exclamation"),
    ("IS", "InfixSeparator"), ("SY", "BreakAfterSymbol"), ("OP", "OpenPunctuation"), ("QU", "Quotation"), ("NS", "NonStarter"),
    ("B2", "BreakOpportunity"), ("CB", "Contingent"), ("BA", "BreakAfter"), ("HY", "Hyphen"), ("BB", "BreakBefore"),
    ("HL", "HebrewLetter"), ("IN", "Inseparable"), ("NU", "Numeric"), ("PR", "PrefixNumeric"), ("PO", "PostfixNumeric"),
    ("ID", "Ideographic"), ("CJ", "Ideographic"), ("EB", "EmojiBase"), ("EM", "EmojiModifier"),
    ("H2", "HangulLV"), ("H3", "HangulLVT"), ("JL", "HangulLJamo"), ("JV", "HangulVJamo"), ("JT", "HangulTJamo"),
    ("RI", "RegionalIndicator"),
]
LINE_BREAK_DEFAULT = "Alphabetic"
LINE_BREAK_LAST = 0x10FFFF

BIDI_CLASSES = [
    # (class, name): those the implicit rules of the algorithm reads. The left-to-right
    # class, and every class in no run, is None: Bidi looks at what .NET says of it.
    ("L", "None"),
    ("R", "RightToLeft"), ("AL", "ArabicLetter"), ("AN", "ArabicNumber"), ("EN", "EuropeanNumber"),
    ("ES", "EuropeanSeparator"), ("ET", "EuropeanTerminator"), ("CS", "CommonSeparator"),
]
BIDI_DEFAULT = "None"
BIDI_LAST = 0x10FFFF


def read_unicode_file(path):
    """The ranges of a Unicode data file: [(start, end, field)], in hex."""
    pairs = []
    with open(path, encoding="utf-8") as source:
        for line in source:
            data = line.split("#", 1)[0].strip()
            if not data:
                continue
            span, value = [part.strip() for part in data.split(";", 1)]
            if ".." in span:
                start, end = span.split("..")
            else:
                start = end = span
            pairs.append((int(start, 16), int(end, 16), value))
    return pairs


def read_dump(path):
    """What bididump.c printed: its 'start end CLASS' lines in hex, and its
    bracket ones, 'B start end value', as (classes, brackets) with the
    brackets' values as numbers. The lines it printed of its sizes and
    constants are left out."""
    classes = []
    brackets = []
    with open(path, encoding="utf-8") as source:
        for line in source:
            if " = " in line:
                continue
            parts = line.split()
            if len(parts) == 3:
                classes.append((int(parts[0], 16), int(parts[1], 16), parts[2]))
            elif len(parts) == 4 and parts[0] == "B":
                brackets.append((int(parts[1], 16), int(parts[2], 16), int(parts[3], 16)))
    return classes, brackets


def runs(pairs, classes, default, last):
    """[(start, class index)]: where every run of one class starts, from 0
    to last. A class is the index of the first of its names."""
    index_of = {}
    for _, name in classes:
        index_of.setdefault(name, len(index_of))
    by_class = {value: index_of[name] for value, name in classes}
    fallback = index_of[default]

    at_start = {}
    points = {0}
    for start, end, value in pairs:
        points.add(start)
        if value in by_class:
            at_start[start] = by_class[value]
        if end + 1 <= last:
            points.add(end + 1)

    result = []
    for point in sorted(points):
        value = at_start.get(point, fallback)
        if not result or result[-1][1] != value:
            result.append((point, value))
    return result


def value_runs(pairs, last):
    """[(start, value)]: the runs of a table whose values are numbers, zero
    where no range is."""
    at_start = {}
    points = {0}
    for start, end, value in pairs:
        at_start[start] = value
        points.add(start)
        points.add(end + 1)
    result = []
    for point in sorted(points):
        if point > last:
            continue
        value = at_start.get(point, 0)
        if not result or result[-1][1] != value:
            result.append((point, value))
    return result


def lookup(method, starts, doc, type_name):
    """The source of a binary search down a table's starts, which are named
    as <paramref name="starts"/> gives."""
    values = "BracketValues" if starts == "BracketStarts" else "Classes"
    return [
        "    /// <summary>" + doc + "</summary>",
        "    internal static %s %s(uint code)" % (type_name, method),
        "    {",
        "        uint[] starts = %s;" % starts,
        "        int low = 0, high = starts.Length - 1;",
        "        while (low < high)",
        "        {",
        "            int middle = (low + high + 1) >> 1;",
        "            if (starts[middle] <= code)",
        "            {",
        "                low = middle;",
        "            }",
        "            else",
        "            {",
        "                high = middle - 1;",
        "            }",
        "        }",
        "        return %s[low];" % values,
        "    }",
    ]


def emit(path, title, class_name, table_name, classes, entries, doc):
    names = []
    for _, name in classes:
        if name not in names:
            names.append(name)
    lines = []
    lines.append("// " + title)
    lines.append("// Generated by tools/gen/text_tables.py: do not edit.")
    lines.append("")
    lines.append("namespace Luno.Linux.Text;")
    lines.append("")
    lines.append("/// <summary>" + doc + "</summary>")
    lines.append("internal static class " + class_name)
    lines.append("{")
    for index, name in enumerate(names):
        lines.append("    public const byte %s = %d;" % (name, index))
    lines.append("}")
    lines.append("")
    lines.append("/// <summary>Where every run of code points of one class starts,")
    lines.append("/// and the class it has up to the next start.</summary>")
    lines.append("internal static class " + table_name)
    lines.append("{")
    lines.append("    /// <summary>The code point each run starts at, lowest first.</summary>")
    lines.append("    internal static readonly uint[] Starts =")
    lines.append("    [")
    for at in range(0, len(entries), 10):
        lines.append("        " + " ".join("0x%X," % start for start, _ in entries[at:at + 10]))
    lines.append("    ];")
    lines.append("")
    lines.append("    internal static readonly byte[] Classes =")
    lines.append("    [")
    for at in range(0, len(entries), 24):
        lines.append("        " + " ".join("%d," % value for _, value in entries[at:at + 24]))
    lines.append("    ];")
    lines.append("")
    lines.extend(lookup("ClassOf", "Starts", "The class of a code point: the one of the run it is in.", "byte"))
    return lines


def finish(path, lines):
    with open(path, "w", encoding="utf-8", newline="\n") as target:
        target.write("\n".join(lines) + "\n")


def main():
    line_break_path, bidi_path, out_dir = sys.argv[1:4]
    line_break = read_unicode_file(line_break_path)
    bidi, brackets = read_dump(bidi_path)

    entries = runs(line_break, LINE_BREAK_CLASSES, LINE_BREAK_DEFAULT, LINE_BREAK_LAST)
    lines = emit(
        out_dir + "/LineBreakTable.cs",
        "The line breaking classes of the Unicode Character Database's LineBreak.txt, as the\n"
        "// pair table of LineBreak reads them: with LB1 applied, AI, SA, SG and the unknown\n"
        "// being alphabetic, and CJ ideographic.",
        "LineBreakClass", "LineBreakTable", LINE_BREAK_CLASSES, entries,
        "Line breaking classes, as the table of LineBreakTable names them.")
    lines.append("}")
    finish(out_dir + "/LineBreakTable.cs", lines)
    print("LineBreakTable.cs:", len(entries), "runs")

    entries = runs(bidi, BIDI_CLASSES, BIDI_DEFAULT, BIDI_LAST)
    lines = emit(
        out_dir + "/BidiTable.cs",
        "The bidirectional classes FriBidi gives the characters that are strong, or that\n"
        "// separate and terminate numbers: those the implicit rules of the bidirectional\n"
        "// algorithm read. Every other character is None here, and Bidi looks at what .NET\n"
        "// says of it. The brackets are FriBidi's too: what each is the pair of, as the\n"
        "// code point of the pair's canonical opening bracket, with the highest bit set\n"
        "// where it opens.",
        "BidiClass", "BidiTable", BIDI_CLASSES, entries,
        "Bidirectional classes, as the table of BidiTable names them.")
    bracket_entries = value_runs(brackets, BIDI_LAST)
    lines.append("")
    lines.append("    /// <summary>The code point each run of brackets of one value starts at, lowest first.</summary>")
    lines.append("    internal static readonly uint[] BracketStarts =")
    lines.append("    [")
    for at in range(0, len(bracket_entries), 10):
        lines.append("        " + " ".join("0x%X," % start for start, _ in bracket_entries[at:at + 10]))
    lines.append("    ];")
    lines.append("")
    lines.append("    internal static readonly uint[] BracketValues =")
    lines.append("    [")
    for at in range(0, len(bracket_entries), 8):
        lines.append("        " + " ".join("0x%08X," % value for _, value in bracket_entries[at:at + 8]))
    lines.append("    ];")
    lines.append("")
    lines.extend(lookup("BracketOf", "BracketStarts", "What the bracket a code point is is the pair of: zero where it is no bracket.", "uint"))
    lines.append("}")
    finish(out_dir + "/BidiTable.cs", lines)
    print("BidiTable.cs:", len(entries), "runs,", len(bracket_entries), "of brackets")


if __name__ == "__main__":
    main()
