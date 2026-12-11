// Maps Win32 virtual-key codes and XT set 1 scancodes to Luno.Platform.Key.
// Ported in spirit from MyGo (MIT), internal/windows/surface.go.

using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal static class KeyMap
{
    private const uint MapvkVkToChar = 2;

    public static bool IsModifierVk(uint vk) =>
        vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5 or 0x5B or 0x5C;

    public static (Key Key, Key Physical) Translate(nuint wParam, nint lParam)
    {
        uint vk = (uint)(wParam & 0xFFFF);
        ushort scancode = (ushort)((lParam >> 16) & 0xFF);
        bool extended = (lParam & (1 << 24)) != 0;
        Key physical = extended ? Key.Unknown : Keys.ForScancode(scancode);

        if (vk is 0xE5 or 0xE7) // VK_PROCESSKEY or VK_PACKET
        {
            return (Key.Unknown, Key.Unknown);
        }

        Key key = vk switch
        {
            0x08 => Key.Backspace,
            0x09 => Key.Tab,
            0x0D => Key.Enter,
            0x1B => Key.Escape,
            0x20 => Key.Space,
            0x21 => Key.PageUp,
            0x22 => Key.PageDown,
            0x23 => Key.End,
            0x24 => Key.Home,
            0x25 => Key.Left,
            0x26 => Key.Up,
            0x27 => Key.Right,
            0x28 => Key.Down,
            0x2D => Key.Insert,
            0x2E => Key.Delete,
            0x5D => Key.ContextMenu,
            0xA6 => Key.Back,
            0xA7 => Key.Forward,
            >= 0x30 and <= 0x39 => (Key)((int)Key.D0 + (vk - 0x30)),
            >= 0x41 and <= 0x5A => (Key)((int)Key.A + (vk - 0x41)),
            >= 0x70 and <= 0x7B => (Key)((int)Key.F1 + (vk - 0x70)),
            0xBA => Key.Semicolon,
            0xBB => Key.Equal,
            0xBC => Key.Comma,
            0xBD => Key.Minus,
            0xBE => Key.Period,
            0xBF => Key.Slash,
            0xC0 => Key.Backquote,
            0xDB => Key.BracketLeft,
            0xDC => Key.Backslash,
            0xDD => Key.BracketRight,
            0xDE => Key.Quote,
            _ => FromLayoutChar(vk),
        };

        return (key, physical);
    }

    private static Key FromLayoutChar(uint vk)
    {
        uint ch = Win32.MapVirtualKeyW(vk, MapvkVkToChar) & 0xFFFF;
        return ch > 0 ? Keys.ForRune((int)ch) : Key.Unknown;
    }
}
