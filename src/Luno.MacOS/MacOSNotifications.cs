// Native macOS Notification Center implementation:
//   - Packaged .app bundles: UserNotifications.framework (UNUserNotificationCenter)
//   - Unpackaged CLI / dotnet run: native osascript `display notification` fallback (never crashes!)

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed class MacOSNotificationCenter : INotificationCenter
{
    private const string UserNotificationsFramework = "/System/Library/Frameworks/UserNotifications.framework/UserNotifications";
    private bool _unLoaded;
    private bool _hasUnCenter;

    public bool IsSupported => OperatingSystem.IsMacOS() &&
        (CanUseUserNotifications() || File.Exists("/usr/bin/osascript"));

    public event Action<string>? Clicked;

    internal void RaiseClicked(string id) => Clicked?.Invoke(id);

    public bool Show(Notification notification)
    {
        if (!OperatingSystem.IsMacOS()) return false;
        ObjC.EnsureLoaded();

        if (CanUseUserNotifications())
        {
            return ShowViaUserNotifications(notification);
        }
        return ShowViaOsascript(notification);
    }

    public void Remove(string id)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrEmpty(id) || !CanUseUserNotifications()) return;
        nint pool = ObjC.PushPool();
        try
        {
            nint center = ObjC.SendNint(ObjC.GetClass("UNUserNotificationCenter"), ObjC.Sel("currentNotificationCenter"));
            nint arr = ObjC.SendNint(ObjC.GetClass("NSArray"), ObjC.Sel("arrayWithObject:"), ObjC.NSString(id));
            ObjC.SendVoid(center, ObjC.Sel("removeDeliveredNotificationsWithIdentifiers:"), arr);
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void RemoveAll()
    {
        if (!OperatingSystem.IsMacOS() || !CanUseUserNotifications()) return;
        nint pool = ObjC.PushPool();
        try
        {
            nint center = ObjC.SendNint(ObjC.GetClass("UNUserNotificationCenter"), ObjC.Sel("currentNotificationCenter"));
            ObjC.SendVoid(center, ObjC.Sel("removeAllDeliveredNotifications"));
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    internal static string BuildAppleScript(string title, string body, bool silent)
    {
        string escTitle = EscapeAppleScript(title);
        string escBody = EscapeAppleScript(body);
        return silent
            ? $"display notification \"{escBody}\" with title \"{escTitle}\""
            : $"display notification \"{escBody}\" with title \"{escTitle}\" sound name \"default\"";
    }

    private static string EscapeAppleScript(string? s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
    }

    private bool CanUseUserNotifications()
    {
        if (!_unLoaded)
        {
            ObjC.EnsureLoaded();
            _unLoaded = true;
            if (!NativeLibrary.TryLoad(UserNotificationsFramework, out _)) return false;
            nint pool = ObjC.PushPool();
            try
            {
                nint bundle = ObjC.SendNint(ObjC.GetClass("NSBundle"), ObjC.Sel("mainBundle"));
                nint bid = bundle != 0 ? ObjC.SendNint(bundle, ObjC.Sel("bundleIdentifier")) : 0;
                _hasUnCenter = bid != 0 &&
                    ObjC.RespondsTo(ObjC.GetClass("UNUserNotificationCenter"), "currentNotificationCenter") &&
                    ObjC.InstancesRespondTo("UNUserNotificationCenter", "addNotificationRequest:withCompletionHandler:") &&
                    ObjC.RespondsTo(ObjC.GetClass("UNNotificationRequest"), "requestWithIdentifier:content:trigger:") &&
                    ObjC.GetClass("UNMutableNotificationContent") != 0;
            }
            finally
            {
                ObjC.PopPool(pool);
            }
        }
        return _hasUnCenter;
    }

    private static bool ShowViaUserNotifications(Notification n)
    {
        nint pool = ObjC.PushPool();
        try
        {
            nint center = ObjC.SendNint(ObjC.GetClass("UNUserNotificationCenter"), ObjC.Sel("currentNotificationCenter"));
            if (center == 0) return false;

            nint content = ObjC.AllocInit("UNMutableNotificationContent");
            try
            {
                ObjC.SendVoid(content, ObjC.Sel("setTitle:"), ObjC.NSString(n.Title));
                ObjC.SendVoid(content, ObjC.Sel("setBody:"), ObjC.NSString(n.Body));
                if (!n.Silent)
                {
                    nint soundCls = ObjC.GetClass("UNNotificationSound");
                    if (ObjC.RespondsTo(soundCls, "defaultSound"))
                    {
                        nint sound = ObjC.SendNint(soundCls, ObjC.Sel("defaultSound"));
                        if (sound != 0) ObjC.SendVoid(content, ObjC.Sel("setSound:"), sound);
                    }
                }

                string id = string.IsNullOrEmpty(n.Id) ? Guid.NewGuid().ToString("N") : n.Id;
                nint reqCls = ObjC.GetClass("UNNotificationRequest");
                // requestWithIdentifier:content:trigger: (nil trigger delivers immediately)
                nint req = SendRequestWithId(reqCls, ObjC.Sel("requestWithIdentifier:content:trigger:"), ObjC.NSString(id), content, 0);
                if (req == 0) return false;

                ObjC.SendNint(center, ObjC.Sel("addNotificationRequest:withCompletionHandler:"), req, 0);
                return true;
            }
            finally
            {
                ObjC.Release(content);
            }
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    private static nint SendRequestWithId(nint cls, nint sel, nint id, nint content, nint trigger)
    {
        // Reuse ObjC 3-pointer invocation via ObjC helper
        return ObjC.SendNint(cls, sel, id, content, trigger);
    }

    private static bool ShowViaOsascript(Notification n)
    {
        try
        {
            var psi = new ProcessStartInfo("/usr/bin/osascript")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(BuildAppleScript(n.Title, n.Body, n.Silent));
            using Process? p = Process.Start(psi);
            return p is not null;
        }
        catch
        {
            return false;
        }
    }
}
