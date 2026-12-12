// The constants of Xlib.h, Xutil.h, cursorfont.h and keysymdef.h that the
// backend uses.

namespace Luno.Linux.Interop;

/// <summary>The types of X11 events.</summary>
internal static class Ev
{
    public const int KeyPress = 2;
    public const int KeyRelease = 3;
    public const int ButtonPress = 4;
    public const int ButtonRelease = 5;
    public const int MotionNotify = 6;
    public const int EnterNotify = 7;
    public const int LeaveNotify = 8;
    public const int FocusIn = 9;
    public const int FocusOut = 10;
    public const int KeymapNotify = 11;
    public const int Expose = 12;
    public const int VisibilityNotify = 15;
    public const int DestroyNotify = 17;
    public const int UnmapNotify = 18;
    public const int MapNotify = 19;
    public const int ReparentNotify = 21;
    public const int ConfigureNotify = 22;
    public const int PropertyNotify = 28;
    public const int SelectionClear = 29;
    public const int SelectionRequest = 30;
    public const int SelectionNotify = 31;
    public const int ClientMessage = 33;
    public const int MappingNotify = 34;
}

/// <summary>What a client asks to be told of, for a window: bits for
/// XSelectInput and for XChangeWindowAttributes' event mask.</summary>
internal static class EventMask
{
    public const long KeyPress = 1 << 0;
    public const long KeyRelease = 1 << 1;
    public const long ButtonPress = 1 << 2;
    public const long ButtonRelease = 1 << 3;
    public const long EnterWindow = 1 << 4;
    public const long LeaveWindow = 1 << 5;
    public const long PointerMotion = 1 << 6;
    public const long ButtonMotion = 1 << 13;
    public const long Exposure = 1 << 15;
    public const long VisibilityChange = 1 << 16;
    public const long StructureNotify = 1 << 17;
    public const long SubstructureNotify = 1 << 19;
    public const long SubstructureRedirect = 1 << 20;
    public const long FocusChange = 1 << 21;
    public const long PropertyChange = 1 << 22;

    /// <summary>What a client that is no window manager sends its protocol
    /// messages with: the window manager asks for them on the root window.</summary>
    public const long ToWindowManager = SubstructureNotify | SubstructureRedirect;
}

/// <summary>Which attributes of <see cref="XSetWindowAttributes"/> a value mask
/// names.</summary>
internal static class Cw
{
    public const nuint BackPixel = 1 << 1;
    public const nuint BorderPixel = 1 << 3;
    public const nuint BackingStore = 1 << 6;
    public const nuint OverrideRedirect = 1 << 9;
    public const nuint EventMask = 1 << 11;
    public const nuint Colormap = 1 << 13;
    public const nuint Cursor = 1 << 14;
}

/// <summary>The modifiers and buttons held during a key or pointer event.</summary>
internal static class InputState
{
    public const uint Shift = 1 << 0;
    public const uint Lock = 1 << 1;
    public const uint Control = 1 << 2;
    public const uint Mod1 = 1 << 3;
    public const uint Mod2 = 1 << 4; // Num Lock, on the layouts that have it
    public const uint Mod4 = 1 << 6;
    public const uint Button1 = 1 << 8;
    public const uint Button2 = 1 << 9;
    public const uint Button3 = 1 << 10;
    public const uint ButtonMask = Button1 | Button2 | Button3;
}

/// <summary>Predefined atoms.</summary>
internal static class Xa
{
    public const nint Primary = 1;
    public const nint Atom = 4;
    public const nint Cardinal = 6;
    public const nint Pixmap = 20;
    public const nint String = 31;
    public const nint Window = 33;
}

/// <summary>How XChangeProperty combines its data with the property's.</summary>
internal static class PropMode
{
    public const int Replace = 0;
}

/// <summary>The map state of a window, as <see cref="XWindowAttributes"/> reports it.</summary>
internal static class MapState
{
    public const int Unmapped = 0;
    public const int Unviewable = 1;
    public const int Viewable = 2;
}

/// <summary>Why a pointer or the keyboard crossed a window: the modes of
/// crossing and focus events.</summary>
internal static class NotifyMode
{
    public const int Normal = 0;
    public const int Grab = 1;
    public const int Ungrab = 2;
}

/// <summary>What a crossing or focus event says: the kind of crossing.</summary>
internal static class NotifyDetail
{
    public const int Inferior = 2;
    public const int Nonlinear = 3;
}

/// <summary>What XGrabPointer and XGrabKeyboard do with the events of other clients.</summary>
internal static class GrabMode
{
    public const int Sync = 0;
    public const int Async = 1;
}

/// <summary>The image formats of XGetImage and XCreateImage.</summary>
internal static class ImageFormat
{
    public const int XYBitmap = 0;
    public const int XYPixmap = 1;
    public const int ZPixmap = 2;
}

/// <summary>What a lookup of a key's characters found.</summary>
internal static class Lookup
{
    public const int BufferOverflow = -1;
    public const int None = 1;
    public const int Chars = 2;
    public const int KeySym = 3;
    public const int Both = 4;
}

/// <summary>What went wrong with a request, as an <see cref="XErrorEvent"/> reports it.</summary>
internal static class XErrorCode
{
    public const byte Request = 1;
    public const byte Value = 2;
    public const byte Window = 3;
    public const byte Pixmap = 4;
    public const byte Atom = 5;
    public const byte Cursor = 6;
    public const byte Font = 7;
    public const byte Match = 8;
    public const byte Drawable = 9;
    public const byte Access = 10;
    public const byte Alloc = 11;
    public const byte Color = 12;
    public const byte GC = 13;
    public const byte IDChoice = 14;
    public const byte Name = 15;
}

/// <summary>What <see cref="XEvent.MappingRequest"/> says changed.</summary>
internal static class Mapping
{
    public const int Modifier = 0;
    public const int Keyboard = 1;
    public const int Pointer = 2;
}

/// <summary>Which of a window's size hints are set.</summary>
internal static class SizeHintFlags
{
    public const nint USPosition = 1 << 0;
    public const nint USSize = 1 << 1;
    public const nint PMinSize = 1 << 3;
    public const nint PMaxSize = 1 << 4;
    public const nint PWinGravity = 1 << 9;
}

/// <summary>Which of a window's manager hints are set.</summary>
internal static class WmHintFlags
{
    public const nint Input = 1 << 0;
    public const nint State = 1 << 1;
}

/// <summary>A window's state, as its WM_STATE property reports it.</summary>
internal static class WmState
{
    public const int Withdrawn = 0;
    public const int Normal = 1;
    public const int Iconic = 3;
}

/// <summary>Where the keyboard goes when a window's focus is taken away.</summary>
internal static class RevertTo
{
    public const int PointerRoot = 1;
}

/// <summary>Window gravity: where a window goes relative to its frame.</summary>
internal static class Gravity
{
    public const int NorthWest = 1;
}

/// <summary>The window classes of XCreateWindow.</summary>
internal static class WindowClass
{
    public const uint InputOutput = 1;
    public const uint InputOnly = 2;
}

/// <summary>The backing store modes of a window.</summary>
internal static class BackingStore
{
    public const int NotUseful = 0;
    public const int WhenMapped = 1;
}

/// <summary>The glyphs of the cursor font, for XCreateFontCursor: what
/// libXcursor's cursors fall back to.</summary>
internal static class CursorFont
{
    public const uint XCursor = 0;
    public const uint BottomLeftCorner = 12;
    public const uint BottomRightCorner = 14;
    public const uint BottomSide = 16;
    public const uint Crosshair = 34;
    public const uint Fleur = 52;
    public const uint Hand1 = 58;
    public const uint Hand2 = 60;
    public const uint LeftPtr = 68;
    public const uint LeftSide = 70;
    public const uint Pirate = 88;
    public const uint Plus = 90;
    public const uint QuestionArrow = 92;
    public const uint RightSide = 96;
    public const uint SbHDoubleArrow = 108;
    public const uint SbVDoubleArrow = 116;
    public const uint Sizing = 120;
    public const uint TopLeftCorner = 134;
    public const uint TopRightCorner = 136;
    public const uint TopSide = 138;
    public const uint Watch = 150;
    public const uint XTerm = 152;
}

/// <summary>The key codes of the wheel: button events that scroll.</summary>
internal static class Wheel
{
    public const uint Up = 4;
    public const uint Down = 5;
    public const uint Left = 6;
    public const uint Right = 7;
    /// <summary>What a wheel notch scrolls, in DIPs, as a notch scrolls on Windows.</summary>
    public const double Step = 48.0;
}

/// <summary>The keysyms the key map tells from the others: X11's keysymdef.h.</summary>
internal static class Ks
{
    public const nint BackSpace = 0xff08;
    public const nint Tab = 0xff09;
    public const nint Return = 0xff0d;
    public const nint Escape = 0xff1b;
    public const nint Delete = 0xffff;
    public const nint Home = 0xff50;
    public const nint Left = 0xff51;
    public const nint Up = 0xff52;
    public const nint Right = 0xff53;
    public const nint Down = 0xff54;
    public const nint Prior = 0xff55;
    public const nint Next = 0xff56;
    public const nint End = 0xff57;
    public const nint Insert = 0xff63;
    public const nint Execute = 0xff62;
    public const nint Help = 0xff6a;
    public const nint Menu = 0xff67;
    public const nint F1 = 0xffbe;
    public const nint F12 = 0xffc9;
    public const nint NumLock = 0xff7f;
    public const nint ModeSwitch = 0xff7e;

    public const nint KpEnter = 0xff8d;
    public const nint KpHome = 0xff95;
    public const nint KpLeft = 0xff96;
    public const nint KpUp = 0xff97;
    public const nint KpRight = 0xff98;
    public const nint KpDown = 0xff99;
    public const nint KpPrior = 0xff9a;
    public const nint KpNext = 0xff9b;
    public const nint KpEnd = 0xff9c;
    public const nint KpInsert = 0xff9e;
    public const nint KpDelete = 0xff9f;
    public const nint KpDivide = 0xffaf;
    public const nint KpMultiply = 0xffaa;
    public const nint KpSubtract = 0xffad;
    public const nint KpAdd = 0xffab;
    public const nint KpDecimal = 0xffae;
    public const nint Kp0 = 0xffb0;
    public const nint Kp9 = 0xffb9;

    public const nint ShiftL = 0xffe1;
    public const nint ShiftR = 0xffe2;
    public const nint ControlL = 0xffe3;
    public const nint ControlR = 0xffe4;
    public const nint CapsLock = 0xffe5;
    public const nint ShiftLock = 0xffe6;
    public const nint MetaL = 0xffe7;
    public const nint MetaR = 0xffe8;
    public const nint AltL = 0xffe9;
    public const nint AltR = 0xffea;
    public const nint SuperL = 0xffeb;
    public const nint SuperR = 0xffec;
    public const nint HyperL = 0xffed;
    public const nint HyperR = 0xffee;

    /// <summary>The first of the dead keys (dead grave), which type nothing on their own.</summary>
    public const nint DeadFirst = 0xfe50;
    public const nint DeadLast = 0xfe7f;
    public const nint IsoLock = 0xfe01;
    public const nint IsoLevel3Shift = 0xfe03;
    public const nint IsoLevel5Shift = 0xfe11;

    public const nint BrowserBack = 0x1008ff26;
    public const nint BrowserForward = 0x1008ff27;
}
