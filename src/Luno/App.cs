// The app's entry point: the platform's backend, started once.

using Luno.Platform;

namespace Luno;

/// <summary>The app: the platform's backend behind the platform-independent
/// API of Luno.Platform. Unless a method says otherwise it runs on the main
/// thread.</summary>
public static class App
{
    private static readonly object BackendGate = new();
    private static IBackend? _backend;

    /// <summary>Makes the backend: the platform's own, unless the app sets
    /// another here before the backend is first used.</summary>
    public static Func<IBackend> BackendFactory { get; set; } = DefaultBackend;

    /// <summary>The backend, made on the thread that first asks for it: the
    /// main thread, whose event loop it needs.</summary>
    public static IBackend Backend
    {
        get
        {
            if (_backend is { } existing) return existing;
            lock (BackendGate)
            {
                return _backend ??= BackendFactory!();
            }
        }
    }

    /// <summary>
    /// Temporarily replaces the active <see cref="IBackend"/> (for headless E2E tests),
    /// restoring the previous backend when the returned scope is disposed.
    /// </summary>
    public static IDisposable UseBackend(IBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        IBackend? prevBackend;
        Func<IBackend> prevFactory;
        ITrayIcon? prevTray;
        lock (BackendGate)
        {
            prevBackend = _backend;
            prevFactory = BackendFactory;
            prevTray = Tray;
            _backend = backend;
            BackendFactory = () => backend;
            Tray = null;
        }
        return new BackendScope(prevBackend, prevFactory, prevTray);
    }

    private sealed class BackendScope(IBackend? prevBackend, Func<IBackend> prevFactory, ITrayIcon? prevTray) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (BackendGate)
            {
                _backend = prevBackend;
                BackendFactory = prevFactory;
                Tray = prevTray;
            }
        }
    }

    /// <summary>Query on the main thread from OnReady onwards. Device probes
    /// are cached. Desktop services are sampled on each call.</summary>
    public static PlatformCapabilities Capabilities
    {
        get
        {
            var features = Backend.Capabilities;
            return Backend switch
            {
#if LUNO_MACOS
                MacOS.MacOSBackend => features with { Metal = _metalAvailable ??= Metal.MetalDevice.IsAvailable() },
#endif
#if LUNO_WINDOWS
                Windows.WindowsBackend => features with
                {
                    D3D11 = _d3d11Available ??= D3D11.D3D11Device.IsAvailable(),
                    Vulkan = _vulkanAvailable ??= Vulkan.VulkanStatus.IsAvailable(),
                },
#endif
#if LUNO_LINUX
                Linux.LinuxBackend => features with { Vulkan = _vulkanAvailable ??= Vulkan.VulkanStatus.IsAvailable() },
#endif
                _ => features,
            };
        }
    }

#if LUNO_MACOS
    private static bool? _metalAvailable;
#endif
#if LUNO_WINDOWS
    private static bool? _d3d11Available;
#endif
#if LUNO_WINDOWS || LUNO_LINUX
    private static bool? _vulkanAvailable;
#endif

    /// <summary>Whether the calling thread is the one the event loop runs on.</summary>
    public static bool IsMainThread => Backend.IsMainThread;

    /// <summary>The system's appearance.</summary>
    public static ITheme Theme => Backend.Theme;

    /// <summary>The system clipboard.</summary>
    public static IClipboard Clipboard => Backend.Clipboard;

    /// <summary>Native open/save file dialogs.</summary>
    public static IFileDialogs FileDialogs => Backend.FileDialogs;

    /// <summary>Native OS system notification center.</summary>
    public static INotificationCenter Notifications => Backend.Notifications;

    /// <summary>Unified Windows taskbar button / macOS Dock icon controller.</summary>
    public static IAppIcon Icon => Backend.AppIcon;

    /// <summary>Primary background-resident system tray icon (Windows, Linux) / top menu-bar icon (macOS), when configured via <see cref="AppBuilder.Tray"/>.</summary>
    public static ITrayIcon? Tray { get; internal set; }

    /// <summary>Native application top menu bar (macOS <c>NSMenu</c>).</summary>
    public static IAppMenu Menu => Backend.AppMenu;

    /// <summary>Zero-dependency native OS image decoder (Windows WIC / macOS ImageIO; on Linux Luno's own PNG decoder with the desktop's gdk-pixbuf).</summary>
    public static IImageDecoder ImageDecoder => Backend.ImageDecoder;

    /// <summary>Decodes encoded image bytes (PNG, JPEG, WebP, GIF, BMP, ICO, TIFF) via the OS native codec.</summary>
    public static Scene.Image DecodeImage(ReadOnlySpan<byte> bytes)
    {
        DecodedImage d = ImageDecoder.Decode(bytes);
        return new Scene.Image { W = d.Width, H = d.Height, Pix = d.PremulRgba };
    }

    /// <summary>Loads and decodes an image file from disk via the OS native codec.</summary>
    public static Scene.Image LoadImage(string path)
    {
        DecodedImage d = ImageDecoder.DecodeFile(path);
        return new Scene.Image { W = d.Width, H = d.Height, Pix = d.PremulRgba };
    }

    /// <summary>Convenience helper that sends a native OS system notification.</summary>
    public static bool Notify(string title, string body, NotificationIcon icon = NotificationIcon.Info, bool silent = false, string? id = null) =>
        Notifications.Show(new Notification(id ?? Guid.NewGuid().ToString("N"), title, body, icon, silent));

    /// <summary>Creates a system tray notification icon.</summary>
    public static ITrayIcon CreateTrayIcon(string tooltip, Action? onClick = null, Action? onRightClick = null) =>
        Backend.CreateTrayIcon(tooltip, onClick, onRightClick);

    /// <summary>Prepares the platform, then runs the event loop until the app
    /// quits. A handler's exception ends the loop and is thrown here. Do not
    /// rely on Run returning at exit: a platform whose loop is not blocking
    /// returns at once.</summary>
    public static void Run(AppHandler handler, AppOptions? options = null)
    {
        IBackend backend = Backend;
        try
        {
            backend.Init(handler, options ?? new AppOptions());
        }
        catch
        {
            (backend as IDisposable)?.Dispose();
            throw;
        }

        // Allow Ctrl+C (e.g. under `dotnet run`) and SIGTERM to exit the UI event loop cleanly.
        int cancelCount = 0;
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            if (Interlocked.Exchange(ref cancelCount, 1) == 0)
            {
                e.Cancel = true;
                backend.Quit();
            }
        };
        Console.CancelKeyPress += onCancel;
        IDisposable? sigTerm = null;
        try
        {
            if (!OperatingSystem.IsBrowser())
            {
                sigTerm = System.Runtime.InteropServices.PosixSignalRegistration.Create(
                    System.Runtime.InteropServices.PosixSignal.SIGTERM,
                    ctx =>
                    {
                        ctx.Cancel = true;
                        backend.Quit();
                    });
            }
        }
        catch
        {
            // Ignore environments where POSIX signal registration is unavailable.
        }

        try
        {
            // A blocking backend disposes itself when Run finishes; a non-blocking
            // backend (such as browser WebAssembly) returns immediately and stays alive.
            backend.Run();
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            sigTerm?.Dispose();
        }
    }

    /// <summary>Ends the event loop.</summary>
    public static void Quit() => Backend.Quit();

    /// <summary>Wakes the event loop from any thread: AppHandler.Dispatch
    /// runs on the main thread soon after.</summary>
    public static void Signal() => Backend.Signal();

    /// <summary>Runs an action on the main thread, from any thread.</summary>
    public static void Post(Action action) => Backend.Post(action);

    /// <summary>Creates a window.</summary>
    public static IWindow NewWindow(WindowOptions options, WindowHandler handler) => Backend.NewWindow(options, handler);

    private static IBackend DefaultBackend()
    {
        string? headless = Environment.GetEnvironmentVariable("LUNO_HEADLESS");
        if (string.Equals(headless, "1", StringComparison.Ordinal)
            || string.Equals(headless, "true", StringComparison.OrdinalIgnoreCase))
        {
            double scale = 1.0;
            if (double.TryParse(Environment.GetEnvironmentVariable("LUNO_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out double parsed) && parsed > 0)
            {
                scale = parsed;
            }
            return new HeadlessBackend(defaultScale: scale, darkTheme: true, nonBlockingRun: false);
        }
#if LUNO_WINDOWS
        if (OperatingSystem.IsWindows())
        {
            return new Luno.Windows.WindowsBackend();
        }
#endif
#if LUNO_MACOS
        if (OperatingSystem.IsMacOS())
        {
            return new Luno.MacOS.MacOSBackend();
        }
#endif
#if LUNO_LINUX
        if (OperatingSystem.IsLinux())
        {
            return new Luno.Linux.LinuxBackend();
        }
#endif
        throw new PlatformNotSupportedException("luno: no backend for this platform yet");
    }
}
