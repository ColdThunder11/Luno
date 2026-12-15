using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Luno.Core;

/// <summary>
/// Loads the system's own libraries from the system directory, never from
/// the application directory or the search path.
/// </summary>
public static class SystemDlls
{
    private static readonly object Gate = new();
    private static readonly HashSet<Assembly> Pinned = [];

    /// <summary>Makes every library the assembly imports by name load from the
    /// system directory, whatever directory the app runs from. Idempotent per assembly.</summary>
    public static void Pin(Assembly assembly)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        bool added;
        lock (Gate)
        {
            added = Pinned.Add(assembly);
        }
        if (added)
        {
            NativeLibrary.SetDllImportResolver(assembly, static (name, _, _) =>
                NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, name)));
        }
    }
}
