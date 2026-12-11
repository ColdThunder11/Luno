// Platform abstractions for native file dialogs and system tray icons.

using System;

namespace Luno.Platform;

/// <summary>Native open/save file dialogs.</summary>
public interface IFileDialogs
{
    /// <summary>Shows a native file open dialog. <paramref name="filter"/> uses pipe-delimited pairs like "PNG Images (*.png)|*.png|All Files (*.*)|*.*".</summary>
    string? OpenFile(IWindow? owner = null, string title = "Open", string filter = "All Files (*.*)|*.*");

    /// <summary>Shows a native file save dialog.</summary>
    string? SaveFile(IWindow? owner = null, string title = "Save", string defaultFileName = "", string filter = "All Files (*.*)|*.*");
}

/// <summary>A desktop notification area (system tray) icon.</summary>
public interface ITrayIcon : IDisposable
{
    string Tooltip { set; }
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
