// The system's appearance on a Linux desktop. X11 has no event for its
// changing, so what the desktop's settings say is read as it is first asked.

using System;
using System.IO;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>The system's appearance, from the desktop's settings.</summary>
internal sealed class LinuxTheme : ITheme, IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private Action? _onChanged;
    private bool _known;
    private bool _dark;
    private bool _disposed;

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

    /// <summary>Re-reads desktop theme settings and returns true if dark mode changed.</summary>
    internal bool Refresh()
    {
        bool next = FindDark();
        bool changed = _known && next != _dark;
        _dark = next;
        _known = true;
        return changed;
    }

    /// <summary>Starts watching GTK / dconf config directories for live theme switches.</summary>
    internal void StartWatching(Action onChanged)
    {
        if (_disposed || _watchers.Count > 0) return;
        _onChanged = onChanged;
        _ = IsDark; // capture baseline
        string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        foreach (string sub in new[] { "gtk-4.0", "gtk-3.0", "dconf" })
        {
            string dir = Path.Combine(cfg, sub);
            if (!Directory.Exists(dir)) continue;
            try
            {
                var w = new FileSystemWatcher(dir)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                    EnableRaisingEvents = true,
                };
                w.Changed += OnSettingsTouched;
                w.Created += OnSettingsTouched;
                w.Renamed += OnSettingsTouched;
                _watchers.Add(w);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Ignore unwatched config dirs (e.g. restricted sandbox or inotify limit).
            }
        }
    }

    private void OnSettingsTouched(object? sender, FileSystemEventArgs e)
    {
        if (!_disposed)
        {
            _onChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _onChanged = null;
        foreach (FileSystemWatcher w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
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
