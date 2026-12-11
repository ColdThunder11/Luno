// Native Windows Taskbar Icon controller (IAppIcon):
//   - SetIcon: creates 32-bit alpha HICON from RGBA8888 pixels and applies WM_SETICON (small & big) to all top-level windows
//   - SetBadge: renders a crisp red circular badge HICON and applies it via COM ITaskbarList3::SetOverlayIcon
//   - SetProgress: COM ITaskbarList3::SetProgressState & SetProgressValue
//   - RequestAttention / CancelAttention: FlashWindowEx

using System;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal sealed unsafe class Win32AppIcon(WindowsBackend backend) : IAppIcon, IDisposable
{
    private static readonly Guid ClsidTaskbarList = new("56FDF344-FD6D-11D0-958A-006097C9A090");
    private static readonly Guid IidITaskbarList3 = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");
    private const uint ClsctxInprocServer = 1;

    private nint _taskbarList;
    private bool _taskbarFailed;

    private nint _iconSmall;
    private nint _iconBig;
    private nint _badgeIcon;
    private string _badgeLabel = string.Empty;
    private AppIconProgressState _progressState = AppIconProgressState.None;
    private double _progressValue;
    private bool _disposed;

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height)
    {
        if (_disposed) return;

        nint nextSmall = 0;
        nint nextBig = 0;
        if (!rgbaPixels.IsEmpty && width > 0 && height > 0 && rgbaPixels.Length >= width * height * 4)
        {
            nextBig = CreateAlphaIconFromRgba(rgbaPixels, width, height, targetSize: 32);
            nextSmall = CreateAlphaIconFromRgba(rgbaPixels, width, height, targetSize: 16);
        }

        DestroyOwnedIcons();
        _iconBig = nextBig;
        _iconSmall = nextSmall;

        foreach (Window win in backend.Windows.Values)
        {
            ApplyWindowIcons(win.Hwnd);
        }
    }

    public void SetBadge(string? label)
    {
        if (_disposed) return;
        string normalized = string.IsNullOrWhiteSpace(label) ? string.Empty : label.Trim();
        if (normalized == _badgeLabel && (_badgeIcon != 0) == (normalized.Length > 0))
        {
            return;
        }

        _badgeLabel = normalized;
        if (_badgeIcon != 0)
        {
            Win32.DestroyIcon(_badgeIcon);
            _badgeIcon = 0;
        }
        if (normalized.Length > 0)
        {
            byte[] rgba = RenderBadgeRgba(normalized, 24);
            _badgeIcon = CreateAlphaIconFromRgba(rgba, 24, 24, targetSize: 24);
        }

        foreach (Window win in backend.Windows.Values)
        {
            ApplyTaskbarOverlay(win.Hwnd);
        }
    }

    public void SetProgress(AppIconProgressState state, double value = 0.0)
    {
        if (_disposed) return;
        _progressState = state;
        _progressValue = Math.Clamp(value, 0.0, 1.0);

        foreach (Window win in backend.Windows.Values)
        {
            ApplyTaskbarProgress(win.Hwnd);
        }
    }

    public void RequestAttention(AttentionKind kind = AttentionKind.Informational)
    {
        if (_disposed) return;
        uint flags = kind == AttentionKind.Critical
            ? Flashw.All | Flashw.Timer
            : Flashw.All | Flashw.TimerNoFg;
        uint count = kind == AttentionKind.Critical ? 0u : 5u;

        foreach (Window win in backend.Windows.Values)
        {
            FLASHWINFO info = new()
            {
                Size = (uint)sizeof(FLASHWINFO),
                Hwnd = win.Hwnd,
                Flags = flags,
                Count = count,
                Timeout = 0,
            };
            Win32.FlashWindowEx(&info);
        }
    }

    public void CancelAttention()
    {
        if (_disposed) return;
        foreach (Window win in backend.Windows.Values)
        {
            FLASHWINFO info = new()
            {
                Size = (uint)sizeof(FLASHWINFO),
                Hwnd = win.Hwnd,
                Flags = Flashw.Stop,
            };
            Win32.FlashWindowEx(&info);
        }
    }

    /// <summary>Applies all current icon, badge, and progress state to a newly created or taskbar-recreated window.</summary>
    internal void ApplyToWindow(nint hwnd)
    {
        if (_disposed || hwnd == 0) return;
        ApplyWindowIcons(hwnd);
        ApplyTaskbarProgress(hwnd);
        ApplyTaskbarOverlay(hwnd);
    }

    private void ApplyWindowIcons(nint hwnd)
    {
        nint big = _iconBig != 0 ? _iconBig : Win32.LoadIconW(0, Resource.IconApplication);
        nint small = _iconSmall != 0 ? _iconSmall : big;
        Win32.SendMessageW(hwnd, Msg.SetIcon, 1, big);   // ICON_BIG (taskbar)
        Win32.SendMessageW(hwnd, Msg.SetIcon, 0, small); // ICON_SMALL (titlebar)
    }

    private void ApplyTaskbarProgress(nint hwnd)
    {
        nint tl = EnsureTaskbarList();
        if (tl == 0) return;

        uint flags = _progressState switch
        {
            AppIconProgressState.Normal => Tbpf.Normal,
            AppIconProgressState.Indeterminate => Tbpf.Indeterminate,
            AppIconProgressState.Paused => Tbpf.Paused,
            AppIconProgressState.Error => Tbpf.Error,
            _ => Tbpf.NoProgress,
        };

        void** vtbl = *(void***)tl;
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)vtbl[10])(tl, hwnd, flags);
        if (flags != Tbpf.NoProgress && flags != Tbpf.Indeterminate)
        {
            const ulong total = 10_000;
            ulong done = (ulong)Math.Round(_progressValue * total);
            ((delegate* unmanaged[Stdcall]<nint, nint, ulong, ulong, int>)vtbl[9])(tl, hwnd, done, total);
        }
    }

    private void ApplyTaskbarOverlay(nint hwnd)
    {
        nint tl = EnsureTaskbarList();
        if (tl == 0) return;

        void** vtbl = *(void***)tl;
        fixed (char* desc = _badgeLabel)
        {
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, char*, int>)vtbl[18])(
                tl, hwnd, _badgeIcon, _badgeIcon != 0 ? desc : null);
        }
    }

    private nint EnsureTaskbarList()
    {
        if (_taskbarList != 0 || _taskbarFailed || !OperatingSystem.IsWindows())
        {
            return _taskbarList;
        }
        Guid clsid = ClsidTaskbarList;
        Guid iid = IidITaskbarList3;
        nint tl = 0;
        int hr = Win32.CoCreateInstance(&clsid, 0, ClsctxInprocServer, &iid, &tl);
        if (hr < 0 || tl == 0)
        {
            _taskbarFailed = true;
            return 0;
        }
        void** vtbl = *(void***)tl;
        int initHr = ((delegate* unmanaged[Stdcall]<nint, int>)vtbl[3])(tl); // HrInit
        if (initHr < 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2])(tl); // Release
            _taskbarFailed = true;
            return 0;
        }
        _taskbarList = tl;
        return tl;
    }

    internal static nint CreateAlphaIconFromRgba(ReadOnlySpan<byte> rgba, int srcW, int srcH, int targetSize)
    {
        if (rgba.Length < srcW * srcH * 4 || srcW <= 0 || srcH <= 0 || targetSize <= 0) return 0;

        var bmi = new BITMAPINFOHEADER
        {
            Size = (uint)sizeof(BITMAPINFOHEADER),
            Width = targetSize,
            Height = -targetSize, // top-down DIB
            Planes = 1,
            BitCount = 32,
            Compression = 0, // BI_RGB
        };

        void* bits = null;
        nint colorBmp = Win32.CreateDIBSection(0, &bmi, 0, &bits, 0, 0);
        if (colorBmp == 0 || bits == null) return 0;

        try
        {
            byte* dst = (byte*)bits;
            for (int y = 0; y < targetSize; y++)
            {
                float fy = (y + 0.5f) * srcH / targetSize - 0.5f;
                int y0 = Math.Clamp((int)MathF.Floor(fy), 0, srcH - 1);
                int y1 = Math.Clamp(y0 + 1, 0, srcH - 1);
                float ty = Math.Clamp(fy - y0, 0f, 1f);

                for (int x = 0; x < targetSize; x++)
                {
                    float fx = (x + 0.5f) * srcW / targetSize - 0.5f;
                    int x0 = Math.Clamp((int)MathF.Floor(fx), 0, srcW - 1);
                    int x1 = Math.Clamp(x0 + 1, 0, srcW - 1);
                    float tx = Math.Clamp(fx - x0, 0f, 1f);

                    int i00 = (y0 * srcW + x0) * 4;
                    int i10 = (y0 * srcW + x1) * 4;
                    int i01 = (y1 * srcW + x0) * 4;
                    int i11 = (y1 * srcW + x1) * 4;

                    float r = Bilerp(rgba[i00], rgba[i10], rgba[i01], rgba[i11], tx, ty);
                    float g = Bilerp(rgba[i00 + 1], rgba[i10 + 1], rgba[i01 + 1], rgba[i11 + 1], tx, ty);
                    float b = Bilerp(rgba[i00 + 2], rgba[i10 + 2], rgba[i01 + 2], rgba[i11 + 2], tx, ty);
                    float a = Bilerp(rgba[i00 + 3], rgba[i10 + 3], rgba[i01 + 3], rgba[i11 + 3], tx, ty);

                    int off = (y * targetSize + x) * 4;
                    float af = a / 255f;
                    dst[off] = (byte)Math.Clamp((int)MathF.Round(b * af), 0, 255);     // B
                    dst[off + 1] = (byte)Math.Clamp((int)MathF.Round(g * af), 0, 255); // G
                    dst[off + 2] = (byte)Math.Clamp((int)MathF.Round(r * af), 0, 255); // R
                    dst[off + 3] = (byte)Math.Clamp((int)MathF.Round(a), 0, 255);      // A
                }
            }

            nint maskBmp = Win32.CreateBitmap(targetSize, targetSize, 1, 1, null);
            if (maskBmp == 0) return 0;
            try
            {
                var info = new ICONINFO
                {
                    IsIcon = 1,
                    MaskBitmap = maskBmp,
                    ColorBitmap = colorBmp,
                };
                return Win32.CreateIconIndirect(&info);
            }
            finally
            {
                Win32.DeleteObject(maskBmp);
            }
        }
        finally
        {
            Win32.DeleteObject(colorBmp);
        }
    }

    private static float Bilerp(byte c00, byte c10, byte c01, byte c11, float tx, float ty)
    {
        float top = c00 + (c10 - c00) * tx;
        float bot = c01 + (c11 - c01) * tx;
        return top + (bot - top) * ty;
    }

    /// <summary>Renders an anti-aliased red circular badge with crisp white glyphs (supports 1–3 chars like "3", "99+", "•").</summary>
    internal static byte[] RenderBadgeRgba(string label, int size)
    {
        byte[] rgba = new byte[size * size * 4];
        float cx = (size - 1) * 0.5f;
        float cy = (size - 1) * 0.5f;
        float radius = size * 0.46f;

        // 1. Anti-aliased red circle with subtle white rim
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - radius;
                float cov = Math.Clamp(0.5f - d, 0f, 1f);
                if (cov <= 0f) continue;
                int off = (y * size + x) * 4;
                bool rim = d > -1.4f;
                rgba[off] = rim ? (byte)255 : (byte)235;
                rgba[off + 1] = rim ? (byte)255 : (byte)58;
                rgba[off + 2] = rim ? (byte)255 : (byte)64;
                rgba[off + 3] = (byte)MathF.Round(cov * 255f);
            }
        }

        // 2. Render up to 3 compact 5x7 glyphs centered inside the circle
        string text = label.Length > 3 ? "99+" : label;
        int gw = 5, gh = 7, gap = 1;
        int scale = text.Length == 1 ? 2 : 1;
        int totalW = text.Length * gw * scale + Math.Max(0, text.Length - 1) * gap * scale;
        int startX = (size - totalW) / 2;
        int startY = (size - gh * scale) / 2;

        for (int ci = 0; ci < text.Length; ci++)
        {
            ReadOnlySpan<byte> rows = Glyph5x7(text[ci]);
            int ox = startX + ci * (gw + gap) * scale;
            for (int gy = 0; gy < gh; gy++)
            {
                byte bits = rows[gy];
                for (int gx = 0; gx < gw; gx++)
                {
                    if ((bits & (1 << (4 - gx))) == 0) continue;
                    for (int sy = 0; sy < scale; sy++)
                    {
                        for (int sx = 0; sx < scale; sx++)
                        {
                            int px = ox + gx * scale + sx;
                            int py = startY + gy * scale + sy;
                            if (px < 0 || py < 0 || px >= size || py >= size) continue;
                            int off = (py * size + px) * 4;
                            rgba[off] = 255;
                            rgba[off + 1] = 255;
                            rgba[off + 2] = 255;
                            rgba[off + 3] = 255;
                        }
                    }
                }
            }
        }

        return rgba;
    }

    private static ReadOnlySpan<byte> Glyph5x7(char c) => c switch
    {
        '0' => [0b01110, 0b10001, 0b10011, 0b10101, 0b11001, 0b10001, 0b01110],
        '1' => [0b00100, 0b01100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110],
        '2' => [0b01110, 0b10001, 0b00001, 0b00110, 0b01000, 0b10000, 0b11111],
        '3' => [0b01110, 0b10001, 0b00001, 0b00110, 0b00001, 0b10001, 0b01110],
        '4' => [0b00010, 0b00110, 0b01010, 0b10010, 0b11111, 0b00010, 0b00010],
        '5' => [0b11111, 0b10000, 0b11110, 0b00001, 0b00001, 0b10001, 0b01110],
        '6' => [0b00110, 0b01000, 0b10000, 0b11110, 0b10001, 0b10001, 0b01110],
        '7' => [0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b01000, 0b01000],
        '8' => [0b01110, 0b10001, 0b10001, 0b01110, 0b10001, 0b10001, 0b01110],
        '9' => [0b01110, 0b10001, 0b10001, 0b01111, 0b00001, 0b00010, 0b01100],
        '+' => [0b00000, 0b00100, 0b00100, 0b11111, 0b00100, 0b00100, 0b00000],
        '!' => [0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b00000, 0b00100],
        _ => [0b00000, 0b00000, 0b01110, 0b01110, 0b01110, 0b00000, 0b00000], // dot fallback
    };

    private void DestroyOwnedIcons()
    {
        if (_iconBig != 0) { Win32.DestroyIcon(_iconBig); _iconBig = 0; }
        if (_iconSmall != 0) { Win32.DestroyIcon(_iconSmall); _iconSmall = 0; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DestroyOwnedIcons();
        if (_badgeIcon != 0) { Win32.DestroyIcon(_badgeIcon); _badgeIcon = 0; }
        if (_taskbarList != 0)
        {
            void** vtbl = *(void***)_taskbarList;
            ((delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2])(_taskbarList); // Release
            _taskbarList = 0;
        }
    }
}
