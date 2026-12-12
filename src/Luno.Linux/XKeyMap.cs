// X11 keysyms and the masks of X11 events to Luno.Platform.Key and Modifiers,
// as the Windows key map does for virtual keys: the key by what the layout
// types, and by where it sits.

using Luno.Linux.Interop;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>Translates X11 keysyms and event masks to Luno's keys and modifiers.</summary>
public static class XKeyMap
{
    /// <summary>The masks of the modifier keys Luno names: Shift, Control,
    /// Alt (Mod1) and the Windows or Command key (Mod4), as X keyboards map them.</summary>
    private const uint Alt = InputState.Mod1;
    private const uint Super = InputState.Mod4;

    public static Modifiers TranslateModifiers(uint state)
    {
        Modifiers m = Modifiers.None;
        if ((state & InputState.Shift) != 0) m |= Modifiers.Shift;
        if ((state & InputState.Control) != 0) m |= Modifiers.Ctrl;
        if ((state & Alt) != 0) m |= Modifiers.Alt;
        if ((state & Super) != 0) m |= Modifiers.Super;
        return m;
    }

    /// <summary>The group of the key map a key event types in, as its state
    /// tells: XKB keeps it in bits 13 and 14, above the modifiers and the
    /// buttons. Group 0 is the first layout, 1 the one a layout switch picks.</summary>
    public static int GroupOf(uint state) => (int)((state >> 13) & 3);

    /// <summary>The key a keysym types, or KeyUnknown for one Luno has no name
    /// for: a modifier, a dead key, or a key of another script. The letters,
    /// digits and punctuation follow what the layout types.</summary>
    public static Key TranslateKeysym(long keysym)
    {
        if (keysym <= 0)
        {
            return Key.Unknown;
        }
        if (keysym >= Ks.DeadFirst && keysym <= Ks.DeadLast)
        {
            return Key.Unknown;
        }
        if (keysym >= 0xff00)
        {
            return keysym switch
            {
                Ks.Return or Ks.KpEnter => Key.Enter,
                Ks.Escape => Key.Escape,
                Ks.BackSpace => Key.Backspace,
                Ks.Tab => Key.Tab,
                Ks.Delete or Ks.KpDelete => Key.Delete,
                Ks.Insert or Ks.KpInsert => Key.Insert,
                Ks.Home or Ks.KpHome => Key.Home,
                Ks.End or Ks.KpEnd => Key.End,
                Ks.Prior or Ks.KpPrior => Key.PageUp,
                Ks.Next or Ks.KpNext => Key.PageDown,
                Ks.Left or Ks.KpLeft => Key.Left,
                Ks.Right or Ks.KpRight => Key.Right,
                Ks.Up or Ks.KpUp => Key.Up,
                Ks.Down or Ks.KpDown => Key.Down,
                Ks.Menu => Key.ContextMenu,
                Ks.BrowserBack => Key.Back,
                Ks.BrowserForward => Key.Forward,
                Ks.KpDecimal => Key.Period,
                Ks.KpAdd => Key.Equal,
                Ks.KpSubtract => Key.Minus,
                Ks.KpDivide => Key.Slash,
                >= Ks.Kp0 and <= Ks.Kp9 => (Key)((int)Key.D0 + (keysym - Ks.Kp0)),
                >= Ks.F1 and <= Ks.F12 => (Key)((int)Key.F1 + (keysym - Ks.F1)),
                _ => Key.Unknown,
            };
        }
        // Latin-1, and what keysymdef maps straight to Unicode, type their character.
        return keysym <= 0x1eff ? Keys.ForRune((int)keysym) : Key.Unknown;
    }

    /// <summary>Whether a keysym is of a modifier key, which types nothing
    /// and changes the modifiers of the events that follow.</summary>
    public static bool IsModifier(long keysym)
    {
        return keysym is Ks.ShiftL or Ks.ShiftR or Ks.ControlL or Ks.ControlR
            or Ks.CapsLock or Ks.ShiftLock or Ks.NumLock or Ks.ModeSwitch
            or Ks.MetaL or Ks.MetaR or Ks.AltL or Ks.AltR
            or Ks.SuperL or Ks.SuperR or Ks.HyperL or Ks.HyperR
            or Ks.IsoLevel3Shift or Ks.IsoLevel5Shift or Ks.IsoLock;
    }

    /// <summary>The key at a key code's position on an ANSI US keyboard,
    /// whatever the layout types: X key codes are Linux's evdev codes and 8.</summary>
    public static Key PhysicalKey(int keycode)
    {
        return keycode > 8 && keycode <= 8 + ushort.MaxValue ? Keys.ForScancode((ushort)(keycode - 8)) : Key.Unknown;
    }

    /// <summary>The character a keysym types, when it types one: what keysymdef
    /// maps to Unicode, directly (0x0020-0x1eff) or in the Unicode range
    /// (0x01000100-0x0110ffff). Null for keys that type no character of their own.</summary>
    public static string? TextForKeysym(long keysym)
    {
        int code;
        if (keysym is >= 0x20 and <= 0x1eff)
        {
            code = (int)keysym;
        }
        else if ((keysym & 0xff000000L) == 0x01000000L)
        {
            code = (int)(keysym & 0x00ffffff);
        }
        else
        {
            return null;
        }
        // Control characters, the separators, and the character a keysym has
        // no Unicode of its own type nothing: the keys report them.
        if (code < 0x20 || (code >= 0x7f && code < 0xa0) || code == 0xfffd)
        {
            return null;
        }
        return char.ConvertFromUtf32(code);
    }
}
