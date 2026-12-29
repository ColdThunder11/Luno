// Win32 is called through source-generated imports, without a binding library,
// and the system's own libraries load from the system directory
// (Luno.Core.SystemDlls).

using System;
using System.Runtime.InteropServices;
using Luno.Core;

namespace Luno.Windows.Interop;

internal static unsafe partial class Win32
{
    static Win32()
    {
        SystemDlls.Pin(typeof(Win32).Assembly);
        Instance = GetModuleHandleW(null);
    }

    /// <summary>The executable's module, which the windows belong to.</summary>
    public static readonly nint Instance;

    [LibraryImport("kernel32.dll")]
    private static partial nint GetModuleHandleW(char* name);

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    internal static partial int SetProcessDpiAwarenessContext(nint value);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    internal static partial int AdjustWindowRectExForDpi(RECT* rect, uint style, int menu, uint exStyle, uint dpi);

    [LibraryImport("user32.dll")]
    internal static partial ushort RegisterClassExW(WNDCLASSEXW* wc);

    [LibraryImport("user32.dll")]
    private static partial nint CreateWindowExW(uint exStyle, char* className, char* title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, void* param);

    [LibraryImport("user32.dll")]
    internal static partial nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);

    [LibraryImport("user32.dll")]
    private static partial int TranslateMessage(in MSG msg);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(in MSG msg);

    [LibraryImport("user32.dll")]
    internal static partial int PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    internal static partial void PostQuitMessage(int code);

    [LibraryImport("user32.dll")]
    internal static partial int ShowWindow(nint hwnd, int command);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int IsIconic(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int IsZoomed(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int GetWindowRect(nint hwnd, RECT* rect);

    [LibraryImport("user32.dll")]
    internal static partial int GetClientRect(nint hwnd, RECT* rect);

    [LibraryImport("user32.dll")]
    internal static partial int ClientToScreen(nint hwnd, POINT* point);

    [LibraryImport("user32.dll")]
    internal static partial int SetWindowTextW(nint hwnd, char* text);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextW(nint hwnd, char* text, int max);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextLengthW(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetWindowLongPtrW(nint hwnd, int index);

    [LibraryImport("user32.dll")]
    internal static partial nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [LibraryImport("user32.dll")]
    internal static partial int SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int GetCursorPos(POINT* point);

    [LibraryImport("user32.dll")]
    internal static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll")]
    internal static partial int AppendMenuW(nint hMenu, uint uFlags, nuint uIDNewItem, char* lpNewItem);

    [LibraryImport("user32.dll")]
    internal static partial uint TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hwnd, void* lptpm);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyMenu(nint hMenu);

    [LibraryImport("user32.dll")]
    internal static partial int InvalidateRect(nint hwnd, RECT* rect, int erase);

    [LibraryImport("user32.dll")]
    internal static partial int RedrawWindow(nint hwnd, RECT* rect, nint region, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint BeginPaint(nint hwnd, PAINTSTRUCT* paint);

    [LibraryImport("user32.dll")]
    internal static partial int EndPaint(nint hwnd, PAINTSTRUCT* paint);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromPoint(POINT point, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int GetMonitorInfoW(nint monitor, MONITORINFO* info);

    [LibraryImport("user32.dll")]
    internal static partial nuint SetTimer(nint hwnd, nuint id, uint milliseconds, void* procedure);

    [LibraryImport("user32.dll")]
    internal static partial int KillTimer(nint hwnd, nuint id);

    [LibraryImport("user32.dll")]
    internal static partial nint GetDC(nint hwnd);

    /// <summary>A DC with the flags given: DCX_CACHE (0x2) gives one of the
    /// window's client area that does not leave out its child windows, as
    /// GetDC does for a window with WS_CLIPCHILDREN.</summary>
    [LibraryImport("user32.dll")]
    internal static partial nint GetDCEx(nint hwnd, nint region, uint flags);

    [LibraryImport("gdi32.dll")]
    internal static partial int ExcludeClipRect(nint dc, int left, int top, int right, int bottom);

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseDC(nint hwnd, nint dc);

    [LibraryImport("user32.dll")]
    internal static partial int FillRect(nint dc, RECT* rect, nint brush);

    [LibraryImport("user32.dll")]
    internal static partial nint SetFocus(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint SetCapture(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseCapture();

    [LibraryImport("user32.dll")]
    internal static partial int TrackMouseEvent(TRACKMOUSEEVENT* tme);

    [LibraryImport("user32.dll")]
    internal static partial short GetKeyState(int nVirtKey);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll")]
    internal static partial int ScreenToClient(nint hwnd, POINT* point);

    [LibraryImport("user32.dll")]
    internal static partial nint SetCursor(nint hCursor);

    [LibraryImport("user32.dll")]
    internal static partial uint MapVirtualKeyW(uint uCode, uint uMapType);

    [LibraryImport("user32.dll")]
    internal static partial int OpenClipboard(nint hWndNewOwner);

    [LibraryImport("user32.dll")]
    internal static partial int CloseClipboard();

    [LibraryImport("user32.dll")]
    internal static partial int EmptyClipboard();

    [LibraryImport("user32.dll")]
    internal static partial int IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll")]
    internal static partial nint GetClipboardData(uint uFormat);

    [LibraryImport("user32.dll")]
    internal static partial nint SetClipboardData(uint uFormat, nint hMem);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport("kernel32.dll")]
    internal static partial void* GlobalLock(nint hMem);

    [LibraryImport("kernel32.dll")]
    internal static partial int GlobalUnlock(nint hMem);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GlobalFree(nint hMem);

    [LibraryImport("imm32.dll")]
    internal static partial nint ImmGetContext(nint hwnd);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmReleaseContext(nint hwnd, nint himc);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmAssociateContextEx(nint hwnd, nint himc, uint flags);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmGetCompositionStringW(nint himc, uint index, void* buf, uint bufLen);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmSetCompositionWindow(nint himc, COMPOSITIONFORM* form);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmSetCandidateWindow(nint himc, CANDIDATEFORM* form);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmNotifyIME(nint himc, uint action, uint index, uint value);

    [LibraryImport("user32.dll")]
    internal static partial nint LoadCursorW(nint instance, nint name);

    [LibraryImport("user32.dll")]
    internal static partial nint LoadIconW(nint instance, nint name);

    [LibraryImport("user32.dll")]
    internal static partial nint CreateIconIndirect(ICONINFO* iconInfo);

    [LibraryImport("user32.dll")]
    internal static partial int DestroyIcon(nint hIcon);

    [LibraryImport("user32.dll")]
    internal static partial int FlashWindowEx(FLASHWINFO* pwfi);

    [LibraryImport("user32.dll")]
    internal static partial uint RegisterWindowMessageW(char* lpString);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateDIBSection(nint hdc, BITMAPINFOHEADER* pbmi, uint usage, void** ppvBits, nint hSection, uint offset);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateBitmap(int width, int height, uint planes, uint bitCount, void* bits);

    [LibraryImport("gdi32.dll")]
    internal static partial int SetDIBitsToDevice(nint dc, int x, int y, uint width, uint height, int sourceX, int sourceY, uint start, uint lines, void* bits, BITMAPINFOHEADER* info, uint usage);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteObject(nint handle);

    [LibraryImport("gdi32.dll")]
    internal static partial int GdiFlush();

    [LibraryImport("ole32.dll")]
    internal static partial int CoInitializeEx(void* reserved, uint coinit);

    [LibraryImport("ole32.dll")]
    internal static partial int OleInitialize(void* reserved);

    [LibraryImport("ole32.dll")]
    internal static partial int DoDragDrop(nint pDataObj, nint pDropSource, uint dwOKEffects, uint* pdwEffect);

    [LibraryImport("ole32.dll")]
    internal static partial void ReleaseStgMedium(void* pmedium);

    [LibraryImport("oleaut32.dll")]
    internal static partial nint SysAllocStringLen(char* strIn, uint ui);

    [LibraryImport("oleaut32.dll")]
    internal static partial void SysFreeString(nint bstr);

    [LibraryImport("oleaut32.dll")]
    internal static partial nint SafeArrayCreateVector(ushort vt, int lLbound, uint cElements);

    [LibraryImport("oleaut32.dll")]
    internal static partial int SafeArrayPutElement(nint psa, int* rgIndices, void* pv);

    [LibraryImport("uiautomationcore.dll")]
    internal static partial nint UiaReturnRawElementProvider(nint hwnd, nuint wParam, nint lParam, nint el);

    [LibraryImport("uiautomationcore.dll")]
    internal static partial int UiaHostProviderFromHwnd(nint hwnd, nint* ppProvider);

    [LibraryImport("uiautomationcore.dll")]
    internal static partial int UiaRaiseAutomationEvent(nint pProvider, int id);

    [LibraryImport("uiautomationcore.dll")]
    internal static partial int UiaRaiseStructureChangedEvent(nint pProvider, int structureChangeType, int* pRuntimeId, int cRuntimeIdLen);

    [LibraryImport("uiautomationcore.dll")]
    internal static partial int UiaClientsAreListening();

    [LibraryImport("advapi32.dll")]
    internal static partial int RegGetValueW(nint hkey, char* lpSubKey, char* lpValue, uint dwFlags, uint* pdwType, void* pvData, uint* pcbData);

    [LibraryImport("ole32.dll")]
    internal static partial int CoCreateInstance(Guid* rclsid, nint pUnkOuter, uint dwClsContext, Guid* riid, nint* ppv);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(nint hwnd, int attribute, void* value, int size);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmExtendFrameIntoClientArea(nint hwnd, MARGINS* margins);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmFlush();

    [LibraryImport("shcore.dll")]
    internal static partial int GetDpiForMonitor(nint monitor, int type, uint* dpiX, uint* dpiY);

    [LibraryImport("shell32.dll")]
    internal static partial void DragAcceptFiles(nint hwnd, int accept);

    [LibraryImport("shell32.dll")]
    internal static partial uint DragQueryFileW(nint hDrop, uint iFile, char* file, uint cch);

    [LibraryImport("shell32.dll")]
    internal static partial int DragQueryPoint(nint hDrop, out POINT point);

    [LibraryImport("shell32.dll")]
    internal static partial void DragFinish(nint hDrop);

    [LibraryImport("shell32.dll")]
    internal static partial int Shell_NotifyIconW(uint message, NOTIFYICONDATAW* data);

    [LibraryImport("comdlg32.dll")]
    internal static partial int GetOpenFileNameW(OPENFILENAMEW* ofn);

    [LibraryImport("comdlg32.dll")]
    internal static partial int GetSaveFileNameW(OPENFILENAMEW* ofn);

    [LibraryImport("user32.dll")]
    private static partial nint GetSystemMenu(nint hwnd, int revert);

    [LibraryImport("user32.dll")]
    internal static partial int EnableMenuItem(nint menu, uint item, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplaySettingsW(char* deviceName, uint modeNumber, DEVMODEW* mode);

    /// <summary>The monitor's work area and device name, for a monitor
    /// GetMonitorInfoW filled; false when it has none.</summary>
    internal static MONITORINFOEXW MonitorInfo(nint monitor)
    {
        MONITORINFOEXW info = new()
        {
            Size = (uint)sizeof(MONITORINFOEXW),
        };
        GetMonitorInfoW(monitor, (MONITORINFO*)&info);
        return info;
    }

    /// <summary>The refresh rate of the display mode a monitor is in, in Hz;
    /// 0 when it is not known.</summary>
    internal static uint RefreshRate(nint monitor)
    {
        MONITORINFOEXW info = MonitorInfo(monitor);
        DEVMODEW mode = new()
        {
            Size = (ushort)sizeof(DEVMODEW),
        };
        // A fixed buffer of a local is a pointer already.
        return EnumDisplaySettingsW((char*)info.Device, 0xFFFFFFFF, &mode) != 0 ? mode.DisplayFrequency : 0;
    }

    /// <summary>Enables or grays the close command of the window's menu.</summary>
    internal static void EnableClose(nint hwnd, bool enabled)
    {
        nint menu = GetSystemMenu(hwnd, 0);
        if (menu != 0)
        {
            EnableMenuItem(menu, 0xF060, enabled ? 0u : 0x3u); // SC_CLOSE, MF_BYCOMMAND, with MF_GRAYED | MF_DISABLED
        }
    }

    /// <summary>Creates a window of this process's instance, without a menu
    /// and with no creation parameter.</summary>
    internal static nint CreateWindow(uint exStyle, char* className, char* title, uint style, int x, int y, int width, int height, nint parent)
    {
        return CreateWindowExW(exStyle, className, title, style, x, y, width, height, parent, 0, Instance, null);
    }

    /// <summary>Posts a message without waiting for it to be handled.</summary>
    internal static void Post(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        PostMessageW(hwnd, message, wParam, lParam);
    }

    /// <summary>Takes the next message of the thread. It returns false when
    /// the loop ends, and fills message otherwise.</summary>
    internal static bool GetMessage(out MSG message)
    {
        return GetMessageW(out message, 0, 0, 0) > 0;
    }

    /// <summary>Translates the message's keystrokes, then hands it to its
    /// window's procedure.</summary>
    internal static void Dispatch(in MSG message)
    {
        TranslateMessage(in message);
        DispatchMessageW(in message);
    }

    /// <summary>The window's title.</summary>
    internal static string WindowText(nint hwnd)
    {
        int length = GetWindowTextLengthW(hwnd);
        if (length == 0)
        {
            return string.Empty;
        }
        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            return new string(p, 0, GetWindowTextW(hwnd, p, buffer.Length));
        }
    }

    /// <summary>The window's rectangle on the screen, in pixels.</summary>
    internal static RECT WindowRect(nint hwnd)
    {
        RECT r;
        GetWindowRect(hwnd, &r);
        return r;
    }

    /// <summary>The window's client area, in pixels: its right and bottom are
    /// its width and height.</summary>
    internal static RECT ClientRect(nint hwnd)
    {
        RECT r;
        GetClientRect(hwnd, &r);
        return r;
    }

    /// <summary>Sets the window's title; text holds no zero.</summary>
    internal static void SetWindowText(nint hwnd, string text)
    {
        fixed (char* p = text)
        {
            SetWindowTextW(hwnd, p);
        }
    }
}
