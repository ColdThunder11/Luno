// Hand-written Win32 CF_UNICODETEXT clipboard implementation (zero third-party libraries).

using System;
using System.Threading;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal sealed unsafe class Win32Clipboard(Func<nint> ownerHwnd) : IClipboard
{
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
