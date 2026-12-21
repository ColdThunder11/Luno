// A window of the app, and the options that create it.

namespace Luno.Platform;

/// <summary>A rectangle in DIPs, in the coordinates of the screen or of a window.</summary>
public struct DipRect(double x, double y, double width, double height)
{
    /// <summary>The left edge.</summary>
    public double X = x;

    /// <summary>The top edge.</summary>
    public double Y = y;

    /// <summary>The width.</summary>
    public double Width = width;

    /// <summary>The height.</summary>
    public double Height = height;
}

/// <summary>A size in DIPs.</summary>
public struct DipSize(double width, double height)
{
    /// <summary>The width.</summary>
    public double Width = width;

    /// <summary>The height.</summary>
    public double Height = height;
}

/// <summary>The options a window is created with.</summary>
public sealed class WindowOptions
{
    /// <summary>The window's title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The window's position and size, in DIPs.</summary>
    public int X { get; set; }

    /// <inheritdoc cref="X"/>
    public int Y { get; set; }

    /// <inheritdoc cref="X"/>
    public int Width { get; set; } = 800;

    /// <inheritdoc cref="X"/>
    public int Height { get; set; } = 600;

    /// <summary>Centers the window on the primary display instead of placing it at X, Y.</summary>
    public bool Center { get; set; }

    /// <summary>Width and Height are the content's, not the frame's.</summary>
    public bool UseContentSize { get; set; } = true;

    /// <summary>The smallest the user can make the window; zero is no limit.</summary>
    public DipSize MinSize { get; set; }

    /// <summary>The largest the user can make the window; zero is no limit.</summary>
    public DipSize MaxSize { get; set; }

    /// <summary>Whether the user can resize the window.</summary>
    public bool Resizable { get; set; } = true;

    /// <summary>Whether the user can move the window.</summary>
    public bool Movable { get; set; } = true;

    /// <summary>Whether the window has a minimize box.</summary>
    public bool Minimizable { get; set; } = true;

    /// <summary>Whether the window has a maximize box.</summary>
    public bool Maximizable { get; set; } = true;

    /// <summary>Whether the window has a close box, and closes on Alt+F4.</summary>
    public bool Closable { get; set; } = true;

    /// <summary>Whether the window can take the keyboard focus.</summary>
    public bool Focusable { get; set; } = true;

    /// <summary>Whether the window stays above those of other apps.</summary>
    public bool AlwaysOnTop { get; set; }

    /// <summary>Opens the window full screen.</summary>
    public bool FullScreen { get; set; }

    /// <summary>Opens the window maximized.</summary>
    public bool Maximized { get; set; }

    /// <summary>Whether the window has no system frame, so its content draws all it shows.</summary>
    public bool Frameless { get; set; }

    /// <summary>Creates the window with a Surface that Luno draws into (true by default).</summary>
    public bool Surface { get; set; } = true;
}

/// <summary>A native window.</summary>
public interface IWindow : IDisposable
{
    /// <summary>The platform's handle of the window: an HWND on Windows.</summary>
    nint Handle { get; }

    /// <summary>The drawing surface of a window created with <see cref="WindowOptions.Surface"/>;
    /// null when created without a surface.</summary>
    ISurface? Surface { get; }

    /// <summary>The window's title.</summary>
    string Title { get; set; }

    /// <summary>Whether the window is shown.</summary>
    bool IsVisible { get; }

    /// <summary>Shows the window and activates it.</summary>
    void Show();

    /// <summary>Shows the window without activating it.</summary>
    void ShowInactive();

    /// <summary>Hides the window.</summary>
    void Hide();

    /// <summary>Closes the window, as its close box does.</summary>
    void Close();

    /// <summary>Brings the window to the front and gives it the keyboard.</summary>
    void Activate();

    /// <summary>The window's rectangle on the screen, in DIPs.</summary>
    DipRect Bounds { get; set; }

    /// <summary>The size of the window's content area, in DIPs.</summary>
    DipSize ContentSize { get; set; }

    /// <summary>The smallest content size the user can resize the window to, in DIPs; zero means no limit.</summary>
    DipSize MinSize { get; set; }

    /// <summary>Whether the user can resize the window.</summary>
    bool IsResizable { get; }

    /// <summary>Whether the window is minimized.</summary>
    bool IsMinimized { get; }

    /// <summary>Whether the window is maximized.</summary>
    bool IsMaximized { get; }

    /// <summary>Starts a native OS window drag move (for frameless custom titlebars).</summary>
    void BeginDragMove();

    /// <summary>Minimizes the window.</summary>
    void Minimize();

    /// <summary>Toggles between maximized and restored states.</summary>
    void ToggleMaximize();
}

/// <summary>Receives window events from the backend. Every method runs on the
/// main thread; override the ones the app cares about.</summary>
public abstract class WindowHandler
{
    /// <summary>Called when the user tries to close the window; false vetoes it.</summary>
    public virtual bool ShouldClose() => true;

    /// <summary>Called after the native window has been destroyed.</summary>
    public virtual void Closed() { }

    /// <summary>Called when the window gains the keyboard.</summary>
    public virtual void Focused() { }

    /// <summary>Called when the window loses the keyboard.</summary>
    public virtual void Blurred() { }

    /// <summary>Called after the window changed size or state.</summary>
    public virtual void Resized() { }

    /// <summary>Called after the window moved.</summary>
    public virtual void Moved() { }

    /// <summary>Called when the window was minimized.</summary>
    public virtual void Minimized() { }

    /// <summary>Called when the window came back from minimized.</summary>
    public virtual void Restored() { }

    /// <summary>Called when the window was maximized.</summary>
    public virtual void Maximized() { }

    /// <summary>Called when the window came back from maximized.</summary>
    public virtual void Unmaximized() { }

    /// <summary>Called when the user drops files from the OS file manager onto the window.</summary>
    public virtual void FilesDropped(string[] paths) { }

    public virtual void FilesDropped(string[] paths, double x, double y) => FilesDropped(paths);

    /// <summary>Delivers input on the window's surface, and changes of it. It returns
    /// false for most events; for a paced Frame it returns true when the content will
    /// draw the frame later, which tells the backend that the refreshes go on.</summary>
    public virtual bool SurfaceEvent(SurfaceEvent e) => false;
}
