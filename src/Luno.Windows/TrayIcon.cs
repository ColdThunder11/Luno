// Windows notification area (system tray) icon via shell32.dll Shell_NotifyIconW.

using System;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal sealed unsafe class Win32TrayIcon : ITrayIcon
{
    private readonly WindowsBackend _backend;
    private readonly nint _hwnd;
    private readonly uint _id;
    private readonly Action? _onClick;
    private readonly Action? _onRightClick;
    private bool _disposed;

    internal Win32TrayIcon(WindowsBackend backend, nint appHwnd, uint id, string tooltip, Action? onClick, Action? onRightClick)
    {
        _backend = backend;
        _hwnd = appHwnd;
        _id = id;
        _onClick = onClick;
        _onRightClick = onRightClick;

        NOTIFYICONDATAW nid = NewData();
        nid.Flags = Nif.Message | Nif.Icon | Nif.Tip;
        nid.CallbackMessage = Msg.AppTray;
        nid.Icon = Win32.LoadIconW(0, Resource.IconApplication);
        CopyFixed(tooltip, nid.Tip, 128);
        Win32.Shell_NotifyIconW(Nim.Add, &nid);
    }

    public string Tooltip
    {
        set
        {
            if (_disposed) return;
            NOTIFYICONDATAW nid = NewData();
            nid.Flags = Nif.Tip;
            CopyFixed(value, nid.Tip, 128);
            Win32.Shell_NotifyIconW(Nim.Modify, &nid);
        }
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed) return;
        NOTIFYICONDATAW nid = NewData();
        nid.Flags = Nif.Info;
        CopyFixed(title, nid.InfoTitle, 64);
        CopyFixed(text, nid.Info, 256);
        Win32.Shell_NotifyIconW(Nim.Modify, &nid);
    }

    internal void HandleCallback(nint lParam)
    {
        if (_disposed) return;
        uint msg = (uint)(lParam & 0xFFFF);
        if (msg == Msg.LButtonUp)
        {
            _onClick?.Invoke();
        }
        else if (msg == Msg.RButtonUp)
        {
            _onRightClick?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NOTIFYICONDATAW nid = NewData();
        Win32.Shell_NotifyIconW(Nim.Delete, &nid);
        _backend.RemoveTrayIcon(_id);
    }

    private NOTIFYICONDATAW NewData() => new()
    {
        Size = (uint)sizeof(NOTIFYICONDATAW),
        Hwnd = _hwnd,
        Id = _id,
    };

    private static void CopyFixed(string? src, char* dst, int capacity)
    {
        if (capacity <= 0) return;
        if (string.IsNullOrEmpty(src))
        {
            dst[0] = '\0';
            return;
        }
        int len = Math.Min(src.Length, capacity - 1);
        for (int i = 0; i < len; i++)
        {
            dst[i] = src[i];
        }
        dst[len] = '\0';
    }
}
