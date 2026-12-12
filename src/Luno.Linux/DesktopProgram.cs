// The programs of the desktop that stand in for what X11 has no protocol of
// its own: a file dialog (zenity, kdialog), a notification (notify-send), and
// the desktop's settings (gsettings). Each is asked for where it is installed,
// and a desktop without it does without.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Luno.Linux;

internal static class DesktopProgram
{
    /// <summary>Finds a program of the desktop by its name, as the shell finds
    /// it: the first of the names that is in the path, or null for none.</summary>
    internal static string? Find(params string[] names)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }
        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string name in names)
            {
                string candidate = Path.Join(directory, name);
                try
                {
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A directory the user cannot look into is as good as absent.
                }
            }
        }
        return null;
    }

    /// <summary>Runs a program and returns what it wrote to its output, or
    /// null when it fails or does not answer in time.</summary>
    internal static string? Run(string program, string[] arguments, int timeoutMs = 20_000)
    {
        try
        {
            var start = new ProcessStartInfo(program)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            using Process? process = Process.Start(start);
            if (process is null)
            {
                return null;
            }
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            // What the program complains of is read too, so that it never waits for a reader.
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                process.Kill();
                return null;
            }
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
