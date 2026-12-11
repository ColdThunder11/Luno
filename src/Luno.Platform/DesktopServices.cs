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
