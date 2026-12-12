using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

internal static class NativeProbe
{
    internal static bool HasExports(string library, params string[] symbols) =>
        Failure(library, symbols) is null;

    internal static void Require(string library, params string[] symbols)
    {
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess || !BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException("Luno.X11 requires 64-bit little-endian Linux.");
        if (Failure(library, symbols) is { } error)
            throw new PlatformNotSupportedException(error);
    }

    private static string? Failure(string library, string[] symbols)
    {
        if (!NativeLibrary.TryLoad(library, out nint handle))
            return $"Luno.Linux could not load {library} or one of its dependencies.";
        try
        {
            foreach (string symbol in symbols)
                if (!NativeLibrary.TryGetExport(handle, symbol, out _))
                    return $"Luno.Linux requires {symbol} in {library}.";
            return null;
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }
}
