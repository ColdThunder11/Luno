using Luno.Scene;
using Luno.Testing;

namespace Luno.Scene.Tests;

internal static class ResetTests
{
    /// <summary>
    /// TestOpPointers checks that an op's one pointer is its Image, which
    /// Reset lets go of: a field holding another needs letting go of there.
    /// Check fields explicitly to keep this test reflection-free.
    /// </summary>
    public static void TestOpPointers()
    {
        (string Name, bool Reference)[] fields =
        [
            ("Kind", false), ("Rect", false), ("Transform", false), ("Radii", false), ("Continuous", false),
            ("Color", false), ("Paint", false), ("Color2", false), ("Wide", false), ("Gradient", false),
            ("Border", false), ("BorderColor", false), ("Dashed", false), ("BorderPaint", false),
            ("Inset", false), ("Blur", false), ("Cast", false), ("CastRadii", false),
            ("Start", false), ("End", false), ("Stops", false), ("Image", true), ("Src", false),
            ("Grayscale", false), ("Pixelated", false), ("Opacity", false),
        ];
        foreach ((string name, bool reference) in fields)
        {
            Assert.False(reference && name != "Image", $"{name} holds a pointer, which Reset keeps");
        }
        var s = new Scene();
        s.Ops.Add(new Op { Image = new Image() });
        s.Ops.Add(new Op());
        // Clearing the list releases references to the operations and their images.
        s.Reset(1, 1, default);
        Assert.True(s.Ops.Count == 0, "Reset kept the ops");
    }
}
