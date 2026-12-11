// Ported from MyGo (MIT), internal/platform/surface.go: Key identifies a
// key, and Cursor a pointer shape.

namespace Luno.Platform;

/// <summary>Identifies a key. Letter and digit keys follow the keyboard layout:
/// A is the key that types an a.</summary>
public enum Key : ushort
{
    Unknown = 0,
    Enter,
    Escape,
    Backspace,
    Tab,
    Space,
    Delete,
    Insert,
    Home,
    End,
    PageUp,
    PageDown,
    Left,
    Right,
    Up,
    Down,
    F1,
    F2,
    F3,
    F4,
    F5,
    F6,
    F7,
    F8,
    F9,
    F10,
    F11,
    F12,
    Minus,
    Equal,
    Comma,
    Period,
    Slash,
    Semicolon,
    Quote,
    BracketLeft,
    BracketRight,
    Backslash,
    Backquote,
    ContextMenu,
    D0,
    D1,
    D2,
    D3,
    D4,
    D5,
    D6,
    D7,
    D8,
    D9,
    A,
    B,
    C,
    D,
    E,
    F,
    G,
    H,
    I,
    J,
    K,
    L,
    M,
    N,
    O,
    P,
    Q,
    R,
    S,
    T,
    U,
    V,
    W,
    X,
    Y,
    Z,
    /// <summary>Goes back in a history: a mouse's side button, or a keyboard's Back key.</summary>
    Back,
    /// <summary>Goes forward in a history.</summary>
    Forward,
}

/// <summary>The keys, by what they type and by where they sit.</summary>
public static class Keys
{
    /// <summary>Returns the key typing r unshifted, KeyUnknown for others.</summary>
    public static Key ForRune(int r)
    {
        // The letters and the digits follow each other in Key.
        if (r is >= 'a' and <= 'z')
        {
            return (Key)((int)Key.A + (r - 'a'));
        }
        if (r is >= 'A' and <= 'Z')
        {
            return (Key)((int)Key.A + (r - 'A'));
        }
        if (r is >= '0' and <= '9')
        {
            return (Key)((int)Key.D0 + (r - '0'));
        }        return r switch
        {
            '-' => Key.Minus,
            '=' => Key.Equal,
            ',' => Key.Comma,
            '.' => Key.Period,
            '/' => Key.Slash,
            ';' => Key.Semicolon,
            '\'' => Key.Quote,
            '[' => Key.BracketLeft,
            ']' => Key.BracketRight,
            '\\' => Key.Backslash,
            '`' => Key.Backquote,
            ' ' => Key.Space,
            _ => Key.Unknown,
        };
    }

    // The scancodes of the letter, digit and punctuation keys of an ANSI US
    // keyboard map to the key at that position. The main block's codes are the
    // same in Linux's evdev and in XT set 1, which Windows reports.
    private static readonly Key[] ScancodeKeys = BuildScancodeKeys();

    private static Key[] BuildScancodeKeys()
    {
        var keys = new Key[54];
        void set(ushort code, Key key) => keys[code] = key;
        set(2, Key.D1); set(3, Key.D2); set(4, Key.D3); set(5, Key.D4); set(6, Key.D5);
        set(7, Key.D6); set(8, Key.D7); set(9, Key.D8); set(10, Key.D9); set(11, Key.D0);
        set(12, Key.Minus); set(13, Key.Equal);
        set(16, Key.Q); set(17, Key.W); set(18, Key.E); set(19, Key.R); set(20, Key.T);
        set(21, Key.Y); set(22, Key.U); set(23, Key.I); set(24, Key.O); set(25, Key.P);
        set(26, Key.BracketLeft); set(27, Key.BracketRight);
        set(30, Key.A); set(31, Key.S); set(32, Key.D); set(33, Key.F); set(34, Key.G);
        set(35, Key.H); set(36, Key.J); set(37, Key.K); set(38, Key.L);
        set(39, Key.Semicolon); set(40, Key.Quote); set(41, Key.Backquote); set(43, Key.Backslash);
        set(44, Key.Z); set(45, Key.X); set(46, Key.C); set(47, Key.V); set(48, Key.B);
        set(49, Key.N); set(50, Key.M);
        set(51, Key.Comma); set(52, Key.Period); set(53, Key.Slash);
        return keys;
    }

    /// <summary>Returns the key at a scancode's position on an ANSI US keyboard, whatever
    /// the layout types, or KeyUnknown for a key it does not map. A scancode is Linux's
    /// evdev code or Windows's XT set 1 code without the extended flag.</summary>
    public static Key ForScancode(ushort code)
    {
        return code < ScancodeKeys.Length ? ScancodeKeys[code] : Key.Unknown;
    }

    /// <summary>Reports whether a key press whose layout key is key may stand for its
    /// physical key: only when the layout types no US key, and a shortcut modifier is
    /// held, so that typing stays on the layout.</summary>
    public static bool ByPosition(Key key, Key physical, Modifiers mods)
    {
        return key == Key.Unknown && physical != Key.Unknown
            && (mods & (Modifiers.Ctrl | Modifiers.Alt | Modifiers.Super)) != 0;
    }
}

/// <summary>A pointer shape.</summary>
public enum Cursor : byte
{
    Default = 0,
    Pointer,
    Text,
    Move,
    ResizeEW,
    ResizeNS,
    ResizeNWSE,
    ResizeNESW,
    NotAllowed,
    Crosshair,
    Grab,
    Grabbing,
    ResizeN,
    ResizeE,
    ResizeS,
    ResizeW,
    ResizeColumn,
    ResizeRow,
    VerticalText,
    Copy,
    Alias,
    ContextMenu,
    None,
    Progress,
    Wait,
    Help,
    Cell,
    ZoomIn,
    ZoomOut,
    AllScroll,
    NoDrop,
}
