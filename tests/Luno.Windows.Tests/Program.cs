// Unit tests for Luno.Windows (pure logic that does not require a display).

using System.Runtime.Versioning;
using Luno.Testing;
using Luno.Windows;

[assembly: SupportedOSPlatform("windows")]

namespace Luno.Windows.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("Dpi.ToPx rounds to nearest", () =>
        {
            Assert.Equal(100, Dpi.ToPx(100, 96), "100% ");
            Assert.Equal(150, Dpi.ToPx(100, 144), "150% ");
            Assert.Equal(200, Dpi.ToPx(100, 192), "200% ");
            Assert.Equal(125, Dpi.ToPx(100, 120), "125% ");
            Assert.Equal(2, Dpi.ToPx(1, 144), "1 DIP at 150% rounds up ");
            Assert.Equal(1, Dpi.ToPx(1, 120), "1 DIP at 125% rounds down ");
        });

        Test.Run("Dpi.ToDip rounds to nearest", () =>
        {
            Assert.Equal(100, Dpi.ToDip(100, 96), "100% ");
            Assert.Equal(100, Dpi.ToDip(150, 144), "150% ");
            Assert.Equal(100, Dpi.ToDip(200, 192), "200% ");
            Assert.Equal(100, Dpi.ToDip(125, 120), "125% ");
            Assert.Equal(1, Dpi.ToDip(2, 144), "2 px at 150% ");
        });

        Test.Run("Dpi.ToDipF exact floating conversion", () =>
        {
            Assert.Near(100.0, Dpi.ToDipF(100, 96), 1e-9, "100% ");
            Assert.Near(100.0, Dpi.ToDipF(150, 144), 1e-9, "150% ");
            Assert.Near(2.0 / 1.5, Dpi.ToDipF(2, 144), 1e-9, "2 px at 150% ");
        });

        Test.Run("Dpi.Of(0) returns positive system DPI", () =>
        {
            int dpi = Dpi.Of(0);
            Assert.Greater(dpi, 0, "system dpi ");
        });

        return Test.Exit();
    }
}
