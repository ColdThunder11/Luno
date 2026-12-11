// Unit and integration tests for Luno.Windows (DPI and DirectWrite text engine).

using System;
using System.Linq;
using System.Runtime.Versioning;
using Luno.Core;
using Luno.Platform;
using Luno.Scene;
using Luno.Testing;
using Luno.Text;
using Luno.Windows;
using Luno.Windows.Interop;
using Luno.Windows.Text;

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

        Test.Run("DirectWrite resolves system-ui and monospace fonts", () =>
        {
            using var dw = new DirectWriteEngine();
            var uiStyle = new TextStyle("system-ui", 16f, FontWeight.Regular);
            var boldStyle = new TextStyle("system-ui", 16f, FontWeight.Bold);
            var monoStyle = new TextStyle("monospace", 14f, FontWeight.Regular);

            Font ui = dw.ResolveFont(in uiStyle);
            Font bold = dw.ResolveFont(in boldStyle);
            Font mono = dw.ResolveFont(in monoStyle);

            Assert.Greater(ui.Ascent, 5f, "ui ascent ");
            Assert.Greater(ui.Descent, 1f, "ui descent ");
            Assert.Greater(ui.DefaultLineHeight, 14f, "ui lineHeight ");
            Assert.NotEqual(ui.NativeHandle, bold.NativeHandle, "regular vs bold handle ");
            Assert.NotEqual(ui.NativeHandle, mono.NativeHandle, "ui vs mono handle ");

            (TextParams tp, _) = dw.GetTextParams();
            Assert.True(tp.GammaRatios.LengthSquared() > 0f, "text gamma ratios non-zero");
        });

        Test.Run("DirectWrite shapes and wraps mixed Chinese and English text", () =>
        {
            using var dw = new DirectWriteEngine();
            using var ts = new TextSystem(dw);

            string sample = "Luno 桌面 UI 框架 — DirectWrite 中英文混排测试 2026";
            var style = new TextStyle("system-ui", 18f);
            TextLayout single = ts.Layout(sample, in style, maxWidth: 0f);
            Assert.Equal(1, single.Lines.Length, "unwrapped line count ");
            Assert.Greater(single.Width, 200f, "unwrapped width ");
            Assert.Greater(single.Height, 16f, "unwrapped height ");

            // Verify multiple glyph runs (Latin + CJK fallback) and non-overlapping positive X progression.
            var glyphs = single.Lines[0].Runs.SelectMany(r => r.Glyphs).ToArray();
            Assert.Greater(glyphs.Length, 20, "glyph count ");
            float prevX = -1f;
            for (int i = 0; i < glyphs.Length; i++)
            {
                Assert.True(glyphs[i].X >= prevX - 0.5f, $"monotonic glyph X at {i}: {glyphs[i].X} vs {prevX}");
                prevX = glyphs[i].X;
            }

            // Now wrap to a narrow width and ensure multi-line output with bounded line widths.
            TextLayout wrapped = ts.Layout(sample, in style, maxWidth: 180f);
            Assert.Greater(wrapped.Lines.Length, 1, "wrapped line count ");
            Assert.Greater(wrapped.Height, single.Height * 1.5f, "wrapped height ");
            for (int i = 0; i < wrapped.Lines.Length; i++)
            {
                Assert.True(wrapped.Lines[i].Width <= 200f, $"line {i} width {wrapped.Lines[i].Width} exceeded limit");
                Assert.True(wrapped.Lines[i].Runs.Length > 0, $"line {i} should have runs");
            }
        });

        Test.Run("DirectWrite caret, hit-test, and selection on mixed CJK + English", () =>
        {
            using var dw = new DirectWriteEngine();
            using var ts = new TextSystem(dw);

            string sample = "Hi 世界!";
            var style = new TextStyle("system-ui", 20f);
            TextLayout layout = ts.Layout(sample, in style, maxWidth: 0f);

            CaretInfo c0 = layout.CaretAt(0);
            CaretInfo cEnd = layout.CaretAt(sample.Length);
            Assert.Near(0f, c0.X, 1e-3f, "caret 0 ");
            Assert.Greater(cEnd.X, 40f, "caret end ");

            float prevX = -1f;
            for (int i = 0; i <= sample.Length; i++)
            {
                CaretInfo ci = layout.CaretAt(i);
                Assert.True(ci.X >= prevX - 0.01f, $"caret[{i}].X={ci.X} >= prev {prevX}");
                prevX = ci.X;
            }

            // Hit-test middle of '世' (index 3) and end of string.
            CaretInfo c3 = layout.CaretAt(3);
            CaretInfo c4 = layout.CaretAt(4);
            int hitMid = layout.HitTest((c3.X + c4.X) * 0.5f, c3.Y + c3.Height * 0.5f);
            Assert.True(hitMid == 3 || hitMid == 4, $"hit mid CJK was {hitMid}");
            Assert.Equal(sample.Length, layout.HitTest(cEnd.X + 50f, cEnd.Y + 5f), "hit past end ");

            Rect[] sel = layout.SelectionRects(3, 5); // "世界"
            Assert.Equal(1, sel.Length, "selection rect count ");
            Assert.Greater(sel[0].W, 20f, "CJK selection width ");
            Assert.Near(c3.Y, sel[0].Y, 1e-3f, "caret Y matches selection Y ");
            Assert.Near(c3.Height, sel[0].H, 1e-3f, "caret H matches selection H ");
        });

        Test.Run("DirectWrite optical selection box wraps CJK + Latin ink symmetrically", () =>
        {
            using var dw = new DirectWriteEngine();
            using var ts = new TextSystem(dw);

            string sample = "欢迎体验 Luno TextArea 多行编辑器！\n支持中文输入法（IMM32）、自动换行与 Ctrl+C/V 剪贴板。";
            var style = new TextStyle("system-ui", 14f, FontWeight.Regular, false, 21f);
            Font primary = dw.ResolveFont(in style);
            Assert.Greater(primary.CapHeight, 5f, "DirectWrite populates CapHeight ");

            TextLayout layout = ts.Layout(sample, in style, maxWidth: 740f);
            int s0 = sample.IndexOf("输入法", StringComparison.Ordinal);
            Rect[] rects = layout.SelectionRects(s0, sample.Length);
            Assert.Equal(1, rects.Length, "line 2 selection count ");
            Rect sr = rects[0];
            LayoutLine line1 = layout.Lines[1];

            // Selection should be tightly inset within the 21px line box and balanced around glyph ink.
            Assert.True(sr.Y > line1.Top + 1f, $"selection top {sr.Y:F2} should trim top WinAscent slack above {line1.Top:F2}");
            Assert.True(sr.H < line1.Height - 1f, $"selection height {sr.H:F2} should be tighter than line height {line1.Height:F2}");

            float inkTop = float.MaxValue, inkBot = float.MinValue;
            foreach (ShapedRun run in line1.Runs)
            {
                foreach (ShapedGlyph g in run.Glyphs)
                {
                    if (g.Cluster < s0) continue;
                    GlyphBitmap bmp = dw.RasterizeGlyph(g.Font, g.GlyphId, 1f, 0f, subpixel: false);
                    if (bmp.IsEmpty) continue;
                    float top = line1.Baseline + g.Y + bmp.Top;
                    float bot = top + bmp.Height;
                    if (top < inkTop) inkTop = top;
                    if (bot > inkBot) inkBot = bot;
                }
            }
            float topPad = inkTop - sr.Y;
            float botPad = (sr.Y + sr.H) - inkBot;
            Assert.True(topPad >= 1f && topPad <= 4.5f, $"top margin {topPad:F2}px should be balanced");
            Assert.True(botPad >= 1f && botPad <= 4.5f, $"bottom margin {botPad:F2}px should be balanced");
            Assert.True(MathF.Abs(topPad - botPad) <= 2.5f, $"selection margins should be visually balanced (top={topPad:F2}, bot={botPad:F2})");
        });

        Test.Run("DirectWrite rasterizes Latin + CJK glyphs and paints Scene", () =>
        {
            using var dw = new DirectWriteEngine();
            using var ts = new TextSystem(dw);
            var scene = new Scene.Scene();

            string text = "Luno 桌面文本引擎";
            var style = new TextStyle("system-ui", 22f);
            var white = new Color(255, 255, 255, 255);
            var spans = new[]
            {
                new TextSpan(End: 5, Weight: FontWeight.Bold, Color: white),
                new TextSpan(End: text.Length, Color: new Color(230, 242, 255, 255)),
            };
            TextLayout layout = ts.Layout(text, in style, maxWidth: 400f, spans: spans);
            ts.Paint(scene, layout, 16f, 20f, scale: 1f, white);

            Assert.Greater(scene.Ops.Count, 0, "painted ops ");
            Assert.Greater(scene.Glyphs.Count, 5, "painted glyphs ");
            Assert.True(scene.MaskAtlas is not null && scene.MaskAtlas.Pix.Any(b => b > 0), "mask atlas has non-zero alpha");
            Assert.True(scene.Text.GammaRatios.LengthSquared() > 0f, "scene text params propagated");
        });

        Test.Run("DirectWrite handles color emoji and subpixel analysis", () =>
        {
            using var dw = new DirectWriteEngine();
            using var ts = new TextSystem(dw);
            var scene = new Scene.Scene();

            var style = new TextStyle("Segoe UI", 24f);
            TextLayout layout = ts.Layout("Hello 🚀 世界", in style, maxWidth: 0f);
            ts.Paint(scene, layout, 10f, 10f, scale: 1f, new Color(255, 255, 255, 255));

            Assert.Greater(scene.Glyphs.Count, 5, "emoji + text glyphs ");
            Assert.True(scene.MaskAtlas is not null && scene.MaskAtlas.Pix.Any(b => b > 0), "mask atlas non-empty");
            bool hasColorRun = layout.Lines.SelectMany(l => l.Runs).Any(r => r.Font.IsColor);
            if (hasColorRun)
                Assert.True(scene.ColorAtlas is not null && scene.ColorAtlas.Pix.Any(b => b > 0), "color atlas non-empty for color emoji");

            // Verify subpixel rasterization path executes cleanly.
            var subStyle = new TextStyle("system-ui", 16f);
            ShapedLine[] lines = dw.ShapeParagraph("Ag", in subStyle, ReadOnlySpan<TextSpan>.Empty, 0f);
            ShapedGlyph g0 = lines[0].Runs[0].Glyphs[0];
            GlyphBitmap sub = dw.RasterizeGlyph(g0.Font, g0.GlyphId, 1f, 0f, subpixel: true);
            Assert.Greater(sub.Width, 0, "subpixel glyph width ");
            Assert.Greater(sub.Height, 0, "subpixel glyph height ");
            Assert.True(sub.Pixels.Any(b => b > 0), "subpixel coverage non-empty");
        });

        Test.Run("Win32 clipboard reads and writes Unicode Chinese + English text", () =>
        {
            using var backend = new WindowsBackend();
            IClipboard clip = backend.Clipboard;
            string previous = clip.ReadText();
            try
            {
                const string sample = "Luno 剪贴板测试 · Clipboard 2026 🚀";
                clip.WriteText(sample);
                Assert.Equal(sample, clip.ReadText(), "clipboard round-trip ");
            }
            finally
            {
                clip.WriteText(previous);
            }
        });

        Test.Run("M8 Win32 struct sizes and file dialog filter buffer match x64 ABI", () =>
        {
            unsafe
            {
                if (IntPtr.Size == 8)
                {
                    Assert.Equal(152, sizeof(OPENFILENAMEW), "OPENFILENAMEW x64 size ");
                    Assert.Equal(976, sizeof(NOTIFYICONDATAW), "NOTIFYICONDATAW x64 size ");
                    Assert.Equal(32, sizeof(ICONINFO), "ICONINFO x64 size ");
                    Assert.Equal(32, sizeof(FLASHWINFO), "FLASHWINFO x64 size ");
                }
            }
            string filter = Win32FileDialogs.BuildFilterBuffer("PNG (*.png)|*.png|All (*.*)|*.*");
            Assert.Equal("PNG (*.png)\0*.png\0All (*.*)\0*.*\0\0", filter, "filter double-null ");
            using var backend = new WindowsBackend();
            Assert.True(backend.FileDialogs is not null, "backend.FileDialogs available");
            Assert.True(backend.Notifications.IsSupported, "Windows notifications supported");
            Assert.True(backend.AppIcon is not null, "backend.AppIcon available");
            Assert.Equal(Niif.Warning | Niif.NoSound, Win32NotificationCenter.MapInfoFlags(NotificationIcon.Warning, silent: true), "warning + silent flags ");
            Assert.Equal(Niif.Error, Win32NotificationCenter.MapInfoFlags(NotificationIcon.Error, silent: false), "error flags ");

            // Verify badge rendering, tray badge compositing, and native 32-bit alpha HICON creation/destruction on Windows.
            byte[] badge = Win32AppIcon.RenderBadgeRgba("3", 24);
            Assert.Equal(24 * 24 * 4, badge.Length, "badge RGBA byte length ");
            Assert.True(badge.Any(b => b == 235), "badge red circle rendered");
            byte[] baseIcon = new byte[16 * 16 * 4];
            for (int i = 0; i < baseIcon.Length; i += 4) { baseIcon[i] = 64; baseIcon[i + 1] = 132; baseIcon[i + 2] = 255; baseIcon[i + 3] = 255; }
            byte[] composited = Win32TrayIcon.CompositeIconWithBadge(baseIcon, 16, 16, "5", 32);
            Assert.Equal(32 * 32 * 4, composited.Length, "composited tray icon RGBA length ");
            Assert.True(composited.Any(b => b == 235), "composited tray icon includes red badge");
            nint hIcon = Win32AppIcon.CreateAlphaIconFromRgba(composited, 32, 32, 32);
            Assert.True(hIcon != 0, "native 32-bit alpha HICON created");
            Assert.True(Win32.DestroyIcon(hIcon) != 0, "HICON destroyed cleanly");
        });

        return Test.Exit();
    }
}
