// Ported from MyGo (MIT), internal/scene/image_test.go.

using Luno.Scene;
using Luno.Testing;
using static Luno.Scene.Scene;

namespace Luno.Scene.Tests;

internal static class ImageTests
{
    public static void TestResizeReusesMemoryUnlessMuchSmaller()
    {
        Image m = NewImageRGBA(100, 100, new byte[4 * 100 * 100]);
        byte[]? big = m.Pix;
        // Smaller, down to a quarter of the memory: the same memory.
        m.Resize(60, 50);
        Assert.True(m.W == 60 && m.H == 50 && ReferenceEquals(m.Pix, big),
            $"resized to {m.W}x{m.H}, want 60x50 in the same memory");
        m.Resize(100, 100);
        Assert.True(ReferenceEquals(m.Pix, big), "growing back within the memory allocated anew");
        // Under a quarter of it: memory of its own size (#1407).
        m.Resize(40, 40);
        Assert.True(!ReferenceEquals(m.Pix, big) && m.Pix!.Length == 4 * 40 * 40,
            $"shrank to {m.Pix!.Length} bytes keeping another array's size");
        m.Resize(0, 0);
        Assert.True(m.Pix!.Length == 0, $"an empty image keeps {m.Pix.Length} bytes");
        // A canvas no renderer drew in memory still has no pixels.
        Image c = new Image { Scene = new Scene() };
        c.Resize(10, 10);
        Assert.True(c.Pix == null && c.W == 10 && c.H == 10, "resizing a canvas made its pixels");
    }
}
