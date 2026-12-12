// The system's appearance on a Linux desktop. X11 has no event for its
// changing, so what the desktop's settings say is read as it is first asked.

using System;
using System.IO;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>The system's appearance, from the desktop's settings.</summary>
internal sealed class LinuxTheme : ITheme
{
    private bool _known;
    private bool _dark;

    /// <summary>Whether the system's apps are in their dark appearance.</summary>
    public bool IsDark
    {
        get
        {
            if (!_known)
            {
                _dark = FindDark();
                _known = true;
            }
            return _dark;
        }
    }

    /// <summary>What the desktop says, in the order its settings are kept:
    /// GSettings' color scheme, a GTK theme named for darkness, then GTK's own
    /// setting for the desktops that have no GSettings.</summary>
    internal static bool FindDark()
    {
        const string section = "org.gnome.desktop.interface";
        string? scheme = DesktopProgram.Run("gsettings", ["get", section, "color-scheme"]);
        if (scheme is not null)
        {
            if (scheme.Contains("prefer-dark", StringComparison.Ordinal))
            {
                return true;
            }
            if (scheme.Contains("prefer-light", StringComparison.Ordinal))
            {
                return false;
            }
        }
        string? theme = DesktopProgram.Run("gsettings", ["get", section, "gtk-theme"]);
        if (theme?.Contains("dark", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }
        return GtkWantsDark(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"));
    }

    /// <summary>Whether a GTK settings file asks its applications for the dark
    /// theme, as "gtk-application-prefer-dark-theme=true" does, or names a
    /// theme with darkness in its name. GTK 4's settings come first, as GTK 3's
    /// do where there are none; a file that names neither setting lets the next
    /// one speak.</summary>
    internal static bool GtkWantsDark(string configDirectory)
    {
        foreach (string settings in new[] { "gtk-4.0/settings.ini", "gtk-3.0/settings.ini" })
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(Path.Combine(configDirectory, settings));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue; // no settings file, or one that cannot be read
            }
            bool? preferDark = null;
            bool darkTheme = false;
            foreach (string line in lines)
            {
                int equals = line.IndexOf('=');
                if (equals < 0)
                {
                    continue;
                }
                ReadOnlySpan<char> key = line.AsSpan(0, equals).Trim();
                ReadOnlySpan<char> value = line.AsSpan(equals + 1).Trim();
                if (key.Equals("gtk-application-prefer-dark-theme", StringComparison.OrdinalIgnoreCase))
                {
                    preferDark = value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.SequenceEqual("1");
                }
                else if (key.Equals("gtk-theme-name", StringComparison.OrdinalIgnoreCase))
                {
                    darkTheme = value.Contains("dark", StringComparison.OrdinalIgnoreCase);
                }
            }
            if (preferDark.HasValue || darkTheme)
            {
                return preferDark == true || darkTheme;
            }
        }
        return false;
    }
}
