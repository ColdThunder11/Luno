// Vulkan presenting to a window of the X11 backend, on a Linux host with a
// display and a Vulkan loader: skipped where either is missing. A device that
// draws on a CPU does too (lavapipe, what WSL has), as it is the presenting
// that is tested here.

using System;
using Luno.Core;
using Luno.Platform;
using Luno.Scene;
using Luno.Testing;
using Luno.Vulkan;
using Luno.Vulkan.Interop;

namespace Luno.Linux.Tests;

internal static class LiveVulkanTests
{
    internal static void Run()
    {
        if (!Live.Reachable)
        {
            return; // Live.SaySkipped said it
        }
        if (VulkanStatus.Error is { } error)
        {
            Console.WriteLine("  skipped: " + error);
            return;
        }
        Test.Run("[linux] Vulkan presents to a window through VK_KHR_xlib_surface, and follows the window's resizing", () =>
        {
            Live.Run(new PresentProbe(), timeoutMs: 20000);
        });
    }

    /// <summary>The window's side of the test: it draws a frame of one color
    /// with Vulkan each time the backend asks, as the UI's host of a window
    /// does when its content changed.</summary>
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

        public override void Resized()
        {
            probe.Resized++;
            probe.Redraw();
        }
    }

    private sealed class PresentProbe : Probe
    {
        private const int Width = 240, Height = 140;
        private LinuxWindow? _window;
        private ISurface? _surface;
        private VulkanSurfaceRenderer? _renderer;
        private Color _color = new(0xff, 0x00, 0x00); // what the frames show
        private int _frames;

        internal int Resized { get; set; }

        public override void Ready()
        {
            _window = (LinuxWindow)Backend.NewWindow(
                new WindowOptions { Title = "Luno Linux test · Vulkan", Width = Width, Height = Height, Center = true },
                new PresentHandler(this));
            _surface = _window.ContentSurface!;
            SurfaceNative native = _surface.Native;
            Assert.True(native.Hwnd == 0, "a window of X11 has no HWND ");
            Assert.Equal(_window.Handle, native.XlibWindow, "the surface's window ");
            Assert.NotEqual(0, native.XlibDisplay);

            try
            {
                _renderer = VulkanSurfaceRenderer.Create(_surface, allowSoftware: true);
            }
            catch (Exception e) when (e is NoGpuException or VkException)
            {
                Console.WriteLine("  skipped: " + e.Message);
                _window.Close();
                Done();
                return;
            }
            Console.WriteLine($"  renderer: {_renderer.Name}");
            _window.Show();
            _surface.RequestFrame();
            // The frame goes up at the display's next refresh: the server is
            // given time to show it.
            nint handle = _window.Handle;
            When("Vulkan's frame to be in the window", () => _frames > 0 && Observer.IsViewable(handle) && Observer.Pixel(handle, Px(120), Px(70)) == 0xff0000, 8000, Red);
            Steps(Resize);
        }

        /// <summary>Draws a frame of the color, at the window's size, and
        /// counts it where Vulkan presented it.</summary>
        internal void Frame()
        {
            if (_renderer is null || _surface is null || _window!.Closed)
            {
                return;
            }
            SurfaceSize size = _surface.Size();
            int scale = (int)Math.Round(size.Scale);
            var scene = new Scene.Scene { Width = (int)size.Width * scale, Height = (int)size.Height * scale, Clear = _color };
            if (_renderer.Render(scene))
            {
                _surface.MarkPresented();
                _frames++;
            }
        }

        /// <summary>Asks for the frame again, as the host of a window does
        /// once the renderer is told its size went stale.</summary>
        internal void Redraw()
        {
            _renderer?.InvalidateSize();
            _surface?.RequestFrame();
        }

        private int Px(double dip) => (int)Math.Round(dip * Backend.Scale);

        private void Red()
        {
            Assert.Equal(Px(Width), _renderer!.Width, "the swapchain's width ");
            Assert.Equal(Px(Height), _renderer.Height, "the swapchain's height ");
            Assert.True(Observer.IsViewable(_window!.Handle), "the window is on the screen ");
        }

        private void Resize()
        {
            // The next frames are blue: another frame must come up after the
            // window manager resized the window, as large as it is then.
            _color = new Color(0x00, 0x00, 0xff);
            _window!.ContentSize = new DipSize(300, 100);
            When("the window to be resized", () => Resized > 0, 3000, ResizedDone);
        }

        private void ResizedDone()
        {
            nint handle = _window!.Handle;
            When("Vulkan's frame to fill the window made larger", () => Observer.IsViewable(handle) && _renderer!.Width == Px(300) && Observer.Pixel(handle, Px(290), Px(90)) == 0x0000ff, 8000, Blue);
        }

        private void Blue()
        {
            Assert.Equal(Px(300), _renderer!.Width, "the swapchain's width ");
            Assert.Equal(Px(100), _renderer.Height, "the swapchain's height ");
            Assert.Equal((uint)0x0000ff, Observer.Pixel(_window!.Handle, Px(10), Px(10)), "the frame shows blue at its corner ");
            After(60, Closed);
        }

        private void Closed()
        {
            _window!.Close();
            Done();
        }

        /// <summary>The renderer goes before the backend's connection to the
        /// server does, as its surface was made through it.</summary>
        internal override void Finally()
        {
            _renderer?.Dispose();
            _renderer = null;
        }
    }
}
