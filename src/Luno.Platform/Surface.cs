// The drawing area of a window whose content Luno draws itself.

using Luno.Core;

namespace Luno.Platform;

/// <summary>Describes the active text input caret and IME status for a surface (in DIPs).</summary>
public readonly struct TextInputState(bool active, Rect caret, bool secure = false)
{
    public readonly bool Active = active;
    public readonly Rect Caret = caret;
    public readonly bool Secure = secure;

    public static readonly TextInputState Inactive = new(false, default, false);
}

/// <summary>The native objects a GPU renderer draws into.</summary>
public struct SurfaceNative
{
    /// <summary>On Windows, the surface's window (HWND).</summary>
    public nint Hwnd;

    /// <summary>On Windows, whether the window's frames show through a compositor with
    /// their alpha, where GDI cannot draw.</summary>
    public bool Composed;

    /// <summary>On macOS, the surface's CAMetalLayer pointer.</summary>
    public nint MetalLayer;

    /// <summary>On macOS, the surface's NSView pointer.</summary>
    public nint NsView;

    /// <summary>On Linux, the X11 display the surface's window is on.</summary>
    public nint XlibDisplay;

    /// <summary>On Linux, the surface's X11 window.</summary>
    public nint XlibWindow;
}

/// <summary>The size of a surface, in DIPs, and how many device pixels a DIP is.</summary>
public readonly struct SurfaceSize(double width, double height, double scale)
{
    /// <summary>The width in DIPs.</summary>
    public readonly double Width = width;

    /// <summary>The height in DIPs.</summary>
    public readonly double Height = height;

    /// <summary>Device pixels per DIP: 1 at 100% scaling.</summary>
    public readonly double Scale = scale;
}

/// <summary>The drawing area of a window that shows content Luno draws itself.
/// Its methods run on the main thread, and none of them blocks: a frame is
/// asked for and delivered as an event, whatever the platform's event loop is.</summary>
public interface ISurface : IDisposable
{
    /// <summary>The native objects a GPU renderer draws into, which it takes before
    /// making one: a surface that shows frames drawn in memory through those objects
    /// lets go of them then.</summary>
    SurfaceNative Native { get; }

    /// <summary>Start a native copy drag during a pointer move, when supported.</summary>
    bool BeginFileDrag(IReadOnlyList<string> paths) => false;

    /// <summary>The size of the drawing area in DIPs and how many device pixels a DIP is.</summary>
    SurfaceSize Size();

    /// <summary>Asks for a Frame event at the next opportunity to draw: the next display
    /// refresh, or a paint message. Requests made before it comes coalesce.</summary>
    void RequestFrame();

    /// <summary>How many times a second the display showing the surface refreshes, at
    /// most; 0 when unknown.</summary>
    double RefreshRate();

    /// <summary>Shows a frame drawn in memory: premultiplied BGRA rows of stride bytes,
    /// width × height device pixels. It is called while handling a Frame event.</summary>
    void PresentPixels(ReadOnlySpan<byte> pixels, int stride, int width, int height);

    /// <summary>Notifies the surface that a GPU renderer has presented a frame,
    /// allowing an initially cloaked window to reveal immediately without flashing.</summary>
    void MarkPresented();

    /// <summary>Enables or disables the system IME and positions its composition/candidate window at the caret.</summary>
    void SetTextInput(in TextInputState state);

    /// <summary>Sets the pointer cursor shape shown over this surface.</summary>
    void SetCursor(Cursor cursor);

    /// <summary>Attaches or detaches the live semantic accessibility tree for native OS assistive technologies.</summary>
    void SetAccessibility(IAccessibilityTree? tree) { }
}
