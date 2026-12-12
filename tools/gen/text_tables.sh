#!/bin/bash
# Regenerates the text engine's character tables, src/Luno.Linux/Text/LineBreakTable.cs
# and BidiTable.cs, from the Unicode Character Database's line breaking classes and
# from what FriBidi says of the characters' bidirectional classes.
#
#   bash tools/gen/text_tables.sh        inside WSL or Linux
#
# The line breaking classes are fetched from unicode.org (read as data only) into
# ~/.cache/luno-ucd. FriBidi's are asked of the machine's libfribidi with its headers,
# which tools/verify/headers.sh fetches into $LUNO_TEXT_HEADERS. What is generated
# is committed: only a new Unicode version or a new FriBidi needs this run again.
set -u
root=$(cd "$(dirname "$0")/../.." && pwd) || exit 1
work=$(mktemp -d) || exit 1
data="$HOME/.cache/luno-ucd"
mkdir -p "$data" || exit 1
cd "$data" || exit 1
if [ ! -f LineBreak.txt.ok ]; then
    curl -fsSL --max-time 120 -o LineBreak.txt.part https://www.unicode.org/Public/13.0.0/ucd/LineBreak.txt || { echo "cannot fetch LineBreak.txt" >&2; exit 1; }
    mv LineBreak.txt.part LineBreak.txt && touch LineBreak.txt.ok
fi
headers="${LUNO_TEXT_HEADERS:-$HOME/.cache/luno-headers/src}"
fribidi=$(ls -d "$headers"/fribidi-*/lib 2>/dev/null | head -1)
if [ -z "$fribidi" ]; then
    fribidi=/usr/include/fribidi
fi
if [ ! -f "$fribidi/fribidi.h" ]; then
    echo "FriBidi's headers are not found: tools/verify/headers.sh fetches them" >&2
    exit 1
fi
cc -DDONT_HAVE_FRIBIDI_CONFIG_H -o "$work/bididump" "$root/tools/gen/bididump.c" -I"$fribidi" "$(ls /usr/lib/*/libfribidi.so.0 /usr/lib/libfribidi.so.0 2>/dev/null | head -1)" || exit 1
"$work/bididump" > "$work/bidi.txt" || exit 1
grep " = " "$work/bidi.txt" | sed 's/^/  /'
python3 "$root/tools/gen/text_tables.py" "$data/LineBreak.txt" "$work/bidi.txt" "$root/src/Luno.Linux/Text" || exit 1
rm -rf "$work"
