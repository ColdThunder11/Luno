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
