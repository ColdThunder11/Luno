// Xlib (libX11) is called through source-generated imports, without a binding
// library. The structures have the layout Xlib.h has on 64-bit Unix, where
// long and pointers are 8 bytes: every field's offset is written out, so the
// layout does not depend on the C# sizes of the platform that compiles.
// The values are checked by the layout test of Luno.Linux.Tests against
// tools/verify/xlayout.c.

using System;
using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

/// <summary>An X11 event: Xlib's XEvent union, with the fields of the event
/// types the backend reads, each at the offset Xlib.h gives it.</summary>
[StructLayout(LayoutKind.Explicit, Size = 192)]
internal struct XEvent
{
    /// <summary>The type of the event: one of <see cref="Ev"/>.</summary>
    [FieldOffset(0)] public int Type;

    /// <summary>The number of the last request the server processed.</summary>
    [FieldOffset(8)] public nuint Serial;

    /// <summary>Nonzero for an event that a client sent with XSendEvent, as a
    /// window manager sends UnmapNotify and MapNotify.</summary>
    [FieldOffset(16)] public int SendEvent;

    [FieldOffset(24)] public nint Display;

    /// <summary>The window the event is reported on: the event's window for
    /// the pointer, key, expose and property events, the owner of a
    /// SelectionRequest, and the window that UnmapNotify, MapNotify and
    /// DestroyNotify are reported on.</summary>
    [FieldOffset(32)] public nint Window;

    // KeyPress, KeyRelease, ButtonPress, ButtonRelease and MotionNotify share
    // these; CrossingNotify too, up to the coordinates.

    /// <summary>The root window the event occurred on.</summary>
    [FieldOffset(40)] public nint Root;

    [FieldOffset(48)] public nint Subwindow;

    /// <summary>When the event occurred, in the server's milliseconds.</summary>
    [FieldOffset(56)] public nint Time;

    /// <summary>The pointer in the window, in pixels.</summary>
    [FieldOffset(64)] public int X;

    [FieldOffset(68)] public int Y;

    /// <summary>The pointer relative to the root window, in pixels.</summary>
    [FieldOffset(72)] public int XRoot;

    [FieldOffset(76)] public int YRoot;

    /// <summary>The modifier and button masks of a key, button or motion event.</summary>
    [FieldOffset(80)] public uint State;

    /// <summary>The key code of a key event, or the button of a button event.</summary>
    [FieldOffset(84)] public uint Detail;

    /// <summary>MotionNotify's detail: whether more motion follows.</summary>
    [FieldOffset(84)] public byte IsHint;

    // CrossingNotify and FocusIn/FocusOut.

    /// <summary>NotifyNormal, NotifyGrab or NotifyUngrab for a crossing event.</summary>
    [FieldOffset(80)] public int Mode;

    /// <summary>What the pointer crossed for a crossing event.</summary>
    [FieldOffset(84)] public int CrossingDetail;

    [FieldOffset(92)] public int CrossingFocus;

    /// <summary>The masks of a crossing event.</summary>
    [FieldOffset(96)] public uint CrossingState;

    /// <summary>NotifyNormal, NotifyGrab or NotifyUngrab for a focus event.</summary>
    [FieldOffset(40)] public int FocusMode;

    /// <summary>The kind of FocusIn or FocusOut.</summary>
    [FieldOffset(44)] public int FocusDetail;

    // Expose.

    /// <summary>Expose's width, in pixels: the area to draw again.</summary>
    [FieldOffset(48)] public int Width;

    /// <summary>Expose's height, in pixels.</summary>
    [FieldOffset(52)] public int Height;

    /// <summary>The expose events that follow this one, for the same window.</summary>
    [FieldOffset(56)] public int Count;

    // ConfigureNotify: ConfigureWindow is the window it is reported on.

    /// <summary>The window's position, in its parent: in a window manager's frame.</summary>
    [FieldOffset(48)] public int ConfigureX;

    [FieldOffset(52)] public int ConfigureY;

    /// <summary>The window's size as it was configured, in pixels.</summary>
    [FieldOffset(56)] public int ConfigureWidth;

    [FieldOffset(60)] public int ConfigureHeight;

    /// <summary>The window that moved, was resized or was raised.</summary>
    [FieldOffset(40)] public nint ConfigureWindow;

    /// <summary>The sibling the window is placed below.</summary>
    [FieldOffset(72)] public nint AboveSibling;

    /// <summary>Whether the window is override-redirect: for ConfigureNotify
    /// and CreateNotify.</summary>
    [FieldOffset(80)] public int OverrideRedirect;

    // UnmapNotify, MapNotify, DestroyNotify: Window is the one reported on.

    /// <summary>The window that was unmapped, mapped or destroyed.</summary>
    [FieldOffset(40)] public nint ChangeWindow;

    /// <summary>Whether an UnmapNotify comes from a reparenting.</summary>
    [FieldOffset(48)] public int FromConfigure;

    // PropertyNotify.

    /// <summary>The property that changed, and of a SelectionClear the selection lost.</summary>
    [FieldOffset(40)] public nint Atom;

    /// <summary>PropertyNotify's time.</summary>
    [FieldOffset(48)] public nint PropertyTime;

    /// <summary>PropertyNewValue or PropertyDelete.</summary>
    [FieldOffset(56)] public int PropertyState;

    // SelectionRequest, to the owner of a selection: Window is the owner.

    /// <summary>The window that was asked for its selection.</summary>
    [FieldOffset(32)] public nint Owner;

    /// <summary>The window of the client asking for the selection.</summary>
    [FieldOffset(40)] public nint Requestor;

    /// <summary>The selection asked for.</summary>
    [FieldOffset(48)] public nint Selection;

    /// <summary>The type asked for.</summary>
    [FieldOffset(56)] public nint Target;

    /// <summary>The property to put the selection in: none names the one the
    /// type does.</summary>
    [FieldOffset(64)] public nint Property;

    [FieldOffset(72)] public nint SelectionTime;

    // SelectionNotify, to who asked for a selection. It has no owner, so its
    // fields stand a word sooner than a SelectionRequest's.

    /// <summary>The window of the client that asked for the selection.</summary>
    [FieldOffset(32)] public nint NotifyRequestor;

    /// <summary>The selection that was asked for.</summary>
    [FieldOffset(40)] public nint NotifySelection;

    /// <summary>The type the selection came as, or none where it could not.</summary>
    [FieldOffset(48)] public nint NotifyTarget;

    /// <summary>The property the selection was put in, or none.</summary>
    [FieldOffset(56)] public nint NotifyProperty;

    [FieldOffset(64)] public nint NotifyTime;

    // ClientMessage.

    /// <summary>The type of the message, an atom.</summary>
    [FieldOffset(40)] public nint MessageType;

    /// <summary>How the data is packed: 8, 16 or 32. A message of format 32
    /// comes as five longs all the same, on a 64-bit Xlib: it widens the
    /// five 32-bit values of the wire, and takes the low 32 bits of each long
    /// when one is sent.</summary>
    [FieldOffset(48)] public int Format;

    /// <summary>The message's data as five longs: the form to read a message
    /// of format 32 in, and to send one in.</summary>
    [FieldOffset(56)] public nint DataL0;
    [FieldOffset(64)] public nint DataL1;
    [FieldOffset(72)] public nint DataL2;
    [FieldOffset(80)] public nint DataL3;
    [FieldOffset(88)] public nint DataL4;

    // MappingNotify.

    /// <summary>MappingModifier, MappingKeyboard or MappingPointer.</summary>
    [FieldOffset(40)] public int MappingRequest;
}

/// <summary>The key event Xlib's keyboard functions take.</summary>
[StructLayout(LayoutKind.Explicit, Size = 96)]
internal struct XKeyEvent
{
    [FieldOffset(0)] public int Type;
    [FieldOffset(8)] public nuint Serial;
    [FieldOffset(16)] public int SendEvent;
    [FieldOffset(24)] public nint Display;
    [FieldOffset(32)] public nint Window;
    [FieldOffset(40)] public nint Root;
    [FieldOffset(48)] public nint Subwindow;
    [FieldOffset(56)] public nint Time;
    [FieldOffset(64)] public int X;
    [FieldOffset(68)] public int Y;
    [FieldOffset(72)] public int XRoot;
    [FieldOffset(76)] public int YRoot;
    [FieldOffset(80)] public uint State;
    [FieldOffset(84)] public uint Keycode;
    [FieldOffset(88)] public int SameScreen;
}

/// <summary>The error the server made of a request.</summary>
[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct XErrorEvent
{
    [FieldOffset(0)] public int Type;
    [FieldOffset(8)] public nint Display;
    /// <summary>The resource of the failed request, when it has one.</summary>
    [FieldOffset(16)] public nint ResourceId;
    [FieldOffset(24)] public nuint Serial;
    /// <summary>What went wrong: one of <see cref="XErrorCode"/>.</summary>
    [FieldOffset(32)] public byte ErrorCode;
    /// <summary>The major opcode of the failed request.</summary>
    [FieldOffset(33)] public byte RequestCode;
    [FieldOffset(34)] public byte MinorCode;
}

/// <summary>The attributes a window is created or changed with. Only those
/// whose bit is in the value mask are read.</summary>
[StructLayout(LayoutKind.Explicit, Size = 112)]
internal struct XSetWindowAttributes
{
    [FieldOffset(0)] public nint BackgroundPixmap;
    [FieldOffset(8)] public nuint BackgroundPixel;
    [FieldOffset(16)] public nint BorderPixmap;
    [FieldOffset(24)] public nuint BorderPixel;
    [FieldOffset(32)] public int BitGravity;
    [FieldOffset(36)] public int WinGravity;
    [FieldOffset(40)] public int BackingStore;
    [FieldOffset(48)] public nuint BackingPlanes;
    [FieldOffset(56)] public nuint BackingPixel;
    [FieldOffset(64)] public int SaveUnder;
    [FieldOffset(72)] public nint EventMask;
    [FieldOffset(80)] public nint DoNotPropagateMask;
    [FieldOffset(88)] public int OverrideRedirect;
    [FieldOffset(96)] public nint Colormap;
    [FieldOffset(104)] public nint Cursor;
}

/// <summary>A window's geometry and state, as the server keeps them.</summary>
[StructLayout(LayoutKind.Explicit, Size = 136)]
internal struct XWindowAttributes
{
    [FieldOffset(0)] public int X;
    [FieldOffset(4)] public int Y;
    [FieldOffset(8)] public int Width;
    [FieldOffset(12)] public int Height;
    [FieldOffset(16)] public int BorderWidth;
    [FieldOffset(20)] public int Depth;
    [FieldOffset(24)] public nint Visual;
    [FieldOffset(32)] public nint Root;
    [FieldOffset(40)] public int Class;
    [FieldOffset(56)] public nuint BackingPlanes;
    [FieldOffset(64)] public nuint BackingPixel;
    [FieldOffset(80)] public nint Colormap;
    [FieldOffset(92)] public int MapState;
    [FieldOffset(120)] public int OverrideRedirect;
}

/// <summary>A window's name as the window manager protocols carry it.</summary>
[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XTextProperty
{
    [FieldOffset(0)] public nint Value;
    [FieldOffset(8)] public nint Encoding;
    [FieldOffset(16)] public int Format;
    [FieldOffset(24)] public nuint Items;
}

/// <summary>A window's size hints (<c>WM_NORMAL_HINTS</c>).</summary>
[StructLayout(LayoutKind.Explicit, Size = 80)]
internal struct XSizeHints
{
    /// <summary>Which fields are set: bits of <see cref="SizeHintFlags"/>.</summary>
    [FieldOffset(0)] public nint Flags;
    [FieldOffset(24)] public int MinWidth;
    [FieldOffset(28)] public int MinHeight;
    [FieldOffset(32)] public int MaxWidth;
    [FieldOffset(36)] public int MaxHeight;
    [FieldOffset(72)] public int WinGravity;
}

/// <summary>A window's hints to the window manager (<c>WM_HINTS</c>).</summary>
[StructLayout(LayoutKind.Explicit, Size = 56)]
internal struct XWMHints
{
    [FieldOffset(0)] public nint Flags;
    [FieldOffset(8)] public int Input;
    [FieldOffset(12)] public int InitialState;
}

/// <summary>A window's resource name and class (<c>WM_CLASS</c>).</summary>
[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct XClassHint
{
    [FieldOffset(0)] public nint ResName;
    [FieldOffset(8)] public nint ResClass;
}

/// <summary>A color, for the cursor of a font.</summary>
[StructLayout(LayoutKind.Explicit, Size = 16)]
internal struct XColor
{
    [FieldOffset(0)] public nuint Pixel;
    [FieldOffset(8)] public ushort Red;
    [FieldOffset(10)] public ushort Green;
    [FieldOffset(12)] public ushort Blue;
}

/// <summary>A point, for where an input method puts its status.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct XPoint
{
    public short X, Y;
}

/// <summary>An image in the client's memory, which Xlib puts on a drawable.
/// Only the fields the backend reads are declared: the image itself is made by
/// Xlib, which fills them.</summary>
[StructLayout(LayoutKind.Explicit, Size = 136)]
internal unsafe struct XImage
{
    [FieldOffset(0)] public int Width;
    [FieldOffset(4)] public int Height;
    [FieldOffset(12)] public int Format;
    /// <summary>The pixels: for a shared memory image, the shared memory.</summary>
    [FieldOffset(16)] public byte* Data;
    [FieldOffset(24)] public int ByteOrder;
    [FieldOffset(40)] public int Depth;
    [FieldOffset(44)] public int BytesPerLine;
    [FieldOffset(48)] public int BitsPerPixel;
    /// <summary>What Xlib hangs on the image: a shared memory image keeps its segment here.</summary>
    [FieldOffset(80)] public nint ObData;
    /// <summary>XDestroyImage, which frees the image.</summary>
    [FieldOffset(96)] public delegate* unmanaged[Cdecl]<XImage*, int> Destroy;
}

internal static unsafe partial class Xlib
{
    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint XOpenDisplay(string? displayName);

    [LibraryImport("libX11.so.6")]
    internal static partial int XCloseDisplay(nint display);

    [LibraryImport("libX11.so.6")]
    internal static partial int XConnectionNumber(nint display);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDefaultScreen(nint display);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDisplayWidth(nint display, int screen);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDisplayHeight(nint display, int screen);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDisplayWidthMM(nint display, int screen);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDisplayHeightMM(nint display, int screen);

    [LibraryImport("libX11.so.6")]
    internal static partial nint XDefaultRootWindow(nint display);

    [LibraryImport("libX11.so.6")]
    internal static partial nint XDefaultVisual(nint display, int screen);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDefaultDepth(nint display, int screen);

    [LibraryImport("libX11.so.6")]
    internal static partial byte* XDisplayString(nint display);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial byte* XGetDefault(nint display, string program, string option);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int XQueryExtension(nint display, string name, int* majorOpcode, int* firstEvent, int* firstError);

    // The event loop.

    [LibraryImport("libX11.so.6")]
    internal static partial int XPending(nint display);

    [LibraryImport("libX11.so.6")]
    internal static partial int XNextEvent(nint display, out XEvent ev);

    [LibraryImport("libX11.so.6")]
    internal static partial int XFlush(nint display);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSync(nint display, int discard);

    [LibraryImport("libX11.so.6")]
    internal static partial delegate* unmanaged[Cdecl]<nint, XErrorEvent*, int> XSetErrorHandler(delegate* unmanaged[Cdecl]<nint, XErrorEvent*, int> handler);

    /// <summary>Sets what runs when the connection to the server is lost. What
    /// it returns is the previous one.</summary>
    [LibraryImport("libX11.so.6")]
    internal static partial delegate* unmanaged[Cdecl]<nint, int> XSetIOErrorHandler(delegate* unmanaged[Cdecl]<nint, int> handler);

    // Atoms and properties.

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint XInternAtom(nint display, string name, int onlyIfExists);

    [LibraryImport("libX11.so.6")]
    internal static partial byte* XGetAtomName(nint display, nint atom);

    [LibraryImport("libX11.so.6")]
    internal static partial int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, byte* data, int elements);

    /// <summary>Reads a property. The value must be freed with <see cref="XFree"/>
    /// when the call gives one.</summary>
    [LibraryImport("libX11.so.6")]
    internal static partial int XGetWindowProperty(nint display, nint window, nint property, long offset, long length, int delete, nint type, out nint actualType, out int actualFormat, out nuint items, out nuint bytesAfter, out nint value);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDeleteProperty(nint display, nint window, nint property);

    // Selections.

    [LibraryImport("libX11.so.6")]
    internal static partial nint XGetSelectionOwner(nint display, nint selection);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSetSelectionOwner(nint display, nint selection, nint owner, nint time);

    [LibraryImport("libX11.so.6")]
    internal static partial int XConvertSelection(nint display, nint selection, nint target, nint property, nint requestor, nint time);

    /// <summary>The largest request the server takes, in 32-bit words: what
    /// goes beyond in a property goes in pieces, as the INCR protocol has it.</summary>
    [LibraryImport("libX11.so.6")]
    internal static partial int XMaxRequestSize(nint display);

    // Windows.

    [LibraryImport("libX11.so.6")]
    private static partial nint XCreateWindow(nint display, nint parent, int x, int y, uint width, uint height, uint borderWidth, int depth, uint @class, nint visual, nuint valueMask, XSetWindowAttributes* attributes);

    /// <summary>Makes an input-output window with the root window's visual,
    /// or one of depth 32's for a window that shows its alpha.</summary>
    /// <remarks>XCreateWindow takes the attributes in a struct, and reads the
    /// members whose bits the value mask sets. At most two are given here, in
    /// the order of the mask's bits, lowest first; the other members stay zero.</remarks>
    internal static nint CreateWindow(nint display, nint parent, int x, int y, uint width, uint height, int depth, nint visual, nuint valueMask, nuint value0, nuint value1)
    {
        XSetWindowAttributes attributes = default;
        nuint[] values = [value0, value1];
        int given = 0;
        for (int bit = 0; bit < sizeof(long) * 8 - 1 && given < values.Length; bit++)
        {
            if ((valueMask & ((nuint)1 << bit)) == 0)
            {
                continue;
            }
            nuint value = values[given++];
            switch (bit)
            {
                case 1: attributes.BackgroundPixel = value; break;
                case 3: attributes.BorderPixel = value; break;
                case 6: attributes.BackingStore = (int)value; break;
                case 9: attributes.OverrideRedirect = (int)value; break;
                case 11: attributes.EventMask = (nint)value; break;
                case 13: attributes.Colormap = (nint)value; break;
                case 14: attributes.Cursor = (nint)value; break;
                default: throw new ArgumentOutOfRangeException(nameof(valueMask), $"XCreateWindow is given attribute {bit}, which CreateWindow does not take");
            }
        }
        return XCreateWindow(display, parent, x, y, width, height, 0, depth, WindowClass.InputOutput, visual, valueMask, &attributes);
    }

    [LibraryImport("libX11.so.6")]
    private static partial nint XCreateIC(nint im, byte* name0, nuint value0, byte* name1, nuint value1, byte* name2, nuint value2, void* end);

    /// <summary>Makes a window's input context, which tells the input method
    /// what it types into. The input style has the input method draw its own
    /// preedit and status. XCreateIC takes name and value pairs as variable
    /// arguments, and a null name to end them. At most three pairs are passed,
    /// as fixed parameters: on 64-bit Unix the caller passes an integer
    /// argument of a variable-argument function as it passes a named one
    /// (x86-64: in registers, then on the stack; AArch64: in x0-x7, then on
    /// the stack).</summary>
    internal static nint CreateInputContext(nint im, nuint style, nint window)
    {
        const int PreeditNothing = 1 << 3;
        const int StatusNothing = 1 << 10;
        fixed (byte* inputStyle = "inputStyle"u8)
        fixed (byte* clientWindow = "clientWindow"u8)
        fixed (byte* focusWindow = "focusWindow"u8)
        {
            return XCreateIC(im, inputStyle, style | PreeditNothing | StatusNothing, clientWindow, (nuint)window, focusWindow, (nuint)window, null);
        }
    }

    [LibraryImport("libX11.so.6")]
    private static partial byte* XSetICValues(nint ic, byte* name, XPoint* value, void* end);

    /// <summary>Tells an input context where its text's caret is, in pixels of
    /// its window, for the input method to put its preedit and candidates by.
    /// Returns null, or the name of the value the context did not take.</summary>
    internal static string? SetInputSpot(nint ic, XPoint spot)
    {
        fixed (byte* spotLocation = "spotLocation"u8)
        {
            byte* failed = XSetICValues(ic, spotLocation, &spot, null);
            return failed == null ? null : Marshal.PtrToStringUTF8((nint)failed);
        }
    }

    [LibraryImport("libX11.so.6")]
    internal static partial int XChangeWindowAttributes(nint display, nint window, nuint valueMask, XSetWindowAttributes* attributes);

    [LibraryImport("libX11.so.6")]
    internal static partial int XGetWindowAttributes(nint display, nint window, XWindowAttributes* attributes);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSelectInput(nint display, nint window, long eventMask);

    [LibraryImport("libX11.so.6")]
    internal static partial int XMapWindow(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    internal static partial int XUnmapWindow(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    internal static partial int XMapRaised(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    internal static partial int XDestroyWindow(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    internal static partial int XMoveResizeWindow(nint display, nint window, int x, int y, uint width, uint height);

    [LibraryImport("libX11.so.6")]
    internal static partial int XResizeWindow(nint display, nint window, uint width, uint height);

    [LibraryImport("libX11.so.6")]
    internal static partial int XMoveWindow(nint display, nint window, int x, int y);

    [LibraryImport("libX11.so.6")]
    internal static partial int XRaiseWindow(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    internal static partial int XIconifyWindow(nint display, nint window, int screen);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSetInputFocus(nint display, nint focus, int revertTo, nint time);

    [LibraryImport("libX11.so.6")]
    internal static partial int XGetInputFocus(nint display, out nint focus, out int revertTo);

    [LibraryImport("libX11.so.6")]
    internal static partial int XQueryTree(nint display, nint window, out nint root, out nint parent, out nint* children, out uint count);

    [LibraryImport("libX11.so.6")]
    internal static partial int XTranslateCoordinates(nint display, nint src, nint dest, int srcX, int srcY, out int destX, out int destY, out nint child);

    [LibraryImport("libX11.so.6")]
    internal static partial int XQueryPointer(nint display, nint window, out nint root, out nint child, out int rootX, out int rootY, out int windowX, out int windowY, out uint mask);

    [LibraryImport("libX11.so.6")]
    internal static partial int XWarpPointer(nint display, nint src, nint dest, int srcX, int srcY, uint srcWidth, uint srcHeight, int destX, int destY);

    [LibraryImport("libX11.so.6")]
    internal static partial int XGrabPointer(nint display, nint grabWindow, int ownerEvents, uint eventMask, int pointerMode, int keyboardMode, nint confineTo, nint cursor, nint time);

    [LibraryImport("libX11.so.6")]
    internal static partial int XUngrabPointer(nint display, nint time);

    // Cursors and pixmaps.

    [LibraryImport("libX11.so.6")]
    internal static partial int XDefineCursor(nint display, nint window, nint cursor);

    [LibraryImport("libX11.so.6")]
    internal static partial int XUndefineCursor(nint display, nint window);

    [LibraryImport("libX11.so.6")]
    internal static partial nint XCreateFontCursor(nint display, uint shape);

    [LibraryImport("libX11.so.6")]
    internal static partial nint XCreatePixmapCursor(nint display, nint source, nint mask, XColor* foreground, XColor* background, uint x, uint y);

    [LibraryImport("libX11.so.6")]
    internal static partial int XFreeCursor(nint display, nint cursor);

    [LibraryImport("libX11.so.6")]
    internal static partial nint XCreatePixmap(nint display, nint drawable, uint width, uint height, uint depth);

    [LibraryImport("libX11.so.6")]
    internal static partial int XFreePixmap(nint display, nint pixmap);

    // Images.

    [LibraryImport("libX11.so.6")]
    internal static partial nint XCreateGC(nint display, nint drawable, nuint valueMask, void* values);

    [LibraryImport("libX11.so.6")]
    internal static partial int XFreeGC(nint display, nint gc);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSetForeground(nint display, nint gc, nuint color);

    [LibraryImport("libX11.so.6")]
    internal static partial int XFillRectangle(nint display, nint drawable, nint gc, int x, int y, uint width, uint height);

    [LibraryImport("libX11.so.6")]
    internal static partial int XPutImage(nint display, nint drawable, nint gc, XImage* image, int srcX, int srcY, int destX, int destY, uint width, uint height);

    [LibraryImport("libX11.so.6")]
    internal static partial XImage* XCreateImage(nint display, nint visual, uint depth, int format, int offset, void* data, uint width, uint height, int bitmapPad, int bytesPerLine);

    /// <summary>Reads a drawable's pixels: an image whose data Xlib made, and
    /// frees as its destroy function runs.</summary>
    [LibraryImport("libX11.so.6")]
    internal static partial XImage* XGetImage(nint display, nint drawable, int x, int y, uint width, uint height, nuint planeMask, int format);

    // Messages to other clients.

    [LibraryImport("libX11.so.6")]
    internal static partial int XSendEvent(nint display, nint dest, int propagate, long eventMask, XEvent* ev);

    // The keyboard.

    [LibraryImport("libX11.so.6")]
    internal static partial nint XkbKeycodeToKeysym(nint display, byte keycode, int group, int level);

    [LibraryImport("libX11.so.6")]
    internal static partial byte XKeysymToKeycode(nint display, nint keysym);

    [LibraryImport("libX11.so.6")]
    internal static partial int XRefreshKeyboardMapping(XEvent* mappingEvent);

    /// <summary>The characters a key types, without an input method.</summary>
    [LibraryImport("libX11.so.6")]
    internal static partial int XLookupString(XKeyEvent* ev, byte* buffer, int size, nint* keysym, void* composeStatus);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial byte* XSetLocaleModifiers(string modifiers);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSupportsLocale();

    // Input methods.

    [LibraryImport("libX11.so.6")]
    internal static partial nint XOpenIM(nint display, nint database, byte* resName, byte* resClass);

    [LibraryImport("libX11.so.6")]
    internal static partial int XCloseIM(nint im);

    /// <summary>Whether an input method took the event, which the app must not
    /// handle then.</summary>
    [LibraryImport("libX11.so.6")]
    internal static partial int XFilterEvent(XEvent* ev, nint window);

    /// <summary>The characters a key types, through an input method, as UTF-8.</summary>
    [LibraryImport("libX11.so.6")]
    internal static partial int Xutf8LookupString(nint ic, XKeyEvent* ev, byte* buffer, int size, nint* keysym, int* status);

    [LibraryImport("libX11.so.6")]
    internal static partial void XDestroyIC(nint ic);

    [LibraryImport("libX11.so.6")]
    internal static partial void XSetICFocus(nint ic);

    [LibraryImport("libX11.so.6")]
    internal static partial void XUnsetICFocus(nint ic);

    // The window manager protocols.

    [LibraryImport("libX11.so.6")]
    internal static partial int XStringListToTextProperty(byte** list, int count, XTextProperty* textProperty);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSetWMProperties(nint display, nint window, XTextProperty* windowName, XTextProperty* iconName, byte** argv, int argc, XSizeHints* normalHints, XWMHints* wmHints, XClassHint* classHints);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSetWMProtocols(nint display, nint window, nint* protocols, int count);

    [LibraryImport("libX11.so.6")]
    internal static partial int XSetWMNormalHints(nint display, nint window, XSizeHints* hints);

    [LibraryImport("libX11.so.6")]
    internal static partial int XGetWMName(nint display, nint window, XTextProperty* windowName);

    [LibraryImport("libX11.so.6")]
    internal static partial int XFree(void* data);
}
