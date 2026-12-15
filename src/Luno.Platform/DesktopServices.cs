// Platform abstractions for native file dialogs and system tray icons.

using System;

namespace Luno.Platform;

/// <summary>Premultiplied RGBA8888 bitmap decoded by the platform's native image codec.</summary>
public readonly record struct DecodedImage(int Width, int Height, byte[] PremulRgba)
{
    public bool IsEmpty => Width <= 0 || Height <= 0 || PremulRgba is null || PremulRgba.Length < Width * Height * 4;
}

/// <summary>Zero-dependency native OS image decoder (Windows WIC / macOS ImageIO) supporting PNG, JPEG, WebP, GIF, BMP, ICO, TIFF, and more.</summary>
public interface IImageDecoder
{
    /// <summary>Decodes encoded image bytes into premultiplied RGBA8888 pixels.</summary>
    DecodedImage Decode(ReadOnlySpan<byte> bytes);

    /// <summary>Decodes an image file from disk into premultiplied RGBA8888 pixels.</summary>
    DecodedImage DecodeFile(string path);
}

/// <summary>Native open/save file dialogs.</summary>
public interface IFileDialogs
{
    /// <summary>Shows a native file open dialog. <paramref name="filter"/> uses pipe-delimited pairs like "PNG Images (*.png)|*.png|All Files (*.*)|*.*".</summary>
    string? OpenFile(IWindow? owner = null, string title = "Open", string filter = "All Files (*.*)|*.*");

    /// <summary>Shows a native file save dialog.</summary>
    string? SaveFile(IWindow? owner = null, string title = "Save", string defaultFileName = "", string filter = "All Files (*.*)|*.*");
}

/// <summary>An item in a native OS system tray (Windows) / menu bar (macOS) popup menu.</summary>
public sealed record TrayMenuItem(
    string Label,
    Action? OnClick = null,
    bool IsSeparator = false,
    bool Enabled = true,
    bool Checked = false)
{
    public static TrayMenuItem Separator { get; } = new(string.Empty, null, IsSeparator: true);
}

/// <summary>
/// Unified background-resident status icon:
/// Windows system tray (notification area, <c>Shell_NotifyIconW</c>) and
/// macOS top menu bar (<c>NSStatusBar</c> / <c>NSStatusItem</c>).
/// </summary>
public interface ITrayIcon : IDisposable
{
    /// <summary>Shows or hides the tray / menu-bar icon without destroying its state.</summary>
    bool Visible { get; set; }

    /// <summary>Hover tooltip displayed on Windows system tray and macOS menu bar.</summary>
    string Tooltip { get; set; }

    /// <summary>Optional short text displayed next to the icon on macOS menu bar (and combined into tooltip on Windows).</summary>
    string Title { get; set; }

    /// <summary>Raised on the main thread when the user left-clicks the tray / menu-bar icon.</summary>
    event Action? Clicked;

    /// <summary>Raised on the main thread when the user right-clicks the tray / menu-bar icon.</summary>
    event Action? RightClicked;

    /// <summary>Sets the icon image from straight RGBA8888 pixels (width × height × 4). Pass empty span to restore default.</summary>
    void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height, bool templateOnMacOS = false);

    /// <summary>Sets a short badge indicator (e.g. "3", "99+", "•") on the tray icon (Windows) or menu bar (macOS). Null/empty clears it.</summary>
    void SetBadge(string? label);

    /// <summary>Sets the native OS popup menu for the Windows tray icon and macOS menu-bar icon.</summary>
    void SetMenu(params TrayMenuItem[] items);

    /// <summary>Displays a balloon / system notification from this tray icon.</summary>
    void ShowBalloon(string title, string text);
}

/// <summary>Icon/severity hint for native OS system notifications.</summary>
public enum NotificationIcon : byte
{
    None = 0,
    Info = 1,
    Warning = 2,
    Error = 3,
}

/// <summary>A native OS desktop notification (Windows Action Center / macOS Notification Center).</summary>
public sealed record Notification(
    string Id,
    string Title,
    string Body,
    NotificationIcon Icon = NotificationIcon.Info,
    bool Silent = false);

/// <summary>Native OS notification center service.</summary>
public interface INotificationCenter
{
    bool IsSupported { get; }

    /// <summary>Raised on the main thread when the user clicks a delivered system notification (argument is <see cref="Notification.Id"/>).</summary>
    event Action<string>? Clicked;

    /// <summary>Delivers a native OS notification. Returns true if accepted by the OS.</summary>
    bool Show(Notification notification);

    /// <summary>Dismisses an active notification by its <see cref="Notification.Id"/>.</summary>
    void Remove(string id);

    /// <summary>Dismisses all active notifications created by this app.</summary>
    void RemoveAll();
}

/// <summary>Progress state displayed on the Windows taskbar button or macOS Dock icon.</summary>
public enum AppIconProgressState : byte
{
    None = 0,
    Normal = 1,
    Indeterminate = 2,
    Paused = 3,
    Error = 4,
}

/// <summary>Urgency level for requesting user attention on the taskbar or Dock.</summary>
public enum AttentionKind : byte
{
    /// <summary>Brief notification (Windows: flash until focused; macOS: single Dock bounce).</summary>
    Informational = 0,
    /// <summary>Persistent notification (Windows: continuous flash; macOS: repeated Dock bounce until focused).</summary>
    Critical = 1,
}

/// <summary>
/// Unified cross-platform controller for the Windows taskbar button icon and macOS Dock tile icon:
/// custom RGBA icon, badge label, progress indicator, and attention flash/bounce.
/// </summary>
public interface IAppIcon
{
    /// <summary>Sets the taskbar / Dock icon from straight RGBA8888 pixels (width × height × 4). Pass empty span to restore default.</summary>
    void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height);

    /// <summary>Sets a short badge text (e.g. "3", "99+", "•") on the Windows taskbar overlay or macOS Dock badge. Null or empty clears it.</summary>
    void SetBadge(string? label);

    /// <summary>Displays or clears a progress bar on the Windows taskbar button or macOS Dock tile (value in [0, 1]).</summary>
    void SetProgress(AppIconProgressState state, double value = 0.0);

    /// <summary>Requests user attention via Windows taskbar flash or macOS Dock bounce.</summary>
    void RequestAttention(AttentionKind kind = AttentionKind.Informational);

    /// <summary>Stops any active taskbar flash or Dock bounce.</summary>
    void CancelAttention();
}

/// <summary>An item inside a native application menu bar group (e.g. File → Save, Shortcut: "Cmd+S").</summary>
public sealed record AppMenuItem(
    string Label,
    Action? OnClick = null,
    string Shortcut = "",
    bool IsSeparator = false,
    bool Enabled = true,
    bool Checked = false)
{
    public static AppMenuItem Separator { get; } = new(string.Empty, null, IsSeparator: true);
}

/// <summary>A top-level menu group in the native application menu bar (e.g. "File", "Edit", "View").</summary>
public sealed record AppMenuGroup(string Title, params AppMenuItem[] Items);

/// <summary>Cross-platform controller for the native application menu bar (macOS top <c>NSMenu</c>).</summary>
public interface IAppMenu
{
    bool IsSupported { get; }
    void SetMenuBar(params AppMenuGroup[] menus);
    void Clear();
}

internal sealed class NullAppMenu : IAppMenu
{
    public static readonly NullAppMenu Instance = new();
    public bool IsSupported => false;
    public void SetMenuBar(params AppMenuGroup[] menus) { }
    public void Clear() { }
}
