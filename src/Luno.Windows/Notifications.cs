// Native Windows Action Center notifications via Shell_NotifyIconW (NIF_INFO).
// Works out-of-the-box for both unpackaged standalone .exe and packaged apps,
// with click detection (NIN_BALLOONUSERCLICK) and automatic temporary icon reclamation.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal sealed unsafe class Win32NotificationCenter(WindowsBackend backend, Func<nint> getAppHwnd, Func<string> getAppName)
    : INotificationCenter, IDisposable
{
    private const uint BaseNotifyIconId = 0x0001_0000;
    private static readonly TimeSpan ReclaimAfter = TimeSpan.FromMinutes(6);

    private readonly Dictionary<string, uint> _idToIcon = [];
    private readonly Dictionary<uint, (string Id, DateTime ShownAt)> _iconToEntry = [];
    private uint _nextIconId = BaseNotifyIconId;
    private bool _disposed;

    public bool IsSupported => OperatingSystem.IsWindows();

    public event Action<string>? Clicked;

    public bool Show(Notification notification)
    {
        if (_disposed || !IsSupported) return false;
        nint hwnd = getAppHwnd();
        if (hwnd == 0) return false;

        string id = string.IsNullOrEmpty(notification.Id) ? Guid.NewGuid().ToString("N") : notification.Id;

        bool existing = _idToIcon.TryGetValue(id, out uint iconId);
        if (!existing)
        {
            iconId = _nextIconId++;
        }

        NOTIFYICONDATAW nid = new()
        {
            Size = (uint)sizeof(NOTIFYICONDATAW),
            Hwnd = hwnd,
            Id = iconId,
            Flags = Nif.Message | Nif.Icon | Nif.Tip | Nif.Info | Nif.ShowTip,
            CallbackMessage = Msg.AppNotify,
            Icon = Win32.LoadIconW(0, Resource.IconApplication),
            InfoFlags = MapInfoFlags(notification.Icon, notification.Silent),
        };

        string appName = getAppName();
        CopyFixed(string.IsNullOrEmpty(appName) ? "Luno" : appName, nid.Tip, 128);
        CopyFixed(notification.Title, nid.InfoTitle, 64);
        CopyFixed(notification.Body, nid.Info, 256);

        int ok = Win32.Shell_NotifyIconW(existing ? Nim.Modify : Nim.Add, &nid);
        if (ok == 0)
        {
            if (existing) RemoveIcon(iconId);
            return false;
        }

        DateTime shownAt = DateTime.UtcNow;
        _idToIcon[id] = iconId;
        _iconToEntry[iconId] = (id, shownAt);

        // Reclaim temporary icon if the toast parks in Action Center without firing NIN_BALLOONTIMEOUT.
        _ = Task.Delay(ReclaimAfter).ContinueWith(_ =>
        {
            if (!_disposed) backend.Post(() => ReclaimExpired(iconId, shownAt));
        }, TaskScheduler.Default);

        return true;
    }

    public void Remove(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        if (_idToIcon.TryGetValue(id, out uint iconId))
        {
            RemoveIcon(iconId);
        }
    }

    public void RemoveAll()
    {
        if (_iconToEntry.Count == 0) return;
        uint[] ids = [.. _iconToEntry.Keys];
        foreach (uint iconId in ids)
        {
            RemoveIcon(iconId);
        }
    }

    internal void HandleCallback(nuint wParam, nint lParam)
    {
        uint iconId = (uint)wParam;
        uint msg = (uint)(lParam & 0xFFFF);
        if (!_iconToEntry.TryGetValue(iconId, out var entry)) return;

        if (msg == Nin.BalloonUserClick)
        {
            RemoveIcon(iconId);
            Clicked?.Invoke(entry.Id);
        }
        else if (msg == Nin.BalloonTimeout)
        {
            RemoveIcon(iconId);
        }
    }

    internal static uint MapInfoFlags(NotificationIcon icon, bool silent)
    {
        uint flags = icon switch
        {
            NotificationIcon.Info => Niif.Info,
            NotificationIcon.Warning => Niif.Warning,
            NotificationIcon.Error => Niif.Error,
            _ => Niif.None,
        };
        if (silent) flags |= Niif.NoSound;
        return flags;
    }

    private void ReclaimExpired(uint iconId, DateTime expectedShownAt)
    {
        if (_iconToEntry.TryGetValue(iconId, out var entry) && entry.ShownAt == expectedShownAt)
        {
            RemoveIcon(iconId);
        }
    }

    private void RemoveIcon(uint iconId)
    {
        if (_iconToEntry.Remove(iconId, out var entry))
        {
            if (_idToIcon.TryGetValue(entry.Id, out uint mapped) && mapped == iconId)
            {
                _idToIcon.Remove(entry.Id);
            }
        }
        nint hwnd = getAppHwnd();
        if (hwnd != 0)
        {
            NOTIFYICONDATAW nid = new()
            {
                Size = (uint)sizeof(NOTIFYICONDATAW),
                Hwnd = hwnd,
                Id = iconId,
            };
            Win32.Shell_NotifyIconW(Nim.Delete, &nid);
        }
    }

    private static void CopyFixed(string? src, char* dst, int capacity)
    {
        if (capacity <= 0) return;
        if (string.IsNullOrEmpty(src))
        {
            dst[0] = '\0';
            return;
        }
        int len = Math.Min(src.Length, capacity - 1);
        for (int i = 0; i < len; i++) dst[i] = src[i];
        dst[len] = '\0';
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RemoveAll();
    }
}
