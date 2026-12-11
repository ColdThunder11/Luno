// macOS Carbon/AppKit virtual key code and NSEventModifierFlags translation to Luno.Platform.Key.

using Luno.Platform;

namespace Luno.MacOS;

/// <summary>Translates macOS hardware key codes (kVK_*) and NSEventModifierFlags to Luno platform enums.</summary>
public static class MacKeyMap
{
    public const nuint FlagShift = 1u << 17;
    public const nuint FlagControl = 1u << 18;
    public const nuint FlagOption = 1u << 19;
    public const nuint FlagCommand = 1u << 20;

    public static Modifiers TranslateModifiers(nuint nsFlags)
    {
        Modifiers m = Modifiers.None;
        if ((nsFlags & FlagShift) != 0) m |= Modifiers.Shift;
        if ((nsFlags & FlagControl) != 0) m |= Modifiers.Ctrl;
        if ((nsFlags & FlagOption) != 0) m |= Modifiers.Alt;
        if ((nsFlags & FlagCommand) != 0) m |= Modifiers.Super;
        return m;
    }

    public static Key TranslateKeyCode(ushort keyCode) => keyCode switch
    {
        0x00 => Key.A,
        0x01 => Key.S,
        0x02 => Key.D,
        0x03 => Key.F,
        0x04 => Key.H,
        0x05 => Key.G,
        0x06 => Key.Z,
        0x07 => Key.X,
        0x08 => Key.C,
        0x09 => Key.V,
        0x0B => Key.B,
        0x0C => Key.Q,
        0x0D => Key.W,
        0x0E => Key.E,
        0x0F => Key.R,
        0x10 => Key.Y,
        0x11 => Key.T,
        0x12 => Key.D1,
        0x13 => Key.D2,
        0x14 => Key.D3,
        0x15 => Key.D4,
        0x16 => Key.D6,
        0x17 => Key.D5,
        0x18 => Key.Equal,
        0x19 => Key.D9,
        0x1A => Key.D7,
        0x1B => Key.Minus,
        0x1C => Key.D8,
        0x1D => Key.D0,
        0x1E => Key.BracketRight,
        0x1F => Key.O,
        0x20 => Key.U,
        0x21 => Key.BracketLeft,
        0x22 => Key.I,
        0x23 => Key.P,
        0x24 => Key.Enter,
        0x25 => Key.L,
        0x26 => Key.J,
        0x27 => Key.Quote,
        0x28 => Key.K,
        0x29 => Key.Semicolon,
        0x2A => Key.Backslash,
        0x2B => Key.Comma,
        0x2C => Key.Slash,
        0x2D => Key.N,
        0x2E => Key.M,
        0x2F => Key.Period,
        0x30 => Key.Tab,
        0x31 => Key.Space,
        0x32 => Key.Backquote,
        0x33 => Key.Backspace,
        0x35 => Key.Escape,
        0x4C => Key.Enter, // Numpad Enter
        0x60 => Key.F5,
        0x61 => Key.F6,
        0x62 => Key.F7,
        0x63 => Key.F3,
        0x64 => Key.F8,
        0x65 => Key.F9,
        0x67 => Key.F11,
        0x6D => Key.F10,
        0x6F => Key.F12,
        0x72 => Key.Insert,
        0x73 => Key.Home,
        0x74 => Key.PageUp,
        0x75 => Key.Delete,
        0x76 => Key.F4,
        0x77 => Key.End,
        0x78 => Key.F2,
        0x79 => Key.PageDown,
        0x7A => Key.F1,
        0x7B => Key.Left,
        0x7C => Key.Right,
        0x7D => Key.Down,
        0x7E => Key.Up,
        _ => Key.Unknown,
    };

    /// <summary>Parses pipe-delimited filter pairs (e.g. "PNG (*.png)|*.png|All (*.*)|*.*") into bare extensions for NSOpenPanel/NSSavePanel.</summary>
    public static string[] ParseAllowedExtensions(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return [];
        string[] parts = filter.Split('|');
        var exts = new System.Collections.Generic.List<string>();
        for (int i = 1; i < parts.Length; i += 2)
        {
            foreach (string pat in parts[i].Split(';', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries))
            {
                if (pat is "*" or "*.*") return []; // wildcard allows any file
                int dot = pat.LastIndexOf('.');
                string ext = dot >= 0 ? pat[(dot + 1)..] : pat;
                if (ext.Length > 0 && ext != "*" && !exts.Contains(ext))
                {
                    exts.Add(ext);
                }
            }
        }
        return [.. exts];
    }
}
