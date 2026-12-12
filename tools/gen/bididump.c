/* Prints the sizes, the constants and the character classes of FriBidi, as the
   installed library and its headers have them, for the text engine's tables.
   tools/gen/text_tables.sh compiles and runs it, with the headers that
   tools/verify/headers.sh fetched:

       cc -DDONT_HAVE_FRIBIDI_CONFIG_H -o /tmp/bididump bididump.c \
          -I<fribidi>/lib <libfribidi.so.0> */

#include <stdio.h>
#include <string.h>
#include <stddef.h>
#include <fribidi.h>

static const char *name_of(FriBidiCharType t)
{
    if (t == FRIBIDI_TYPE_LTR) return "L";
    if (t == FRIBIDI_TYPE_RTL) return "R";
    if (t == FRIBIDI_TYPE_AL) return "AL";
    if (t == FRIBIDI_TYPE_EN) return "EN";
    if (t == FRIBIDI_TYPE_AN) return "AN";
    if (t == FRIBIDI_TYPE_NSM) return "NSM";
    if (t == FRIBIDI_TYPE_ES) return "ES";
    if (t == FRIBIDI_TYPE_ET) return "ET";
    if (t == FRIBIDI_TYPE_CS) return "CS";
    if (t == FRIBIDI_TYPE_BN) return "BN";
    if (t == FRIBIDI_TYPE_BS) return "B";
    if (t == FRIBIDI_TYPE_SS) return "S";
    if (t == FRIBIDI_TYPE_WS) return "WS";
    if (t == FRIBIDI_TYPE_ON) return "ON";
    if (t == FRIBIDI_TYPE_LRE) return "LRE";
    if (t == FRIBIDI_TYPE_RLE) return "RLE";
    if (t == FRIBIDI_TYPE_LRO) return "LRO";
    if (t == FRIBIDI_TYPE_RLO) return "RLO";
    if (t == FRIBIDI_TYPE_PDF) return "PDF";
    if (t == FRIBIDI_TYPE_LRI) return "LRI";
    if (t == FRIBIDI_TYPE_RLI) return "RLI";
    if (t == FRIBIDI_TYPE_FSI) return "FSI";
    if (t == FRIBIDI_TYPE_PDI) return "PDI";
    return "?";
}

int main(void)
{
    printf("sizeof FriBidiChar = %d\n", (int)sizeof(FriBidiChar));
    printf("sizeof FriBidiStrIndex = %d\n", (int)sizeof(FriBidiStrIndex));
    printf("sizeof FriBidiCharType = %d\n", (int)sizeof(FriBidiCharType));
    printf("sizeof FriBidiParType = %d\n", (int)sizeof(FriBidiParType));
    printf("sizeof FriBidiLevel = %d\n", (int)sizeof(FriBidiLevel));
    printf("sizeof FriBidiFlags = %d\n", (int)sizeof(FriBidiFlags));
    printf("sizeof fribidi_boolean = %d\n", (int)sizeof(fribidi_boolean));
    printf("FRIBIDI_PAR_LTR = %d\n", (int)FRIBIDI_PAR_LTR);
    printf("FRIBIDI_PAR_RTL = %d\n", (int)FRIBIDI_PAR_RTL);
    printf("FRIBIDI_PAR_ON = %d\n", (int)FRIBIDI_PAR_ON);
    printf("FRIBIDI_PAR_WLTR = %d\n", (int)FRIBIDI_PAR_WLTR);
    printf("FRIBIDI_PAR_WRTL = %d\n", (int)FRIBIDI_PAR_WRTL);
    printf("FRIBIDI_FLAG_REORDER_NSM = %d\n", (int)FRIBIDI_FLAG_REORDER_NSM);
    printf("FRIBIDI_FLAGS_DEFAULT = %d\n", (int)FRIBIDI_FLAGS_DEFAULT);

    const char *prev = NULL;
    unsigned long start = 0;
    for (unsigned long cp = 0; cp < 0x30000; cp++)
    {
        if (cp >= 0xD800 && cp <= 0xDFFF)
            continue;
        const char *name = name_of(fribidi_get_type((FriBidiChar)cp));
        if (!prev)
        {
            prev = name;
            start = cp;
        }
        else if (strcmp(name, prev) != 0)
        {
            printf("%lX %lX %s\n", start, cp - 1, prev);
            prev = name;
            start = cp;
        }
    }
    printf("%lX %lX %s\n", start, 0x2FFFFUL, prev);

    /* The brackets: what each is the pair of, with its opening flag, as
       lines of their own: 'B <start> <end> <value>' in hex. */
    const uint32_t probes[] = {0x28, 0x29, 0x2329, 0x232A, 0x3008, 0x3009, 0x207E, 0x208E, 0x5B, 0xFF3B};
    for (size_t i = 0; i < sizeof(probes) / sizeof(probes[0]); i++)
        printf("bracket %04lX = %08lX\n", (unsigned long)probes[i], (unsigned long)fribidi_get_bracket((FriBidiChar)probes[i]));
    unsigned long bstart = 0;
    uint32_t bprev = 0;
    for (unsigned long cp = 0; cp < 0x30000; cp++)
    {
        if (cp >= 0xD800 && cp <= 0xDFFF)
            continue;
        uint32_t bracket = fribidi_get_bracket((FriBidiChar)cp);
        if (bracket == bprev)
        {
            if (bprev != 0)
                continue;
            bstart = cp;
            continue;
        }
        if (bprev != 0)
            printf("B %lX %lX %lX\n", bstart, cp - 1, (unsigned long)bprev);
        bprev = bracket;
        bstart = cp;
    }
    if (bprev != 0)
        printf("B %lX %lX %lX\n", bstart, 0x2FFFFUL, (unsigned long)bprev);
    return 0;
}
