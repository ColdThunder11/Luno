// Native Windows Open/Save file dialogs via comdlg32.dll (zero third-party dependencies).

using System;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal sealed unsafe class Win32FileDialogs : IFileDialogs
{
    public string? OpenFile(IWindow? owner = null, string title = "Open", string filter = "All Files (*.*)|*.*")
    {
        return RunDialog(
            owner,
            title,
            defaultFileName: string.Empty,
            filter,
            Ofn.Explorer | Ofn.NoChangeDir | Ofn.PathMustExist | Ofn.FileMustExist,
            save: false);
    }

    public string? SaveFile(IWindow? owner = null, string title = "Save", string defaultFileName = "", string filter = "All Files (*.*)|*.*")
    {
        return RunDialog(
            owner,
            title,
            defaultFileName,
            filter,
            Ofn.Explorer | Ofn.NoChangeDir | Ofn.OverwritePrompt,
            save: true);
    }

    internal static string BuildFilterBuffer(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return "All Files (*.*)\0*.*\0\0";
        }
        string replaced = filter.Replace('|', '\0');
        return replaced.EndsWith("\0\0", StringComparison.Ordinal)
            ? replaced
            : replaced.EndsWith('\0') ? replaced + '\0' : replaced + "\0\0";
    }

    private static string? RunDialog(IWindow? owner, string title, string defaultFileName, string filter, uint flags, bool save)
    {
        char[] fileBuf = new char[32768];
        if (!string.IsNullOrEmpty(defaultFileName))
        {
            int copy = Math.Min(defaultFileName.Length, fileBuf.Length - 1);
            defaultFileName.AsSpan(0, copy).CopyTo(fileBuf);
        }

        string winFilter = BuildFilterBuffer(filter);
        fixed (char* pFile = fileBuf)
        fixed (char* pFilter = winFilter)
        fixed (char* pTitle = title)
        {
            var ofn = new OPENFILENAMEW
            {
                StructSize = (uint)sizeof(OPENFILENAMEW),
                HwndOwner = owner?.Handle ?? 0,
                Filter = pFilter,
                FilterIndex = 1,
                File = pFile,
                MaxFile = (uint)fileBuf.Length,
                Title = pTitle,
                Flags = flags,
            };

            int ok = save ? Win32.GetSaveFileNameW(&ofn) : Win32.GetOpenFileNameW(&ofn);
            if (ok == 0)
            {
                return null;
            }
            int end = Array.IndexOf(fileBuf, '\0');
            return end < 0 ? new string(fileBuf) : new string(fileBuf, 0, end);
        }
    }
}
