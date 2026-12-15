// The contract between the app and a native backend.

namespace Luno.Platform;

/// <summary>Controls whether closing the last window automatically terminates the application.</summary>
public enum AppCloseMode : byte
{
    /// <summary>Automatically calls <see cref="IBackend.Quit"/> when the last open window closes (default).</summary>
    ExitWhenLastWindowClosed = 0,
    /// <summary>Keeps the event loop alive after all windows close (e.g. tray-resident apps).</summary>
    KeepAlive = 1,
}

/// <summary>The options the backend is initialized with.</summary>
public sealed class AppOptions
{
    /// <summary>The app's name, as the system shows it.</summary>
    public string Name { get; set; } = "Luno";

    /// <summary>Controls app shutdown behavior when the last window closes.</summary>
    public AppCloseMode CloseMode { get; set; } = AppCloseMode.ExitWhenLastWindowClosed;
}

/// <summary>Receives app events from the backend. Every method runs on the
/// main thread; override the ones the app cares about.</summary>
public abstract class AppHandler
{
    /// <summary>Called once the event loop runs, before the first window opens.</summary>
    public virtual void Ready() { }

    /// <summary>Drains what the app posted to the main thread: called when a Post
    /// from another thread signaled the backend.</summary>
    public virtual void Dispatch() { }

    /// <summary>Called when the system's dark appearance changes.</summary>
    public virtual void ThemeChanged() { }

    /// <summary>Called when the display languages or the regional formats change.</summary>
    public virtual void LocaleChanged() { }

    /// <summary>Called when the displays' arrangement changes.</summary>
    public virtual void DisplaysChanged() { }

    /// <summary>Called when the session ends; true lets it.</summary>
    public virtual bool QuitRequested() => true;
}

/// <summary>The system's appearance, as the content follows it.</summary>
public interface ITheme
{
    /// <summary>Whether the system's apps are in their dark appearance.</summary>
    bool IsDark { get; }
}

/// <summary>A native backend: what a platform gives the app. Unless a method says
/// otherwise it runs on the main thread.</summary>
public interface IBackend
{
    /// <summary>Native features of the initialized backend. App adds the renderer probes.</summary>
    PlatformCapabilities Capabilities => default;

    /// <summary>The platform's name: "windows", "darwin", "linux", "js".</summary>
    string Name { get; }

    /// <summary>Prepares the platform. It runs before any other method.</summary>
    void Init(AppHandler handler, AppOptions options);

    /// <summary>Runs the event loop until Quit, on the thread that made the backend.
    /// It returns when the loop ends.</summary>
    void Run();

    /// <summary>Ends the event loop; Run returns afterwards.</summary>
    void Quit();

    /// <summary>Whether the calling thread is the one the event loop runs on.</summary>
    bool IsMainThread { get; }

    /// <summary>Wakes the event loop from any thread: AppHandler.Dispatch runs on the
    /// main thread soon after. Calls coalesce.</summary>
    void Signal();

    /// <summary>Runs an action on the main thread, from any thread.</summary>
    void Post(Action action);

    /// <summary>Creates a window.</summary>
    IWindow NewWindow(WindowOptions options, WindowHandler handler);

    /// <summary>The system's appearance.</summary>
    ITheme Theme { get; }

    /// <summary>The system clipboard.</summary>
    IClipboard Clipboard { get; }

    /// <summary>Native file open/save dialogs.</summary>
    IFileDialogs FileDialogs { get; }

    /// <summary>Native OS system notification center.</summary>
    INotificationCenter Notifications { get; }

    /// <summary>Unified Windows taskbar icon / macOS Dock icon controller.</summary>
    IAppIcon AppIcon { get; }

    /// <summary>Native OS multi-format image decoder (Windows WIC / macOS ImageIO).</summary>
    IImageDecoder ImageDecoder { get; }

    /// <summary>Creates a system tray notification icon.</summary>
    ITrayIcon CreateTrayIcon(string tooltip, Action? onClick = null, Action? onRightClick = null);

    /// <summary>Native application top menu bar (macOS <c>NSMenu</c>; no-op on platforms without a global menu bar).</summary>
    IAppMenu AppMenu => NullAppMenu.Instance;
}
