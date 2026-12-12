// The script a character is written in, as the text engine cuts text into
// the runs it shapes one at a time: HarfBuzz says where the system has it,
// and what it says of the plane zero characters is kept.

using Luno.Linux.Interop;

namespace Luno.Linux.Text;

internal static class Scripts
{
    private static int[]? _ofPlaneZero;

    /// <summary>The script of a character, as HarfBuzz names it: zero is a
    /// character that reads with the script around it. Without HarfBuzz
    /// every character does, as nothing is shaped by script then.</summary>
    internal static int Of(uint code)
    {
        if (!HarfBuzz.Present)
        {
            return 0;
        }
        if (code >= 0x10000)
        {
            return Strong(HarfBuzz.ScriptOf(code));
        }
        int[] cache = _ofPlaneZero ??= new int[0x10000];
        int script = cache[code];
        if (script == 0)
        {
            cache[code] = script = Strong(HarfBuzz.ScriptOf(code));
        }
        return script;
    }

    private static int Strong(int script)
    {
        return script is HbScript.Common or HbScript.Inherited or HbScript.Unknown ? 0 : script;
    }
}
