// Hand-written Win32 CF_UNICODETEXT + CF_HDROP clipboard implementation (zero third-party libraries).

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

[StructLayout(LayoutKind.Sequential)]
internal struct DROPFILES
{
    public uint pFiles;
    public POINT pt;
    public int fNC;
    public int fWide;
}

internal sealed unsafe class Win32Clipboard(Func<nint> ownerHwnd) : IClipboard
{
    internal const uint CfHDrop = 15;
    private const uint GmemZeroInit = 0x0040;

    public string ReadText()
    {
        if (Win32.IsClipboardFormatAvailable(ImeConst.CfUnicodeText) == 0)
        {
            return string.Empty;
        }
        if (!TryOpen())
        {
            return string.Empty;
        }
        try
        {
            nint handle = Win32.GetClipboardData(ImeConst.CfUnicodeText);
            if (handle == 0)
            {
                return string.Empty;
            }
            char* ptr = (char*)Win32.GlobalLock(handle);
            if (ptr == null)
            {
                return string.Empty;
            }
            try
            {
                return new string(ptr);
            }
            finally
            {
                Win32.GlobalUnlock(handle);
            }
        }
        finally
        {
            Win32.CloseClipboard();
        }
    }

    public void WriteText(string text)
    {
        text ??= string.Empty;
        if (!TryOpen())
        {
            return;
        }
        try
        {
            Win32.EmptyClipboard();
            nuint bytes = (nuint)((text.Length + 1) * sizeof(char));
            nint hMem = Win32.GlobalAlloc(ImeConst.GmemMoveable, bytes);
            if (hMem == 0)
            {
                return;
            }
            char* dst = (char*)Win32.GlobalLock(hMem);
            if (dst == null)
            {
                Win32.GlobalFree(hMem);
                return;
            }
            text.AsSpan().CopyTo(new Span<char>(dst, text.Length));
            dst[text.Length] = '\0';
            Win32.GlobalUnlock(hMem);

            if (Win32.SetClipboardData(ImeConst.CfUnicodeText, hMem) == 0)
            {
                Win32.GlobalFree(hMem);
            }
        }
        finally
        {
            Win32.CloseClipboard();
        }
    }

    public string[] ReadFiles()
    {
        if (Win32.IsClipboardFormatAvailable(CfHDrop) == 0)
        {
            return [];
        }
        if (!TryOpen())
        {
            return [];
        }
        try
        {
            nint hDrop = Win32.GetClipboardData(CfHDrop);
            return hDrop == 0 ? [] : ReadDropFiles(hDrop);
        }
        finally
        {
            Win32.CloseClipboard();
        }
    }

    public bool WriteFiles(IReadOnlyList<string> paths)
    {
        nint hMem = BuildDropFilesGlobal(paths);
        if (hMem == 0)
        {
            return false;
        }
        if (!TryOpen())
        {
            Win32.GlobalFree(hMem);
            return false;
        }
        try
        {
            Win32.EmptyClipboard();
            if (Win32.SetClipboardData(CfHDrop, hMem) == 0)
            {
                Win32.GlobalFree(hMem);
                return false;
            }
            return true;
        }
        finally
        {
            Win32.CloseClipboard();
        }
    }

    /// <summary>Allocates a movable HGLOBAL containing a UTF-16 DROPFILES payload (caller owns it unless passed to clipboard/OLE).</summary>
    internal static nint BuildDropFilesGlobal(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0)
        {
            return 0;
        }
        var normalized = new List<string>(paths.Count);
        int totalChars = 1; // trailing double-NUL terminator
        for (int i = 0; i < paths.Count; i++)
        {
            string? raw = paths[i];
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string full = Path.GetFullPath(raw);
            normalized.Add(full);
            totalChars += full.Length + 1;
        }
        if (normalized.Count == 0)
        {
            return 0;
        }

        int headerSize = sizeof(DROPFILES);
        nuint totalBytes = (nuint)(headerSize + totalChars * sizeof(char));
        nint hMem = Win32.GlobalAlloc(ImeConst.GmemMoveable | GmemZeroInit, totalBytes);
        if (hMem == 0)
        {
            return 0;
        }
        byte* rawPtr = (byte*)Win32.GlobalLock(hMem);
        if (rawPtr == null)
        {
            Win32.GlobalFree(hMem);
            return 0;
        }
        try
        {
            DROPFILES* hdr = (DROPFILES*)rawPtr;
            hdr->pFiles = (uint)headerSize;
            hdr->pt = default;
            hdr->fNC = 0;
            hdr->fWide = 1;

            char* dst = (char*)(rawPtr + headerSize);
            int pos = 0;
            foreach (string p in normalized)
            {
                p.AsSpan().CopyTo(new Span<char>(dst + pos, p.Length));
                pos += p.Length;
                dst[pos++] = '\0';
            }
            dst[pos] = '\0';
            return hMem;
        }
        finally
        {
            Win32.GlobalUnlock(hMem);
        }
    }

    /// <summary>Reads file paths out of an HDROP handle without freeing it.</summary>
    internal static string[] ReadDropFiles(nint hDrop)
    {
        uint count = Win32.DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0);
        if (count == 0)
        {
            return [];
        }
        var result = new string[count];
        for (uint i = 0; i < count; i++)
        {
            uint len = Win32.DragQueryFileW(hDrop, i, null, 0);
            if (len == 0)
            {
                result[i] = string.Empty;
                continue;
            }
            char[] buf = new char[len + 1];
            fixed (char* p = buf)
            {
                uint written = Win32.DragQueryFileW(hDrop, i, p, len + 1);
                result[i] = new string(p, 0, (int)written);
            }
        }
        return result;
    }

    private bool TryOpen()
    {
        nint owner = ownerHwnd();
        for (int i = 0; i < 6; i++)
        {
            if (Win32.OpenClipboard(owner) != 0)
            {
                return true;
            }
            Thread.Sleep(5);
        }
        return false;
    }
}
