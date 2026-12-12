// Desktop notifications through notify-send (libnotify), which shows them
// with org.freedesktop.Notifications. The program reports neither the
// notification's id nor when the user clicks one, so none can be taken back
// after it shows, and no click reaches the app.

using System;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>Native OS desktop notifications, through notify-send.</summary>
internal sealed class LinuxNotificationCenter : INotificationCenter
{
    private const int DefaultExpireMs = 5000;

    private static readonly Lazy<string?> Program = new(() => DesktopProgram.Find("notify-send"));

    /// <summary>Whether notify-send is installed: without it no notification can be shown.</summary>
    public bool IsSupported => Program.Value is not null;

    /// <summary>Never raised: notify-send does not tell of a notification's clicks.</summary>
    public event Action<string>? Clicked
    {
        add { }
        remove { }
    }

    public bool Show(Notification notification)
    {
        string? program = Program.Value;
        return program is not null && DesktopProgram.Run(program, Arguments(notification)) is not null;
    }

    /// <summary>notify-send's arguments for a notification.</summary>
    internal static string[] Arguments(Notification notification)
    {
        var arguments = new System.Collections.Generic.List<string>();
        // A critical notification stays until the user dismisses it; the others expire.
        string urgency = notification.Icon switch
        {
            NotificationIcon.Error => "critical",
            NotificationIcon.Warning => "normal",
            _ => "low",
        };
        arguments.Add("--urgency");
        arguments.Add(urgency);
        if (notification.Icon != NotificationIcon.Error)
        {
            arguments.Add("--expire-time");
            arguments.Add(DefaultExpireMs.ToString());
        }
        if (notification.Silent)
        {
            arguments.Add("--hint");
            arguments.Add("BOOLEAN:suppress-sound:true");
        }
        arguments.Add(notification.Title);
        arguments.Add(notification.Body);
        return [.. arguments];
    }

    /// <summary>Does nothing: notify-send gives no id to close a notification by.</summary>
    public void Remove(string id)
    {
    }

    /// <summary>Does nothing: notify-send gives no ids to close notifications by.</summary>
    public void RemoveAll()
    {
    }
}
