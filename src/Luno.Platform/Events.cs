// Ported from MyGo (MIT), internal/platform/surface.go: the events a
// Surface delivers to the content that draws in it.

namespace Luno.Platform;

/// <summary>The kind of a <see cref="SurfaceEvent"/>.</summary>
public enum SurfaceEventKind : byte
{
    /// <summary>Asks the content to draw a frame now.</summary>
    Frame,
    /// <summary>Reports a new Size; a frame follows.</summary>
    Resize,
    /// <summary>Reports the pointer at X, Y.</summary>
    PointerMove,
    /// <summary>Reports Button pressed at X, Y; Clicks counts quick successive presses.</summary>
    PointerDown,
    /// <summary>Reports Button released at X, Y.</summary>
    PointerUp,
    /// <summary>Reports that the system ended the pointer's press without a release: every
    /// button held is let go of, and no PointerUp follows for them.</summary>
    PointerCancel,
    /// <summary>Reports the pointer left the surface.</summary>
    PointerLeave,
    /// <summary>Scrolls by DX, DY DIPs at X, Y: positive DY moves the view down the content.</summary>
    PointerScroll,
    /// <summary>Zooms by Scale at X, Y, as pinching a touchpad does: 2 shows the content
    /// twice as large as it was.</summary>
    PointerZoom,
    /// <summary>Reports Key with Mods.</summary>
    KeyPressed,
    /// <summary>Reports Key released, with Mods.</summary>
    KeyReleased,
    /// <summary>Reports the modifier keys held, Mods, as one of them goes down or up on its own.</summary>
    ModifiersChanged,
    /// <summary>Inserts Text, typed or committed by an input method.</summary>
    TextInput,
    /// <summary>Shows Text as the input method's composition, its caret at rune Caret; an
    /// empty Text ends the composition.</summary>
    TextComposition,
    /// <summary>Reports the surface gaining the keyboard.</summary>
    Focus,
    /// <summary>Reports the surface losing the keyboard.</summary>
    Blur,
    /// <summary>Reports that some of a minimized surface shows again.</summary>
    Shown,
    /// <summary>Reports that none of a surface shows any more.</summary>
    Hidden,
}

/// <summary>The kind of device of a pointer event.</summary>
public enum PointerKind : byte
{
    /// <summary>A mouse, or a touchpad, which moves the pointer as one does.</summary>
    Mouse,
    /// <summary>A pen on a tablet or a screen, its eraser too.</summary>
    Pen,
    /// <summary>A finger on a touchscreen.</summary>
    Touch,
}

/// <summary>The modifier keys held during an event.</summary>
[Flags]
public enum Modifiers : byte
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Alt = 4,
    /// <summary>Command on macOS and the Windows key elsewhere.</summary>
    Super = 8,
}

/// <summary>What the content did with a key it was given, where the backend asks.</summary>
public enum KeyHandling : byte
{
    /// <summary>The content said nothing about the key.</summary>
    Unspecified,
    /// <summary>An element acted on it, so the system leaves the key alone.</summary>
    Handled,
    /// <summary>A text input kept it to type.</summary>
    Typed,
}

/// <summary>Input on a Surface, or a change of it. A backend hands the content an event
/// that is valid only during the call that delivers it.</summary>
public sealed class SurfaceEvent
{
    /// <summary>The kind of the event.</summary>
    public SurfaceEventKind Kind;

    /// <summary>X and Y locate the pointer in DIPs relative to the surface.</summary>
    public double X, Y;

    /// <summary>0 for the primary button, 1 the secondary, 2 the middle.</summary>
    public int Button;

    /// <summary>Counts quick successive presses (2 for a double click), by the system's
    /// double-click settings. A release may leave it 0, for its press's.</summary>
    public int Clicks;

    /// <summary>Scroll distances in DIPs.</summary>
    public double DX, DY;

    /// <summary>Marks touchpads and other devices that scroll by pixels rather than by lines.</summary>
    public bool Precise;

    /// <summary>Marks scrolling that continues after the fingers leave a touchpad.</summary>
    public bool Momentum;

    /// <summary>PointerZoom's zoom factor.</summary>
    public double Scale;

    /// <summary>The device of PointerMove, PointerDown and PointerUp.</summary>
    public PointerKind Pointer;

    /// <summary>How hard a pen or a finger presses, from 0 to 1, where the device tells it.</summary>
    public double Pressure;

    /// <summary>The key of KeyPressed and KeyReleased.</summary>
    public Key Key;

    /// <summary>The key by its position on an ANSI US keyboard, whatever the active layout
    /// types; KeyUnknown where the backend does not report it.</summary>
    public Key PhysicalKey;

    /// <summary>The modifier keys held.</summary>
    public Modifiers Mods;

    /// <summary>Marks an auto-repeat of KeyPressed.</summary>
    public bool Repeat;

    /// <summary>What the content did with a key, where the backend asks: the handler sets it.</summary>
    public KeyHandling Handled;

    /// <summary>TextInput's text, or TextComposition's composition.</summary>
    public string Text = string.Empty;

    /// <summary>The rune the input method's composition caret is at.</summary>
    public int Caret;

    /// <summary>The composition replaces the runes From to To instead of the selection.</summary>
    public bool Replace;

    /// <summary>The ends, in runes, of the range a composition replaces.</summary>
    public int From, To;

    /// <summary>Marks a SurfaceFrame of frames following each other at the display's
    /// refreshes: the content may draw it later, which it tells by returning true from
    /// the handler.</summary>
    public bool Paced;

    /// <summary>Clears every field to its zero value.</summary>
    public void Reset()
    {
        Kind = 0;
        X = 0;
        Y = 0;
        Button = 0;
        Clicks = 0;
        DX = 0;
        DY = 0;
        Precise = false;
        Momentum = false;
        Scale = 0;
        Pointer = 0;
        Pressure = 0;
        Key = 0;
        PhysicalKey = 0;
        Mods = 0;
        Repeat = false;
        Handled = 0;
        Text = string.Empty;
        Caret = 0;
        Replace = false;
        From = 0;
        To = 0;
        Paced = false;
    }
}
