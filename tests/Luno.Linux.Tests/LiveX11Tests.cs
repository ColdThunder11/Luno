// The X11 backend on a live display: windows that show the frames Luno draws
// in memory, and report to the window manager. A second connection to the
// server reads what the first put on screen, as another client sees it.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Luno.Linux.Interop;
using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

/// <summary>Reads the screen through a connection of its own, as another
/// client of the server: what the backend's connection put there.</summary>
internal sealed unsafe class XObserver : IDisposable
{
    private readonly nint _display;

    internal XObserver()
    {
        // A standalone X server may be resetting after the last client disconnected.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            if (attempt != 0) Thread.Sleep(50);
            _display = Xlib.XOpenDisplay(null);
            if (_display != 0) break;
        }
        if (_display == 0)
            throw new InvalidOperationException($"Cannot open X11 observer connection to DISPLAY={Environment.GetEnvironmentVariable("DISPLAY")}.");
        // Asked about a window that went meanwhile, the server refuses: that is
        // an answer here, not the process's end, as Xlib makes of an error.
        _ = Xlib.XSetErrorHandler(&Refused);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Refused(nint display, XErrorEvent* error) => 0;

    /// <summary>Whether a window is on the screen, as the server has it.</summary>
    internal bool IsViewable(nint window)
    {
        XWindowAttributes attributes = default;
        return Xlib.XGetWindowAttributes(_display, window, &attributes) != 0
            && attributes.MapState == MapState.Viewable;
    }

    /// <summary>A window's pixel at a point, as 0xRRGGBB: what shows there.</summary>
    internal uint Pixel(nint window, int x, int y)
    {
        Xlib.XSync(_display, 0);
        XImage* image = Xlib.XGetImage(_display, window, x, y, 1, 1, ~(nuint)0, ImageFormat.ZPixmap);
        if (image == null)
        {
            Assert.Fail($"the server did not give the pixel at {x},{y}");
        }
        uint pixel = *(uint*)image->Data;
        _ = image->Destroy(image);
        return pixel & 0xffffff;
    }

    /// <summary>Saves what a window shows as a PNG, to look at: LUNO_ARTIFACTS
    /// names where, and nothing is saved where it is not set.</summary>
    internal void Save(nint window, int width, int height, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("LUNO_ARTIFACTS");
        if (_display == 0 || string.IsNullOrEmpty(directory))
        {
            return;
        }
        Directory.CreateDirectory(directory);
        Xlib.XSync(_display, 0);
        XImage* image = Xlib.XGetImage(_display, window, 0, 0, (uint)width, (uint)height, ~(nuint)0, ImageFormat.ZPixmap);
        if (image == null)
        {
            return;
        }
        try
        {
            var rgba = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint pixel = *(uint*)(image->Data + y * image->BytesPerLine + x * (image->BitsPerPixel / 8));
                    int at = (y * width + x) * 4;
                    rgba[at] = (byte)(pixel >> 16);
                    rgba[at + 1] = (byte)(pixel >> 8);
                    rgba[at + 2] = (byte)pixel;
                    rgba[at + 3] = 255;
                }
            }
            PngEncoder.SaveRgba(Path.Combine(directory, name), width, height, rgba);
        }
        finally
        {
            _ = image->Destroy(image);
        }
    }

    public void Dispose()
    {
        if (_display != 0)
        {
            Xlib.XCloseDisplay(_display);
        }
    }
}

/// <summary>What a live test does: its steps run on the backend's thread, one
/// after another, with the server and the window manager answering in
/// between. An assertion that fails in a step fails the test, as the backend
/// throws it out of its loop; Done ends the loop.</summary>
internal abstract class Probe : AppHandler
{
    internal LinuxBackend Backend { get; set; } = null!;

    internal XObserver Observer { get; } = new();

    /// <summary>Runs steps one after another, 60 ms apart.</summary>
    internal void Steps(params Action[] steps)
    {
        for (int i = 0; i < steps.Length; i++)
        {
            Action step = steps[i];
            Backend.Later(60 * (i + 1), step);
        }
    }

    /// <summary>Runs a step in a while.</summary>
    internal void After(int delayMs, Action step) => Backend.Later(delayMs, step);

    /// <summary>Runs a step once a condition holds, asking every 25 ms: a
    /// window manager is not always done with a window the moment it is
    /// asked. The test fails, naming what it waited for, where it never
    /// holds in time.</summary>
    internal void When(string what, Func<bool> condition, int timeoutMs, Action step, Func<string>? diagnostics = null)
    {
        double deadline = Backend.Now + timeoutMs;
        Ask();

        void Ask()
        {
            if (condition())
            {
                step();
            }
            else if (Backend.Now < deadline)
            {
                Backend.Later(25, Ask);
            }
            else
            {
                Console.WriteLine($"  waited {timeoutMs} ms for {what}");
                if (diagnostics != null) Console.WriteLine("  " + diagnostics());
                Backend.Quit();
                Assert.Fail($"{what} did not happen in time ");
            }
        }
    }

    /// <summary>Fails the test if it is not done in time: a step that never
    /// comes to Done must not hang the tests.</summary>
    internal void Limit(int ms)
    {
        Backend.Later(ms, () =>
        {
            Backend.Quit();
            Assert.Fail($"the probe was not done in {ms} ms ");
        });
    }

    internal void Done() => Backend.Quit();

    /// <summary>What a probe has to let go of once its loop ended, however
    /// it ended: the backend's connection is closed by then.</summary>
    internal virtual void Finally()
    {
    }
}

internal static class Live
{
    private static readonly bool _reachable = FindDisplay();

    /// <summary>Whether this host has a display the tests can show windows on.</summary>
    internal static bool Reachable => _reachable;

    private static unsafe bool FindDisplay()
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            return false;
        }
        try
        {
            nint display = Xlib.XOpenDisplay(null);
            if (display == 0)
            {
                return false;
            }
            // A window shows, as the tests show windows. A session may be
            // detached: it has a display, and shows none, as WSLg with its
            // window closed, and the tests of windows would fail there.
            nint window = Xlib.CreateWindow(display, Xlib.XDefaultRootWindow(display), 0, 0, 1, 1, 0, 0, 0, 0, 0);
            Xlib.XMapWindow(display, window);
            bool shown = false;
            for (int i = 0; i < 40 && !shown; i++)
            {
                Xlib.XSync(display, 0);
                XWindowAttributes attributes = default;
                shown = Xlib.XGetWindowAttributes(display, window, &attributes) != 0 && attributes.MapState == MapState.Viewable;
                if (!shown)
                {
                    Thread.Sleep(50);
                }
            }
            Xlib.XDestroyWindow(display, window);
            Xlib.XCloseDisplay(display);
            return shown;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Says why the live tests do not run here.</summary>
    internal static void SaySkipped()
    {
        Console.WriteLine("skip [linux] live X11 tests (they need a Linux host with a display that shows windows: in WSL, WSLg with its window open)");
    }

    /// <summary>Runs the backend's loop for a probe, until the probe is done.</summary>
    internal static void Run(Probe probe, int timeoutMs = 8000)
    {
        using var backend = new LinuxBackend();
        probe.Backend = backend;
        using XObserver observer = probe.Observer;
        backend.Init(probe, new AppOptions { Name = "Luno Linux tests" });
        probe.Limit(timeoutMs);
        try
        {
            backend.Run();
        }
        catch (Exception e) when (Environment.GetEnvironmentVariable("LUNO_TEST_DUMP") is { Length: > 0 })
        {
            // Where a probe failed, for finding what in the backend threw.
            Console.Error.WriteLine(e);
            throw;
        }
        finally
        {
            probe.Finally();
        }
    }
}

internal static class LiveX11Tests
{
    internal static void Run()
    {
        if (!Live.Reachable)
        {
            if (Environment.GetEnvironmentVariable("LUNO_REQUIRE_X11") == "1")
            {
                Test.Run("[linux] X11 display is reachable", () => Assert.Fail("X11 could not map the probe window under Xvfb."));
                return;
            }
            Live.SaySkipped();
            return;
        }
        Test.Run("[linux] a window shows the frames drawn in memory, with the pixels it was given", () =>
        {
            Live.Run(new PresentProbe(), timeoutMs: 20000);
        });
    }

    /// <summary>A window's side of the test: it draws what the probe tells it
    /// to, and tells the probe what the window manager did.</summary>
    private sealed class PresentHandler(PresentProbe probe) : WindowHandler
    {
        public override bool SurfaceEvent(SurfaceEvent e)
        {
            if (e.Kind == SurfaceEventKind.Frame)
            {
                probe.Frame();
            }
            return false;
        }

        // As the UI's host of a window does: it draws the content again at the window's new size.
        public override void Resized()
        {
            probe.Resized++;
            probe.Surface.RequestFrame();
        }

        public override void Closed() => probe.ClosedCount++;
    }

    private sealed class PresentProbe : Probe
    {
        private const int Width = 240, Height = 140;
        private uint _left = 0xff0000, _right = 0x0000ff; // what the two halves of the frame show, as 0xRRGGBB
        private LinuxWindow? _window;
        private LinuxSurface? _surface;
        private int _frames;

        /// <summary>The window's surface, once the window is made.</summary>
        internal Luno.Platform.ISurface Surface => _surface!;

        internal int Resized { get; set; }

        internal int ClosedCount { get; set; }

        public override void Ready()
        {
            _window = (LinuxWindow)Backend.NewWindow(
                new WindowOptions { Title = "Luno Linux test · 上屏", Width = Width, Height = Height, Center = true },
                new PresentHandler(this));
            _surface = _window.ContentSurface!;
            _window.Show();
            _surface.RequestFrame();
            Steps(OnScreen);
        }

        /// <summary>Draws a frame: the left half one color, the right half
        /// another, and a green band along the top.</summary>
        internal void Frame()
        {
            if (_surface is null || _window!.Closed)
            {
                return;
            }
            SurfaceSize size = _surface.Size();
            int scale = (int)Math.Round(size.Scale);
            int width = (int)size.Width * scale, height = (int)size.Height * scale;
            var bgra = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint color = y < 20 * scale ? 0x00ff00 : x < width / 2 ? _left : _right;
                    int at = (y * width + x) * 4;
                    // Premultiplied BGRA, the order a 24-bit X image takes.
                    bgra[at] = (byte)color;
                    bgra[at + 1] = (byte)(color >> 8);
                    bgra[at + 2] = (byte)(color >> 16);
                    bgra[at + 3] = 255;
                }
            }
            _surface.PresentPixels(bgra, width * 4, width, height);
            _frames++;
        }

        private int Px(double dip) => (int)Math.Round(dip * Backend.Scale);

        /// <summary>Waits for the window manager to put the window on screen,
        /// as it does in its own time: a session's may be slow to.</summary>
        private void OnScreen()
        {
            When("the window to be on the screen", () => Observer.IsViewable(_window!.Handle), 5000, FirstFrame,
                () => $"window=0x{_window!.Handle:x}, mapped={_window.Mapped}, frames={_frames}, sharedMemory={_surface!.UsesSharedMemory}");
        }

        private void FirstFrame()
        {
            Assert.Greater(_frames, 0, "frames drawn ");
            Console.WriteLine($"  frame path: {(_surface!.UsesSharedMemory ? "MIT-SHM (shared memory)" : "XPutImage (the connection)")}");
            Assert.True(_window!.IsVisible, "the window is shown ");
            Assert.True(Observer.IsViewable(_window.Handle), "the window is on the screen ");
            Assert.Equal((uint)0xff0000, Observer.Pixel(_window.Handle, Px(30), Px(70)), "left half shows red ");
            Assert.Equal((uint)0x0000ff, Observer.Pixel(_window.Handle, Px(210), Px(70)), "right half shows blue ");
            Assert.Equal((uint)0x00ff00, Observer.Pixel(_window.Handle, Px(120), Px(10)), "top band shows green ");
            Observer.Save(_window.Handle, Px(Width), Px(Height), "linux-present.png");
            After(60, Hidden);
        }

        private void Hidden()
        {
            _window!.Hide();
            After(60, ShownAgain);
        }

        private void ShownAgain()
        {
            Assert.False(Observer.IsViewable(_window!.Handle), "a hidden window is not on the screen ");
            Assert.False(_window.IsVisible, "the window is not shown ");
            _window.Show();
            // A window manager is given time to show a window again, as one
            // may have to take the window in anew, as WSLg's does. The frame
            // goes in the window again as the server asks for it, showing it.
            nint handle = _window.Handle;
            When("the frame to be in the window again", () => Observer.IsViewable(handle) && Observer.Pixel(handle, Px(30), Px(70)) == 0xff0000, 5000, PlacedAgain);
        }

        private void PlacedAgain()
        {
            Assert.True(_window!.IsVisible, "the window is shown again ");
            _window.ContentSize = new DipSize(300, 100);
            // The window manager resizes the window: it is given time too.
            When("the window to be resized", () => Resized > 0, 3000, Grown);
        }

        private void Grown()
        {
            SurfaceSize size = _surface!.Size();
            Assert.Equal(300.0, Math.Round(size.Width, 3), "the surface's width in DIPs ");
            Assert.Equal(100.0, Math.Round(size.Height, 3), "the surface's height in DIPs ");
            Assert.Equal((uint)0x0000ff, Observer.Pixel(_window!.Handle, Px(290), Px(90)), "the frame grew with the window ");
            After(60, Retitled);
        }

        private void Retitled()
        {
            _window!.Title = "Luno 标题 ✓";
            Assert.Equal("Luno 标题 ✓", _window.Title, "the title round-trips ");
            After(60, Closed);
        }

        private void Closed()
        {
            nint handle = _window!.Handle;
            _window.Close();
            Assert.Equal(1, ClosedCount, "the app was told the window closed ");
            Assert.True(_window.Surface is null, "the surface went with the window ");
            // The window is gone as the server takes the request.
            When("the window to be gone", () => !Observer.IsViewable(handle), 2000, Done);
        }
    }
}
