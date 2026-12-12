// FriBidi (libfribidi) is called through source-generated imports where the
// system has it: it resolves the embedding levels of a paragraph, which say
// where its right-to-left runs stand and which way they read. Its values are
// all of C's own types, four bytes wide except the levels; the layout tests
// of Luno.Linux.Tests check the sizes and the constants against
// tools/verify/textlayout.c. Without the library, the text engine resolves
// the levels itself.

using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

/// <summary>The direction a paragraph is laid out in, as it is asked of
/// FriBidi: one of its paragraph types.</summary>
internal static class Fribidi
{
    public const uint LeftToRight = 272;   // FRIBIDI_PAR_LTR
    public const uint RightToLeft = 273;   // FRIBIDI_PAR_RTL
}

internal static unsafe partial class FriBidi
{
    [LibraryImport("libfribidi.so.0")]
    private static partial uint fribidi_get_type(uint character);

    private static readonly bool _present = Probe();

    private static bool Probe()
    {
        try
        {
            return fribidi_get_type('a') != 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Whether the system has FriBidi: false where its library is
    /// not to be loaded.</summary>
    internal static bool Present => _present;

    /// <summary>The bidirectional class of each of <paramref name="count"/>
    /// characters, as FriBidi's own numbers: four bytes each.</summary>
    [LibraryImport("libfribidi.so.0")]
    private static partial void fribidi_get_bidi_types(uint* characters, int count, uint* types);

    /// <summary>The bracket each character is, for the algorithm's rule on
    /// paired brackets: four bytes each, zero where it is none.</summary>
    [LibraryImport("libfribidi.so.0")]
    private static partial void fribidi_get_bracket_types(uint* characters, int count, uint* types, uint* brackets);

    /// <summary>Resolves the embedding level of each character: one byte
    /// each. <paramref name="direction"/> is the paragraph's direction as
    /// asked, and as resolved. Returns zero where it failed.</summary>
    [LibraryImport("libfribidi.so.0")]
    private static partial byte fribidi_get_par_embedding_levels_ex(uint* types, uint* brackets, int count, uint* direction, byte* levels);

    /// <summary>The embedding level of each of the characters, with the
    /// paragraph laid out in <paramref name="direction"/>: null where
    /// FriBidi does not answer. The arrays are as long as the text, in its
    /// UTF-32 characters.</summary>
    internal static bool Levels(uint* characters, int count, uint direction, byte[] levels)
    {
        var types = new uint[count];
        var brackets = new uint[count];
        fixed (uint* t = types)
        fixed (uint* b = brackets)
        fixed (byte* l = levels)
        {
            fribidi_get_bidi_types(characters, count, t);
            fribidi_get_bracket_types(characters, count, t, b);
            return fribidi_get_par_embedding_levels_ex(t, b, count, &direction, l) != 0;
        }
    }
}
