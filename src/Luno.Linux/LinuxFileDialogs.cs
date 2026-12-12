// Native file dialogs through the desktop's own dialog programs: zenity (and
// its MATE and Qt ports), or kdialog on KDE. A desktop that has none has no
// dialog to show, and the calls return what a cancelled dialog does.

using System;
using System.Collections.Generic;
using System.Linq;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>A file dialog's filter, as the Windows comdlg32 string names it:
/// "PNG Images (*.png)|*.png|All Files (*.*)|*.*".</summary>
internal readonly record struct FileFilter(string Name, string[] Patterns)
{
    /// <summary>Splits the pipe-delimited pairs into their names and patterns.</summary>
    internal static FileFilter[] Parse(string filter)
    {
        var filters = new List<FileFilter>();
        if (string.IsNullOrWhiteSpace(filter))
        {
            return [new FileFilter("All Files", ["*"])];
        }
        string[] parts = filter.Split('|');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            string[] patterns = parts[i + 1]
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                // "*.*" is Windows' every file; on Linux every file has no dot to match.
                .Select(static pattern => pattern is "*.*" or "*" ? "*" : pattern)
                .ToArray();
            if (parts[i].Trim().Length > 0 && patterns.Length > 0)
            {
                filters.Add(new FileFilter(parts[i].Trim(), patterns));
            }
        }
        return filters.Count > 0 ? [.. filters] : [new FileFilter("All Files", ["*"])];
    }
}

/// <summary>Native open/save file dialogs, through the desktop's dialog programs.</summary>
internal sealed class LinuxFileDialogs : IFileDialogs
{
    private static readonly Lazy<string?> Program = new(() => DesktopProgram.Find("zenity", "qarma", "matedialog", "kdialog"));

    /// <summary>Whether the desktop has a dialog program: without one, a dialog
    /// cannot be shown, and the calls return what a cancelled one does.</summary>
    internal static bool IsSupported => Program.Value is not null;

    public string? OpenFile(IWindow? owner = null, string title = "Open", string filter = "All Files (*.*)|*.*")
    {
        string? program = Program.Value;
        if (program is null)
        {
            return null;
        }
        string[] arguments = program.EndsWith("kdialog", StringComparison.Ordinal)
            ? KdeArguments(save: false, string.Empty, filter, title)
            : ZenityArguments(save: false, string.Empty, filter, title);
        return FirstLine(DesktopProgram.Run(program, arguments));
    }

    public string? SaveFile(IWindow? owner = null, string title = "Save", string defaultFileName = "", string filter = "All Files (*.*)|*.*")
    {
        string? program = Program.Value;
        if (program is null)
        {
            return null;
        }
        string name = string.IsNullOrEmpty(defaultFileName) ? string.Empty : defaultFileName;
        string[] arguments = program.EndsWith("kdialog", StringComparison.Ordinal)
            ? KdeArguments(save: true, name, filter, title)
            : ZenityArguments(save: true, name, filter, title);
        return FirstLine(DesktopProgram.Run(program, arguments));
    }

    /// <summary>zenity's arguments: it writes the chosen file to its output.</summary>
    internal static string[] ZenityArguments(bool save, string defaultFileName, string filter, string title)
    {
        var arguments = new List<string> { "--file-selection", "--title", title };
        if (save)
        {
            arguments.Add("--save");
            arguments.Add("--confirm-overwrite");
            if (defaultFileName.Length > 0)
            {
                arguments.Add("--filename");
                arguments.Add(defaultFileName);
            }
        }
        foreach (FileFilter entry in FileFilter.Parse(filter))
        {
            // A filter is a name, a bar, and its patterns with spaces between.
            arguments.Add("--file-filter");
            arguments.Add(entry.Name + " | " + string.Join(' ', entry.Patterns));
        }
        return [.. arguments];
    }

    /// <summary>kdialog's arguments: it writes the chosen file to its output.</summary>
    internal static string[] KdeArguments(bool save, string defaultFileName, string filter, string title)
    {
        string patterns = string.Join(' ', FileFilter.Parse(filter).SelectMany(static entry => entry.Patterns).Distinct());
        return
        [
            "--title", title,
            save ? "--getsavefilename" : "--getopenfilename",
            save && defaultFileName.Length > 0 ? defaultFileName : ".",
            patterns,
        ];
    }

    /// <summary>The file a dialog program names: the first line of what it
    /// wrote, or null for none, as a cancelled dialog writes.</summary>
    internal static string? FirstLine(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }
        string first = output.Split('\n')[0].Trim();
        return first.Length > 0 ? first : null;
    }
}
