// What a C compiler makes of the headers of the libraries Luno.Linux calls.
// tools/verify has a probe for each library, which prints the sizes, the
// offsets and the constants the interop declares. On Linux the tests compile
// and run a probe where they find the library's headers, and take each value
// from it; elsewhere they take the values the probes gave x86-64 Linux.
// Every field a structure declares is in its table: one that is not would
// not be checked at all.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Luno.Linux.Interop;
using Luno.Testing;

namespace Luno.Linux.Tests;

internal static class CLayout
{
    /// <summary>A structure's size, or one of its fields, and where the
    /// headers have it on 64-bit Unix. <see cref="C"/> is what the probe
    /// prints it as; a size has no field.</summary>
    internal readonly record struct Member(string C, Type Structure, string Field, nint At);

    /// <summary>A constant of the headers, and where the interop has it.</summary>
    internal readonly record struct Constant(string C, nint At, nint Actual);

    /// <summary>A name the headers give a value, as Fontconfig does its
    /// properties, and what the interop has for it.</summary>
    internal readonly record struct Name(string C, string Recorded, string Actual);

    /// <summary>Checks the layout the interop declares: against the values
    /// recorded, and against the headers' where they are found.</summary>
    internal static void Check(string library, string what, Member[] members, Constant[] constants, Name[] names, string probe, Func<string[]?> includes)
    {
        Test.Run($"{library} structures and constants have the layout recorded from their headers on x86-64 Unix", () =>
        {
            if (IntPtr.Size != 8)
            {
                Assert.Fail("the layouts are those of 64-bit Unix");
            }

            // A field that is in no line of the table is never looked at.
            var checkedFields = new HashSet<(Type, string)>();
            foreach (Member member in members)
            {
                checkedFields.Add((member.Structure, member.Field));
            }
            foreach (Member member in members)
            {
                if (member.Field.Length != 0)
                {
                    continue;
                }
                foreach (FieldInfo field in member.Structure.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    Assert.True(checkedFields.Contains((member.Structure, field.Name)),
                        $"{member.Structure.Name}.{field.Name} is in no line of the table ");
                }
            }

            foreach (Member member in members)
            {
                Assert.Equal(member.At, Actual(member), $"{member.C} ");
            }
            foreach ((string c, nint at, nint actual) in constants)
            {
                Assert.Equal(at, actual, $"{c} ");
            }
            foreach ((string c, string recorded, string actual) in names)
            {
                Assert.Equal(recorded, actual, $"{c} ");
            }
        });

        if (!OperatingSystem.IsLinux())
        {
            return;
        }
        Test.Run($"[linux] {library}'s headers on this machine give the structures and constants the layout the interop reads them with", () =>
        {
            string[]? directories = includes();
            if (directories == null)
            {
                Console.WriteLine($"  skipped: the headers of {library} are not found ({what})");
                return;
            }
            Dictionary<string, string>? fromC = Run(probe, directories);
            if (fromC == null)
            {
                Assert.Fail($"{probe} did not compile and run");
                return;
            }
            int compared = 0, total = members.Length + constants.Length + names.Length;
            foreach (Member member in members)
            {
                if (fromC.TryGetValue(member.C, out string? printed) && long.TryParse(printed, out long want))
                {
                    Assert.Equal((nint)want, Actual(member), $"{member.C} ");
                    if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
                    {
                        // What the table recorded is what a compiler gave.
                        Assert.Equal(member.At, (nint)want, $"{member.C}, recorded ");
                    }
                    compared++;
                }
            }
            foreach ((string c, nint at, nint actual) in constants)
            {
                if (fromC.TryGetValue(c, out string? printed) && long.TryParse(printed, out long want))
                {
                    Assert.Equal((nint)want, actual, $"{c} ");
                    Assert.Equal(at, (nint)want, $"{c}, recorded ");
                    compared++;
                }
            }
            foreach ((string c, string recorded, string actual) in names)
            {
                if (fromC.TryGetValue(c, out string? printed))
                {
                    Assert.Equal(printed, actual, $"{c} ");
                    Assert.Equal(recorded, printed, $"{c}, recorded ");
                    compared++;
                }
            }
            Console.WriteLine($"  {compared} of {total} values are {probe}'s");
            Assert.Greater(compared, total / 2, $"{probe} prints the values of ");
        });
    }

    /// <summary>Where the interop has a member: the size of its structure,
    /// or the offset of its field.</summary>
    private static nint Actual(Member member)
    {
        return member.Field.Length == 0 ? Marshal.SizeOf(member.Structure) : Marshal.OffsetOf(member.Structure, member.Field);
    }

    /// <summary>Compiles and runs a probe of tools/verify with the C
    /// compiler, with the headers of <paramref name="includes"/> to include,
    /// and returns what it printed, by name. Null where it does not.</summary>
    internal static Dictionary<string, string>? Run(string probe, string[] includes)
    {
        string? source = FindSource(probe);
        string? compiler = DesktopProgram.Find("cc", "gcc");
        if (source == null || compiler == null)
        {
            return null;
        }
        string program = Path.Join(Path.GetTempPath(), "luno-" + Path.GetFileNameWithoutExtension(probe) + "-" + Environment.ProcessId);
        var arguments = new List<string>();
        foreach (string directory in includes)
        {
            arguments.Add("-I");
            arguments.Add(directory);
        }
        arguments.Add(source);
        arguments.Add("-o");
        arguments.Add(program);
        try
        {
            if (Compile(compiler, [.. arguments]) is { } complaint)
            {
                Console.WriteLine($"  {probe} does not compile: {complaint}");
                return null;
            }
            if (DesktopProgram.Run(program, []) is not { } printed)
            {
                Console.WriteLine($"  {probe} does not run");
                return null;
            }
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in printed.Split('\n'))
            {
                int equals = line.IndexOf(" = ", StringComparison.Ordinal);
                if (equals > 0)
                {
                    values[line[..equals]] = line[(equals + 3)..].TrimEnd();
                }
            }
            return values;
        }
        finally
        {
            try
            {
                File.Delete(program);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Compiles a probe with the C compiler: the first of what it
    /// complained of, or null where it did not.</summary>
    private static string? Compile(string compiler, string[] arguments)
    {
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(compiler)
            {
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(start);
            if (process == null)
            {
                return "the C compiler does not start";
            }
            string complaint = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? null : string.Join("\n      ", complaint.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(4));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "the C compiler does not start";
        }
    }

    /// <summary>The directories the headers of FreeType, HarfBuzz and
    /// Fontconfig are in: null where they are not found. A distribution's
    /// development packages have them under /usr/include; otherwise they are
    /// what tools/verify/headers.sh fetched, in $LUNO_TEXT_HEADERS.</summary>
    internal static string[]? TextIncludes()
    {
        string[] development = ["/usr/include/freetype2", "/usr/include/harfbuzz", "/usr/include"];
        if (File.Exists("/usr/include/freetype2/ft2build.h") && File.Exists("/usr/include/harfbuzz/hb.h")
            && File.Exists("/usr/include/fontconfig/fontconfig.h"))
        {
            return development;
        }
        string root = Environment.GetEnvironmentVariable("LUNO_TEXT_HEADERS")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "luno-headers", "src");
        if (!Directory.Exists(root))
        {
            return null;
        }
        // The sources include their headers as FreeType does <freetype/...>
        // from its include directory, and as Fontconfig does
        // <fontconfig/...> from its root; HarfBuzz's are all in its src.
        string? freetype = Find(root, "freetype-*", Path.Join("include", "ft2build.h")) is { } ft ? Path.Join(ft, "include") : null;
        string? harfbuzz = Find(root, "harfbuzz-*", Path.Join("src", "hb.h")) is { } hb ? Path.Join(hb, "src") : null;
        string? fontconfig = Find(root, "fontconfig-*", Path.Join("fontconfig", "fontconfig.h"));
        return freetype == null || harfbuzz == null || fontconfig == null ? null : [freetype, harfbuzz, fontconfig];
    }

    /// <summary>The directory a source tree of a library was unpacked into.</summary>
    private static string? Find(string root, string tree, string marker)
    {
        try
        {
            foreach (string directory in Directory.GetDirectories(root, tree))
            {
                if (File.Exists(Path.Join(directory, marker)))
                {
                    return directory;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    /// <summary>Finds a probe: above the tests, in the checkout they were built in.</summary>
    private static string? FindSource(string probe)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            string candidate = Path.Join(directory.FullName, "tools", "verify", probe);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }
}
