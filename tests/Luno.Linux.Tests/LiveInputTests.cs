// The input of a window on a live display: XTest makes the server send a
// window the pointer and the keys of a user at it, and the test reads what
// the backend made of them for the content.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Luno.Linux.Interop;
using Luno.Platform;
using Luno.Testing;

namespace Luno.Linux.Tests;

/// <summary>XTest: the server is asked to act as if a user moved the pointer,
/// pressed a button or typed a key.</summary>
internal static unsafe partial class XTest
{
    private static bool _missing;

    /// <summary>Whether this display takes what a test types for a user.</summary>
    internal static bool Available => !_missing;

    [LibraryImport("libXtst.so.6")]
    private static partial int XTestFakeButtonEvent(nint display, uint button, int press, ulong delay);

    [LibraryImport("libXtst.so.6")]
    private static partial int XTestFakeKeyEvent(nint display, uint keycode, int press, ulong delay);

    /// <summary>Puts the pointer at a point of a window. The pointer is
    /// warped, as an app warps it for a user: XTest holds no motion that
    /// reaches a window on every compositor, as WSLg does not.</summary>
    internal static void Move(nint display, nint window, int x, int y) => Xlib.XWarpPointer(display, 0, window, 0, 0, 0, 0, x, y);

    internal static void Button(nint display, uint button, bool press) => Send(() => XTestFakeButtonEvent(display, button, press ? 1 : 0, 0));

    /// <summary>Types a key of the key map: the key the layout types a
    /// character with, whether pressed or let go.</summary>
    internal static void Key(nint display, nint character, bool press)
    {
        byte keycode = Xlib.XKeysymToKeycode(display, character);
        Assert.NotEqual((byte)0, keycode, "the key map has a key for the character ");
        Send(() => XTestFakeKeyEvent(display, keycode, press ? 1 : 0, 0));
    }

    [LibraryImport("libX11.so.6")]
    private static partial void XQueryKeymap(nint display, byte* keys);

    /// <summary>Lets go of every key and button held: a run that typed with
    /// XTest and did not let go leaves them down in the server, for the next
    /// run and for the user.</summary>
    internal static void ReleaseHeld(nint display)
    {
        byte* keys = stackalloc byte[32];
        for (int i = 0; i < 32; i++)
        {
            keys[i] = 0;
        }
        XQueryKeymap(display, keys);
        for (uint keycode = 8; keycode < 256; keycode++)
        {
            if ((keys[keycode >> 3] & (1 << (int)(keycode & 7))) != 0)
            {
                Send(() => XTestFakeKeyEvent(display, keycode, 0, 0));
            }
        }
        for (uint button = 1; button <= 7; button++)
        {
            Send(() => XTestFakeButtonEvent(display, button, 0, 0));
        }
        Xlib.XSync(display, 0);
    }

    private static void Send(Func<int> request)
    {
        try
        {
            _ = request();
        }
        catch (DllNotFoundException)
        {
            _missing = true;
        }
    }
}

internal static class LiveInputTests
{
    /// <summary>What the content was told, in order.</summary>
    private readonly record struct Tell(SurfaceEventKind Kind, double X, double Y, int Button, int Clicks, Key Key, Key Physical, Modifiers Mods, string? Text);

    internal static void Run()
    {
        if (!Live.Reachable)
        {
            return;
        }
        // The test leads the pointer and types on the display a user is at:
        // it runs where it is asked for, as under a display of a test's own.
        if (Environment.GetEnvironmentVariable("LUNO_X11_INPUT") is not { Length: > 0 })
        {
            Console.WriteLine("skip [linux] live X11 input tests (they lead the pointer and type on the display: LUNO_X11_INPUT=1 runs them)");
            return;
        }
        Test.Run("[linux] a window is told the pointer's moves and clicks, and the keys typed, as the user made them", () =>
        {
            Live.Run(new InputProbe(), 12_000);
        });
    }

    /// <summary>The content's side: it writes down every event it is told.</summary>
    private sealed class InputHandler(InputProbe probe) : WindowHandler
    {
        public override bool SurfaceEvent(SurfaceEvent e)
        {
            if (e.Kind == SurfaceEventKind.Frame)
            {
                // The window shows a frame of its own, as soon as the first is drawn.
                probe.Draw();
            }
            else
            {
                lock (probe.Tells)
                {
                    probe.Tells.Add(new Tell(e.Kind, e.X, e.Y, e.Button, e.Clicks, e.Key, e.PhysicalKey, e.Mods, e.Text));
                }
            }
            return false;
        }

        public override void Resized() => probe.Surface.RequestFrame();
    }

    private sealed class InputProbe : Probe
    {
        private const int Width = 240, Height = 140;
        private LinuxWindow? _window;
        private nint _xtest; // the connection XTest is asked through

        internal List<Tell> Tells { get; } = [];

        internal Luno.Platform.ISurface Surface => _window!.ContentSurface!;

        public override void Ready()
        {
            _xtest = Xlib.XOpenDisplay(null);
            _window = (LinuxWindow)Backend.NewWindow(
                new WindowOptions { Title = "Luno Linux test · 输入", Width = Width, Height = Height, Center = true },
                new InputHandler(this));
            _window.Show();
            Surface.RequestFrame();
            // Each step leads to the next as the server answers.
            Steps(FirstFrame);
        }

        private int Px(double dip) => (int)Math.Round(dip * Backend.Scale);

        private Tell[] Of(SurfaceEventKind kind)
        {
            lock (Tells)
            {
                return [.. Tells.Where(t => t.Kind == kind)];
            }
        }

        private void Clear()
        {
            lock (Tells)
            {
                Tells.Clear();
            }
        }

        /// <summary>Draws the window's one frame: a slate the pointer is led over.</summary>
        internal void Draw()
        {
            SurfaceSize size = Surface.Size();
            int width = (int)Math.Round(size.Width * size.Scale), height = (int)Math.Round(size.Height * size.Scale);
            var bgra = new byte[width * height * 4];
            for (int at = 0; at < bgra.Length; at += 4)
            {
                bgra[at] = 0x30;
                bgra[at + 1] = 0x20;
                bgra[at + 2] = 0x20;
                bgra[at + 3] = 0xff;
            }
            Surface.PresentPixels(bgra, width * 4, width, height);
        }

        private void FirstFrame()
        {
            if (!XTest.Available)
            {
                Console.WriteLine("  skipped: this system has no XTest");
                Done();
                return;
            }
            // A run that ended early may have left keys down.
            XTest.ReleaseHeld(_xtest);
            // The server is asked only once the window is on the screen.
            When("the window to be on the screen", () => Observer.IsViewable(_window!.Handle), 3000, Move);
        }

        /// <summary>Lets go of what the test held, however it ended, and closes
        /// the connection it typed through.</summary>
        internal override void Finally()
        {
            if (_xtest != 0)
            {
                XTest.ReleaseHeld(_xtest);
                Xlib.XCloseDisplay(_xtest);
                _xtest = 0;
            }
        }

        private void Move()
        {
            Clear();
            Lead();
            // The window is on the desktop a user is at: input of the user's
            // may reach it too. What the test made is what lands at the
            // point it led the pointer to.
            When("the pointer's move to be told", () => Of(SurfaceEventKind.PointerMove).Any(At), 2000, Moved);
        }

        /// <summary>Leads the pointer to the window's point the test works at.</summary>
        private void Lead()
        {
            XTest.Move(_xtest, _window!.Handle, Px(60), Px(70));
            Xlib.XSync(_xtest, 0);
        }

        private static bool At(Tell tell) => Math.Round(tell.X, 1) == 60 && Math.Round(tell.Y, 1) == 70;

        private void Moved()
        {
            After(60, Click);
        }

        private void Click()
        {
            Clear();
            Lead();
            XTest.Button(_xtest, 1, press: true);
            XTest.Button(_xtest, 1, press: false);
            Xlib.XSync(_xtest, 0);
            When("a click to be told", () => Of(SurfaceEventKind.PointerUp).Any(At), 2000, Clicked);
        }

        private void Clicked()
        {
            Tell down = Of(SurfaceEventKind.PointerDown).Last(At), up = Of(SurfaceEventKind.PointerUp).Last(At);
            // X's first button is the primary one.
            Assert.Equal(0, down.Button, "the primary button went down ");
            Assert.Equal(0, up.Button, "and it went up ");
            Assert.Equal(down.X, up.X, "where it went down ");
            Assert.Equal(down.Y, up.Y, "where it went down, in y ");
            Assert.Equal(down.Clicks, up.Clicks, "the release ends the click ");
            After(60, ClickAgain);
        }

        private void ClickAgain()
        {
            int before = Of(SurfaceEventKind.PointerDown).Length;
            Lead();
            // Right after the first, as a user double-clicks.
            XTest.Button(_xtest, 1, press: true);
            XTest.Button(_xtest, 1, press: false);
            Xlib.XSync(_xtest, 0);
            When("the second click to be told", () => Of(SurfaceEventKind.PointerDown).Length > before, 2000, ClickedTwice);
        }

        private void ClickedTwice()
        {
            Tell[] downs = Of(SurfaceEventKind.PointerDown);
            Assert.Equal(downs[^2].Clicks + 1, downs[^1].Clicks, "presses that follow quickly at one place count as clicks ");
            After(60, Typed);
        }

        private void Typed()
        {
            Clear();
            XTest.Key(_xtest, 'a', press: true);
            XTest.Key(_xtest, 'a', press: false);
            Xlib.XSync(_xtest, 0);
            When("'a' to be typed", () => Of(SurfaceEventKind.TextInput).Any(t => t.Text == "a"), 2000, TypedA);
        }

        private void TypedA()
        {
            Tell down = Of(SurfaceEventKind.KeyPressed).FirstOrDefault(t => t.Key == Luno.Platform.Key.A);
            Tell up = Of(SurfaceEventKind.KeyReleased).FirstOrDefault(t => t.Key == Luno.Platform.Key.A);
            Assert.Equal(Luno.Platform.Key.A, down.Key, "the key presses as A ");
            Assert.Equal(Luno.Platform.Key.A, down.Physical, "from where A sits ");
            Assert.Equal(Modifiers.None, down.Mods, "with no modifier ");
            Assert.Equal(Luno.Platform.Key.A, up.Key, "and it is let go ");
            After(60, Shifted);
        }

        private void Shifted()
        {
            Clear();
            XTest.Key(_xtest, 0xffe1, press: true); // Shift_L
            After(60, ShiftHeld);
        }

        private void ShiftHeld()
        {
            XTest.Key(_xtest, 'a', press: true);
            XTest.Key(_xtest, 'a', press: false);
            Xlib.XSync(_xtest, 0);
            When("'A' to be typed with Shift held", () => Of(SurfaceEventKind.TextInput).Any(t => t.Text is "A"), 2000, ShiftedA);
        }

        private void ShiftedA()
        {
            XTest.Key(_xtest, 0xffe1, press: false);
            Xlib.XSync(_xtest, 0);
            Tell down = Of(SurfaceEventKind.KeyPressed).FirstOrDefault(t => t.Key == Luno.Platform.Key.A);
            Assert.Equal(Modifiers.Shift, down.Mods, "Shift is held as A presses ");
            Assert.True(Of(SurfaceEventKind.ModifiersChanged).Length > 0, "the app was told of Shift ");
            After(100, Done);
        }
    }
}
