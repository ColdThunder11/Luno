// A spike for the first milestone: a window whose content a plain loop draws
// on the CPU and the backend copies onto the window with GDI, and what Vulkan
// offers on the machine, written to spike.log next to the program. Closing
// the window ends it; --exit-after <ms> closes it by itself, for checks that
// nobody watches.
//
//   Luno.Spike [--exit-after <ms>] [--log <path>]

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Luno.Platform;
using Luno.Vulkan;

namespace Luno.Spike;

internal static class Program
{
    private static int Main(string[] args)
    {
        int exitAfter = -1;
        string log = Path.Combine(AppContext.BaseDirectory, "spike.log");
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--exit-after")
            {
                exitAfter = int.Parse(args[++i]);
            }
            else if (args[i] == "--log")
            {
                log = args[++i];
            }
        }
        var report = new StringBuilder();
        int code;
        try
        {
            var app = new SpikeApp(report, exitAfter);
            App.Run(app, new AppOptions { Name = "Luno Spike" });
            report.AppendLine().AppendLine("closed cleanly: " + app.Frames + " frames drawn, " + app.Resizes + " resizes");
            code = app.Frames > 0 ? 0 : 1;
        }
        catch (Exception e)
        {
            report.AppendLine().AppendLine("failed: " + e);
            code = 1;
        }
        File.WriteAllText(log, report.ToString());
        return code;
    }
}

internal sealed class SpikeApp(StringBuilder report, int exitAfter) : AppHandler
{
    internal int Frames { get; private set; }
    internal int Resizes { get; private set; }

    internal void FrameDrawn() => Frames++;

    internal void Resized() => Resizes++;

    public override void Ready()
    {
        report.Append("backend ").AppendLine(App.Backend.Name);
        report.Append("theme: ").AppendLine(App.Theme.IsDark ? "dark" : "light");
        report.Append("main thread: ").AppendLine(App.IsMainThread.ToString());
        report.AppendLine("Vulkan:").AppendLine(Indent(VulkanStatus.Describe()));
        report.AppendLine($"runtime: {RuntimeInformation.FrameworkDescription}, "
            + (RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT"));

        var window = new SpikeWindow(report, this);
        IWindow created = App.NewWindow(new WindowOptions
        {
            Title = "Luno spike",
            Width = 640,
            Height = 400,
            Center = true,
            Surface = true,
        }, window);
        window.Show(created);
        if (exitAfter >= 0)
        {
            _ = Task.Delay(exitAfter).ContinueWith(_ => App.Post(() =>
            {
                created.Close();
                App.Quit();
            }), TaskScheduler.Default);
        }
    }

    private static string Indent(string text) => "  " + text.Replace("\n", "\n  ", StringComparison.Ordinal).TrimEnd();
}

/// <summary>The window of the spike: fills its surface with what a plain
/// loop draws, a diagonal gradient and a box that crosses it again and
/// again.</summary>
internal sealed class SpikeWindow(StringBuilder report, SpikeApp app) : WindowHandler
{
    private IWindow? _window;
    private byte[]? _pixels;
    private bool _reported;

    internal void Show(IWindow window)
    {
        _window = window;
        DipSize size = window.ContentSize;
        report.AppendLine($"window content {size.Width}x{size.Height} DIP, resizable {window.IsResizable}");
        window.Show();
    }

    public override void Resized()
    {
        app.Resized();
        report.AppendLine("resized");
    }

    public override void Focused() => report.AppendLine("focused");

    public override void Blurred() => report.AppendLine("blurred");

    public override void Closed() => report.AppendLine("window closed");

    public override bool SurfaceEvent(SurfaceEvent e)
    {
        if (e.Kind is not (SurfaceEventKind.Frame or SurfaceEventKind.Resize))
        {
            return false;
        }
        if (_window?.Surface is not { } surface)
        {
            return false;
        }
        SurfaceSize size = surface.Size();
        int width = (int)Math.Round(size.Width * size.Scale), height = (int)Math.Round(size.Height * size.Scale);
        if (width <= 0 || height <= 0)
        {
            return false;
        }
        Draw(width, height);
        surface.PresentPixels(_pixels, width * 4, width, height);
        app.FrameDrawn();
        // Ask for the next frame right away: the spike animates, a real
        // window asks only when its content changes.
        surface.RequestFrame();
        if (!_reported)
        {
            _reported = true;
            report.AppendLine($"first frame: {width}x{height} pixels for {size.Width:0.##}x{size.Height:0.##} DIP, scale {size.Scale:0.##}; refresh rate {surface.RefreshRate()} Hz");
        }
        return false;
    }

    /// <summary>Draws the frame into BGRA pixels: blue grows to the right,
    /// green to the bottom, and a golden box crosses the middle.</summary>
    private void Draw(int width, int height)
    {
        if (_pixels is null || _pixels.Length < width * height * 4)
        {
            _pixels = new byte[width * height * 4];
        }
        for (int y = 0; y < height; y++)
        {
            int row = y * width * 4;
            byte green = (byte)(y * 255 / height);
            for (int x = 0; x < width; x++)
            {
                int i = row + x * 4;
                _pixels[i] = (byte)(x * 255 / width);
                _pixels[i + 1] = green;
                _pixels[i + 2] = 160;
                _pixels[i + 3] = 255;
            }
        }
        // One crossing takes 120 frames, so the box moves at a walking pace.
        int boxWidth = Math.Min(80, width), boxHeight = Math.Min(40, height);
        int left = app.Frames % 120 * (width - boxWidth) / 120;
        int top = (height - boxHeight) / 2;
        for (int y = top; y < top + boxHeight; y++)
        {
            int row = y * width * 4;
            for (int x = left; x < left + boxWidth; x++)
            {
                int i = row + x * 4;
                _pixels[i] = 40;
                _pixels[i + 1] = 200;
                _pixels[i + 2] = 240;
                _pixels[i + 3] = 255;
            }
        }
    }
}
