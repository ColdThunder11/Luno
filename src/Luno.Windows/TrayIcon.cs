// Full-featured Windows notification area (system tray) icon via shell32.dll Shell_NotifyIconW:
//   - Custom 32-bit alpha HICON from RGBA8888 pixels
//   - Composited red badge indicator directly on the 32x32 tray icon
//   - Native Win32 right-click popup menu via CreatePopupMenu + TrackPopupMenuEx
//   - Left/right click events, show/hide Visible toggle, Tooltip/Title, and Explorer restart recovery

using System;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal sealed unsafe class Win32TrayIcon : ITrayIcon
{
    private readonly WindowsBackend _backend;
    private readonly nint _hwnd;
    private readonly uint _id;

    private bool _visible;
    private bool _added;
    private string _tooltip;
    private string _title = string.Empty;
    private string _badge = string.Empty;

    private byte[]? _iconPixels;
    private int _iconW;
    private int _iconH;
    private nint _ownedIcon;

    private TrayMenuItem[] _menu = [];
    private bool _disposed;

    public event Action? Clicked;
    public event Action? RightClicked;

    internal Win32TrayIcon(WindowsBackend backend, nint appHwnd, uint id, string tooltip, Action? onClick, Action? onRightClick)
    {
        _backend = backend;
        _hwnd = appHwnd;
        _id = id;
        _tooltip = tooltip ?? string.Empty;
        if (onClick is not null) Clicked += onClick;
        if (onRightClick is not null) RightClicked += onRightClick;

        Visible = true;
    }

    public bool Visible
    {
        get => _visible;
        set
        {
            if (_disposed || _visible == value) return;
            _visible = value;
            if (_visible)
            {
                AddToShell();
            }
            else if (_added)
            {
                NOTIFYICONDATAW nid = NewData();
                Win32.Shell_NotifyIconW(Nim.Delete, &nid);
                _added = false;
            }
        }
    }

    public string Tooltip
    {
        get => _tooltip;
        set
        {
            _tooltip = value ?? string.Empty;
            PushTip();
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            PushTip();
        }
    }

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height, bool templateOnMacOS = false)
    {
        _ = templateOnMacOS;
        if (_disposed) return;

        if (rgbaPixels.IsEmpty || width <= 0 || height <= 0 || rgbaPixels.Length < width * height * 4)
        {
            _iconPixels = null;
            _iconW = _iconH = 0;
        }
        else
        {
            _iconPixels = rgbaPixels[..(width * height * 4)].ToArray();
            _iconW = width;
            _iconH = height;
        }

        RebuildTrayIcon();
    }

    public void SetBadge(string? label)
    {
        if (_disposed) return;
        string normalized = string.IsNullOrWhiteSpace(label) ? string.Empty : label.Trim();
        if (normalized == _badge) return;
        _badge = normalized;
        RebuildTrayIcon();
        PushTip();
    }

    public void SetMenu(params TrayMenuItem[] items)
    {
        if (_disposed) return;
        _menu = items ?? [];
    }

    public void ShowBalloon(string title, string text)
    {
        if (_disposed) return;
        if (!_added) Visible = true;
        NOTIFYICONDATAW nid = NewData();
        nid.Flags = Nif.Info;
        CopyFixed(title, nid.InfoTitle, 64);
        CopyFixed(text, nid.Info, 256);
        Win32.Shell_NotifyIconW(Nim.Modify, &nid);
    }

    internal void ReapplyAfterExplorerRestart()
    {
        if (_disposed || !_visible) return;
        _added = false;
        AddToShell();
    }

    internal void HandleCallback(nint lParam)
    {
        if (_disposed) return;
        uint msg = (uint)(lParam & 0xFFFF);
        if (msg == Msg.LButtonUp || msg == Msg.LButtonDblClk)
        {
            Clicked?.Invoke();
        }
        else if (msg == Msg.RButtonUp || msg == Msg.ContextMenu)
        {
            RightClicked?.Invoke();
            if (_menu.Length > 0)
            {
                ShowNativePopupMenu();
            }
        }
    }

    private void AddToShell()
    {
        if (_disposed || _hwnd == 0) return;
        NOTIFYICONDATAW nid = NewData();
        nid.Flags = Nif.Message | Nif.Icon | Nif.Tip;
        nid.CallbackMessage = Msg.AppTray;
        nid.Icon = CurrentIconHandle();
        CopyFixed(EffectiveTooltip(), nid.Tip, 128);
        _added = Win32.Shell_NotifyIconW(Nim.Add, &nid) != 0;
    }

    private void PushTip()
    {
        if (_disposed || !_added) return;
        NOTIFYICONDATAW nid = NewData();
        nid.Flags = Nif.Tip;
        CopyFixed(EffectiveTooltip(), nid.Tip, 128);
        Win32.Shell_NotifyIconW(Nim.Modify, &nid);
    }

    private void RebuildTrayIcon()
    {
        nint next = 0;
        if (_iconPixels is not null && _iconW > 0 && _iconH > 0)
        {
            if (_badge.Length > 0)
            {
                byte[] composited = CompositeIconWithBadge(_iconPixels, _iconW, _iconH, _badge, size: 32);
                next = Win32AppIcon.CreateAlphaIconFromRgba(composited, 32, 32, targetSize: 32);
            }
            else
            {
                next = Win32AppIcon.CreateAlphaIconFromRgba(_iconPixels, _iconW, _iconH, targetSize: 32);
            }
        }
        else if (_badge.Length > 0)
        {
            byte[] badgeRgba = Win32AppIcon.RenderBadgeRgba(_badge, 32);
            next = Win32AppIcon.CreateAlphaIconFromRgba(badgeRgba, 32, 32, targetSize: 32);
        }

        nint prev = _ownedIcon;
        _ownedIcon = next;

        if (_added)
        {
            NOTIFYICONDATAW nid = NewData();
            nid.Flags = Nif.Icon;
            nid.Icon = CurrentIconHandle();
            Win32.Shell_NotifyIconW(Nim.Modify, &nid);
        }

        if (prev != 0) Win32.DestroyIcon(prev);
    }

    private nint CurrentIconHandle() =>
        _ownedIcon != 0 ? _ownedIcon : Win32.LoadIconW(0, Resource.IconApplication);

    private string EffectiveTooltip()
    {
        string baseTip = string.IsNullOrEmpty(_tooltip) ? _title : _tooltip;
        if (!string.IsNullOrEmpty(_title) && !string.IsNullOrEmpty(_tooltip) && !baseTip.Contains(_title, StringComparison.Ordinal))
        {
            baseTip = $"{_tooltip} · {_title}";
        }
        if (_badge.Length > 0)
        {
            baseTip = string.IsNullOrEmpty(baseTip) ? $"({_badge})" : $"{baseTip} ({_badge})";
        }
        return baseTip;
    }

    private void ShowNativePopupMenu()
    {
        if (_disposed) return;
        TrayMenuItem[] menu = _menu;
        nint hMenu = Win32.CreatePopupMenu();
        if (hMenu == 0) return;

        try
        {
            for (int i = 0; i < menu.Length; i++)
            {
                TrayMenuItem item = menu[i];
                if (item.IsSeparator)
                {
                    Win32.AppendMenuW(hMenu, Mf.Separator, 0, null);
                    continue;
                }

                uint flags = Mf.String;
                if (!item.Enabled) flags |= Mf.Grayed;
                if (item.Checked) flags |= Mf.Checked;

                fixed (char* text = item.Label)
                {
                    Win32.AppendMenuW(hMenu, flags, (nuint)(i + 1), text);
                }
            }

            POINT pt = default;
            Win32.GetCursorPos(&pt);

            // Standard Win32 pattern: bring owner window to foreground so clicking outside dismisses the menu.
            Win32.SetForegroundWindow(_hwnd);
            uint cmd = Win32.TrackPopupMenuEx(hMenu, Tpm.RightButton | Tpm.Nonotify | Tpm.ReturnCmd, pt.X, pt.Y, _hwnd, null);
            Win32.PostMessageW(_hwnd, Msg.Null, 0, 0);

            if (!_disposed && cmd >= 1 && cmd <= (uint)menu.Length)
            {
                menu[cmd - 1].OnClick?.Invoke();
            }
        }
        finally
        {
            Win32.DestroyMenu(hMenu);
        }
    }

    /// <summary>Composites a crisp red badge onto the top-right corner of a resized RGBA tray icon.</summary>
    internal static byte[] CompositeIconWithBadge(ReadOnlySpan<byte> srcRgba, int srcW, int srcH, string badgeLabel, int size = 32)
    {
        byte[] dst = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            float fy = (y + 0.5f) * srcH / size - 0.5f;
            int y0 = Math.Clamp((int)MathF.Floor(fy), 0, srcH - 1);
            int y1 = Math.Clamp(y0 + 1, 0, srcH - 1);
            float ty = Math.Clamp(fy - y0, 0f, 1f);
            for (int x = 0; x < size; x++)
            {
                float fx = (x + 0.5f) * srcW / size - 0.5f;
                int x0 = Math.Clamp((int)MathF.Floor(fx), 0, srcW - 1);
                int x1 = Math.Clamp(x0 + 1, 0, srcW - 1);
                float tx = Math.Clamp(fx - x0, 0f, 1f);

                int i00 = (y0 * srcW + x0) * 4;
                int i10 = (y0 * srcW + x1) * 4;
                int i01 = (y1 * srcW + x0) * 4;
                int i11 = (y1 * srcW + x1) * 4;
                int o = (y * size + x) * 4;
                for (int c = 0; c < 4; c++)
                {
                    float top = srcRgba[i00 + c] + (srcRgba[i10 + c] - srcRgba[i00 + c]) * tx;
                    float bot = srcRgba[i01 + c] + (srcRgba[i11 + c] - srcRgba[i01 + c]) * tx;
                    dst[o + c] = (byte)Math.Clamp((int)MathF.Round(top + (bot - top) * ty), 0, 255);
                }
            }
        }

        int badgeSize = Math.Max(14, (int)MathF.Round(size * 0.58f));
        byte[] badge = Win32AppIcon.RenderBadgeRgba(badgeLabel, badgeSize);
        int bx0 = size - badgeSize;
        int by0 = 0;

        for (int by = 0; by < badgeSize; by++)
        {
            int dy = by0 + by;
            if (dy < 0 || dy >= size) continue;
            for (int bx = 0; bx < badgeSize; bx++)
            {
                int dx = bx0 + bx;
                if (dx < 0 || dx >= size) continue;
                int so = (by * badgeSize + bx) * 4;
                float sa = badge[so + 3] / 255f;
                if (sa <= 0f) continue;

                int doff = (dy * size + dx) * 4;
                float da = dst[doff + 3] / 255f;
                float outA = sa + da * (1f - sa);
                if (outA > 0f)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        float premul = (badge[so + c] * sa) + (dst[doff + c] * da * (1f - sa));
                        dst[doff + c] = (byte)Math.Clamp((int)MathF.Round(premul / outA), 0, 255);
                    }
                    dst[doff + 3] = (byte)Math.Clamp((int)MathF.Round(outA * 255f), 0, 255);
                }
            }
        }

        return dst;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _visible = false;
        if (_added)
        {
            NOTIFYICONDATAW nid = NewData();
            Win32.Shell_NotifyIconW(Nim.Delete, &nid);
            _added = false;
        }
        if (_ownedIcon != 0)
        {
            Win32.DestroyIcon(_ownedIcon);
            _ownedIcon = 0;
        }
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
