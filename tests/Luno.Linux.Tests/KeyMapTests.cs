// X11 keysyms and key codes to Luno's keys: what the layout types, and where
// the key sits.

using Luno.Linux.Interop;
using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

internal static class KeyMapTests
{
    internal static void Run()
    {
        Test.Run("XKeyMap translates X11 keysyms to the keys they type", () =>
        {
            Assert.Equal(Key.A, XKeyMap.TranslateKeysym('a'), "a ");
            Assert.Equal(Key.A, XKeyMap.TranslateKeysym('A'), "A ");
            Assert.Equal(Key.Z, XKeyMap.TranslateKeysym('z'), "z ");
            Assert.Equal(Key.D0, XKeyMap.TranslateKeysym('0'), "0 ");
            Assert.Equal(Key.D9, XKeyMap.TranslateKeysym('9'), "9 ");
            Assert.Equal(Key.Space, XKeyMap.TranslateKeysym(0x20), "space ");
            Assert.Equal(Key.Enter, XKeyMap.TranslateKeysym(0xff0d), "Return ");
            Assert.Equal(Key.Enter, XKeyMap.TranslateKeysym(Ks.KpEnter), "Keypad Enter ");
            Assert.Equal(Key.Escape, XKeyMap.TranslateKeysym(0xff1b), "Escape ");
            Assert.Equal(Key.Backspace, XKeyMap.TranslateKeysym(0xff08), "BackSpace ");
            Assert.Equal(Key.Tab, XKeyMap.TranslateKeysym(0xff09), "Tab ");
            Assert.Equal(Key.Delete, XKeyMap.TranslateKeysym(0xffff), "Delete ");
            Assert.Equal(Key.Insert, XKeyMap.TranslateKeysym(0xff63), "Insert ");
            Assert.Equal(Key.Home, XKeyMap.TranslateKeysym(0xff50), "Home ");
            Assert.Equal(Key.End, XKeyMap.TranslateKeysym(0xff57), "End ");
            Assert.Equal(Key.PageUp, XKeyMap.TranslateKeysym(0xff55), "Prior ");
            Assert.Equal(Key.PageDown, XKeyMap.TranslateKeysym(0xff56), "Next ");
            Assert.Equal(Key.Left, XKeyMap.TranslateKeysym(0xff51), "Left ");
            Assert.Equal(Key.Up, XKeyMap.TranslateKeysym(0xff52), "Up ");
            Assert.Equal(Key.Right, XKeyMap.TranslateKeysym(0xff53), "Right ");
            Assert.Equal(Key.Down, XKeyMap.TranslateKeysym(0xff54), "Down ");
            Assert.Equal(Key.F1, XKeyMap.TranslateKeysym(0xffbe), "F1 ");
            Assert.Equal(Key.F12, XKeyMap.TranslateKeysym(0xffc9), "F12 ");
            Assert.Equal(Key.ContextMenu, XKeyMap.TranslateKeysym(0xff67), "Menu ");
            Assert.Equal(Key.Back, XKeyMap.TranslateKeysym(Ks.BrowserBack), "Browser Back ");
            Assert.Equal(Key.Forward, XKeyMap.TranslateKeysym(Ks.BrowserForward), "Browser Forward ");
            Assert.Equal(Key.Minus, XKeyMap.TranslateKeysym(0x2d), "minus ");
            Assert.Equal(Key.Equal, XKeyMap.TranslateKeysym(0x3d), "equal ");
            Assert.Equal(Key.Comma, XKeyMap.TranslateKeysym(0x2c), "comma ");
            Assert.Equal(Key.Period, XKeyMap.TranslateKeysym(0x2e), "period ");
            Assert.Equal(Key.Slash, XKeyMap.TranslateKeysym(0x2f), "slash ");
            Assert.Equal(Key.Semicolon, XKeyMap.TranslateKeysym(0x3b), "semicolon ");
            Assert.Equal(Key.Quote, XKeyMap.TranslateKeysym(0x27), "quote ");
            Assert.Equal(Key.BracketLeft, XKeyMap.TranslateKeysym(0x5b), "bracket left ");
            Assert.Equal(Key.BracketRight, XKeyMap.TranslateKeysym(0x5d), "bracket right ");
            Assert.Equal(Key.Backslash, XKeyMap.TranslateKeysym(0x5c), "backslash ");
            Assert.Equal(Key.Backquote, XKeyMap.TranslateKeysym(0x60), "backquote ");
            Assert.Equal(Key.D5, XKeyMap.TranslateKeysym(Ks.Kp0 + 5), "Keypad 5 ");
            Assert.Equal(Key.Period, XKeyMap.TranslateKeysym(Ks.KpDecimal), "Keypad decimal ");

            // Keys Luno has no name for: a modifier, a dead key, another script's letter.
            Assert.Equal(Key.Unknown, XKeyMap.TranslateKeysym(0), "NoSymbol ");
            Assert.Equal(Key.Unknown, XKeyMap.TranslateKeysym(Ks.ShiftL), "Shift_L ");
            Assert.Equal(Key.Unknown, XKeyMap.TranslateKeysym(0xfe51), "dead acute ");
            Assert.Equal(Key.Unknown, XKeyMap.TranslateKeysym(0x6c1), "Cyrillic a ");
        });

        Test.Run("XKeyMap tells the modifier keys, the keys by position, and the modifiers held", () =>
        {
            Assert.True(XKeyMap.IsModifier(Ks.ShiftL), "Shift_L ");
            Assert.True(XKeyMap.IsModifier(Ks.ControlR), "Control_R ");
            Assert.True(XKeyMap.IsModifier(Ks.AltL), "Alt_L ");
            Assert.True(XKeyMap.IsModifier(Ks.SuperR), "Super_R ");
            Assert.True(XKeyMap.IsModifier(Ks.CapsLock), "Caps_Lock ");
            Assert.True(XKeyMap.IsModifier(Ks.NumLock), "Num_Lock ");
            Assert.True(XKeyMap.IsModifier(Ks.ModeSwitch), "Mode_switch ");
            Assert.True(XKeyMap.IsModifier(Ks.IsoLevel3Shift), "ISO_Level3_Shift ");
            Assert.False(XKeyMap.IsModifier(Ks.Tab), "Tab is no modifier ");
            Assert.False(XKeyMap.IsModifier('a'), "a is no modifier ");

            // X key codes are Linux's evdev codes and 8: 38 is KEY_A (30), 116 is KEY_DOWN (108).
            Assert.Equal(Key.A, XKeyMap.PhysicalKey(38), "key code 38 ");
            Assert.Equal(Key.Q, XKeyMap.PhysicalKey(24), "key code 24 ");
            Assert.Equal(Key.D1, XKeyMap.PhysicalKey(10), "key code 10 ");
            Assert.Equal(Key.Slash, XKeyMap.PhysicalKey(61), "key code 61 ");
            Assert.Equal(Key.Unknown, XKeyMap.PhysicalKey(116), "an arrow has no position Luno names ");
            Assert.Equal(Key.Unknown, XKeyMap.PhysicalKey(8), "key code 8 is none ");
            Assert.Equal(Key.Unknown, XKeyMap.PhysicalKey(0), "key code 0 is none ");

            Assert.Equal(Modifiers.None, XKeyMap.TranslateModifiers(0), "no modifiers ");
            Assert.Equal(
                Modifiers.Shift | Modifiers.Ctrl | Modifiers.Alt | Modifiers.Super,
                XKeyMap.TranslateModifiers(InputState.Shift | InputState.Control | InputState.Mod1 | InputState.Mod4),
                "every modifier ");
            Assert.Equal(Modifiers.None, XKeyMap.TranslateModifiers(InputState.Lock | InputState.Mod2), "Caps Lock and Num Lock are no Luno modifiers ");
            Assert.Equal(Modifiers.None, XKeyMap.TranslateModifiers(InputState.Button1), "a button is no modifier ");

            // XKB keeps the layout's group in bits 13 and 14 of an event's state.
            Assert.Equal(0, XKeyMap.GroupOf(0), "no state is the first layout ");
            Assert.Equal(0, XKeyMap.GroupOf(InputState.Shift | InputState.Control | InputState.Button1), "modifiers and buttons are no group ");
            Assert.Equal(1, XKeyMap.GroupOf((1u << 13) | InputState.Control), "the second layout, with Control held ");
            Assert.Equal(3, XKeyMap.GroupOf(uint.MaxValue), "the bits above the group are no group ");
        });

        Test.Run("XKeyMap gives the characters a keysym types", () =>
        {
            Assert.Equal("a", XKeyMap.TextForKeysym('a'), "a ");
            Assert.Equal("A", XKeyMap.TextForKeysym('A'), "A ");
            Assert.Equal("5", XKeyMap.TextForKeysym('5'), "5 ");
            Assert.Equal(" ", XKeyMap.TextForKeysym(0x20), "space ");
            Assert.Equal("é", XKeyMap.TextForKeysym(0x10000e9), "e acute in the Unicode range ");
            Assert.Equal("é", XKeyMap.TextForKeysym(0xe9), "e acute in Latin-1 ");
            Assert.Equal("中", XKeyMap.TextForKeysym(0x01004e2d), "a CJK character ");
            Assert.Null(XKeyMap.TextForKeysym(Ks.Return), "Return types no character: its key does ");
            Assert.Null(XKeyMap.TextForKeysym(Ks.Tab), "Tab ");
            Assert.Null(XKeyMap.TextForKeysym(Ks.BackSpace), "BackSpace ");
            Assert.Null(XKeyMap.TextForKeysym(Ks.Escape), "Escape ");
            Assert.Null(XKeyMap.TextForKeysym(0x7f), "Delete's character ");
            Assert.Null(XKeyMap.TextForKeysym(Ks.ShiftL), "a modifier ");
            Assert.Null(XKeyMap.TextForKeysym(0), "NoSymbol ");
        });
    }
}
