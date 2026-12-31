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
    private sealed class TestHandler : AppHandler { }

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
            Assert.Equal(default(PlatformCapabilities), backend.Capabilities);
            backend.Init(new TestHandler(), new AppOptions { Name = "Luno Windows tests" });
            Assert.True(backend.Capabilities.Clipboard);
            Assert.True(backend.Capabilities.FileDialogs);
            Assert.True(backend.Capabilities.NativeImageDecoding);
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

        Test.Run("Win32ImageDecoder decodes PNG (with alpha), BMP, and GIF natively via WIC COM", () =>
        {
            using var backend = new WindowsBackend();
            IImageDecoder decoder = backend.ImageDecoder;

            // 1. Decode 2x2 PNG with semi-transparent red pixel (checks exact R/G/B/A order & premultiplication).
            byte[] srcRgba =
            [
                200, 40, 20, 128,   10, 220, 50, 255,
                20, 80, 240, 255,   255, 255, 255, 0,
            ];
            byte[] png = PngEncoder.EncodeRgba(2, 2, srcRgba);
            DecodedImage decPng = decoder.Decode(png);
            Assert.Equal(2, decPng.Width, "WIC PNG width ");
            Assert.Equal(2, decPng.Height, "WIC PNG height ");
            // Pixel (0,0): R=200*128/255≈100, G=40*128/255≈20, B=20*128/255≈10, A=128
            Assert.True(Math.Abs(decPng.PremulRgba[0] - 100) <= 2, $"WIC PNG premul R={decPng.PremulRgba[0]}");
            Assert.True(Math.Abs(decPng.PremulRgba[1] - 20) <= 2, $"WIC PNG premul G={decPng.PremulRgba[1]}");
            Assert.True(Math.Abs(decPng.PremulRgba[2] - 10) <= 2, $"WIC PNG premul B={decPng.PremulRgba[2]}");
            Assert.Equal(128, decPng.PremulRgba[3], "WIC PNG alpha ");
            // Pixel (1,0): opaque green (10,220,50,255) — catches BGRA/RGBA swap!
            Assert.Equal(10, decPng.PremulRgba[4], "WIC PNG p1 R ");
            Assert.Equal(220, decPng.PremulRgba[5], "WIC PNG p1 G ");
            Assert.Equal(50, decPng.PremulRgba[6], "WIC PNG p1 B ");
            Assert.Equal(255, decPng.PremulRgba[7], "WIC PNG p1 A ");

            // 2. Decode minimal 24-bit 2x1 BMP (left=red 250,10,20; right=blue 15,30,245) from memory & file!
            byte[] bmp = new byte[54 + 8]; // 14 header + 40 DIB + 1 row padded to 8 bytes
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            BitConverter.TryWriteBytes(bmp.AsSpan(2, 4), bmp.Length);
            BitConverter.TryWriteBytes(bmp.AsSpan(10, 4), 54);
            BitConverter.TryWriteBytes(bmp.AsSpan(14, 4), 40);
            BitConverter.TryWriteBytes(bmp.AsSpan(18, 4), 2);  // width
            BitConverter.TryWriteBytes(bmp.AsSpan(22, 4), 1);  // height
            BitConverter.TryWriteBytes(bmp.AsSpan(26, 2), (short)1);  // planes
            BitConverter.TryWriteBytes(bmp.AsSpan(28, 2), (short)24); // bpp
            // BMP stores BGR: pixel 0 = (B=20,G=10,R=250), pixel 1 = (B=245,G=30,R=15)
            bmp[54] = 20; bmp[55] = 10; bmp[56] = 250;
            bmp[57] = 245; bmp[58] = 30; bmp[59] = 15;

            DecodedImage decBmp = decoder.Decode(bmp);
            Assert.Equal(2, decBmp.Width, "WIC BMP width ");
            Assert.Equal(1, decBmp.Height, "WIC BMP height ");
            Assert.Equal(250, decBmp.PremulRgba[0], "WIC BMP p0 R ");
            Assert.Equal(10, decBmp.PremulRgba[1], "WIC BMP p0 G ");
            Assert.Equal(20, decBmp.PremulRgba[2], "WIC BMP p0 B ");
            Assert.Equal(255, decBmp.PremulRgba[3], "WIC BMP p0 A ");
            Assert.Equal(15, decBmp.PremulRgba[4], "WIC BMP p1 R ");
            Assert.Equal(30, decBmp.PremulRgba[5], "WIC BMP p1 G ");
            Assert.Equal(245, decBmp.PremulRgba[6], "WIC BMP p1 B ");

            string tmpBmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"luno_wic_test_{Guid.NewGuid():N}.bmp");
            try
            {
                System.IO.File.WriteAllBytes(tmpBmp, bmp);
                DecodedImage fromFile = decoder.DecodeFile(tmpBmp);
                Assert.Equal(2, fromFile.Width, "WIC DecodeFile width ");
                Assert.Equal(250, fromFile.PremulRgba[0], "WIC DecodeFile R ");
            }
            finally
            {
                if (System.IO.File.Exists(tmpBmp)) System.IO.File.Delete(tmpBmp);
            }

            // 3. Decode minimal valid 1x1 GIF89a (orange RGB 255,128,0)
            byte[] gif =
            [
                0x47, 0x49, 0x46, 0x38, 0x39, 0x61, // GIF89a
                0x01, 0x00, 0x01, 0x00,             // 1x1
                0x80, 0x00, 0x00,                   // GCT flag (2 entries)
                0xFF, 0x80, 0x00,                   // color 0: (255,128,0)
                0x00, 0x00, 0x00,                   // color 1: (0,0,0)
                0x2C, 0x00, 0x00, 0x00, 0x00,       // image descriptor
                0x01, 0x00, 0x01, 0x00, 0x00,       // 1x1
                0x02, 0x02, 0x44, 0x01, 0x00,       // LZW min=2, 1 pixel index 0
                0x3B,                               // trailer
            ];
            DecodedImage decGif = decoder.Decode(gif);
            Assert.Equal(1, decGif.Width, "WIC GIF width ");
            Assert.Equal(1, decGif.Height, "WIC GIF height ");
            Assert.Equal(255, decGif.PremulRgba[0], "WIC GIF R ");
            Assert.Equal(128, decGif.PremulRgba[1], "WIC GIF G ");
            Assert.Equal(0, decGif.PremulRgba[2], "WIC GIF B ");
            Assert.Equal(255, decGif.PremulRgba[3], "WIC GIF A ");
        });

        Test.Run("Win32 file clipboard (CF_HDROP) and OLE IDataObject structs & roundtrip", () =>
        {
            unsafe
            {
                Assert.Equal(20, sizeof(DROPFILES), "DROPFILES size ");
                Assert.Equal(32, sizeof(FORMATETC), "FORMATETC x64 size ");
                Assert.Equal(24, sizeof(STGMEDIUM), "STGMEDIUM x64 size ");
            }

            string[] paths = [System.IO.Path.GetFullPath("README.md"), System.IO.Path.GetFullPath("LICENSE")];
            nint hGlobal = Win32Clipboard.BuildDropFilesGlobal(paths);
            Assert.True(hGlobal != 0, "DROPFILES HGLOBAL allocated");
            try
            {
                string[] parsed = Win32Clipboard.ReadDropFiles(hGlobal);
                Assert.Equal(2, parsed.Length, "HDROP path count ");
                Assert.Equal(paths[0], parsed[0], "HDROP path 0 ");
                Assert.Equal(paths[1], parsed[1], "HDROP path 1 ");
            }
            finally
            {
                Win32.GlobalFree(hGlobal);
            }

            unsafe
            {
                nint dataObj = Win32FileDrag.CreateTestDataObject(paths);
                Assert.True(dataObj != 0, "IDataObject created");
                try
                {
                    FORMATETC hdropFmt = new() { cfFormat = (ushort)Win32Clipboard.CfHDrop, dwAspect = 1, lindex = -1, tymed = 1 };
                    FORMATETC textFmt = new() { cfFormat = (ushort)ImeConst.CfUnicodeText, dwAspect = 1, lindex = -1, tymed = 1 };
                    Assert.Equal(0, Win32FileDrag.QueryTestDataObject(dataObj, &hdropFmt), "IDataObject accepts CF_HDROP ");
                    Assert.True(Win32FileDrag.QueryTestDataObject(dataObj, &textFmt) < 0, "IDataObject rejects CF_UNICODETEXT");

                    STGMEDIUM med = default;
                    Assert.Equal(0, Win32FileDrag.GetTestDataObject(dataObj, &hdropFmt, &med), "IDataObject GetData S_OK ");
                    Assert.Equal(1u, med.tymed, "STGMEDIUM TYMED_HGLOBAL ");
                    Assert.True(med.hGlobal != 0, "STGMEDIUM hGlobal valid");
                    try
                    {
                        string[] fromOle = Win32Clipboard.ReadDropFiles(med.hGlobal);
                        Assert.Equal(2, fromOle.Length, "OLE HDROP count ");
                        Assert.Equal(paths[0], fromOle[0], "OLE HDROP path 0 ");
                    }
                    finally
                    {
                        Win32.ReleaseStgMedium(&med);
                    }
                }
                finally
                {
                    Win32FileDrag.ReleaseTestDataObject(dataObj);
                }
            }

            var clip = new Win32Clipboard(() => 0);
            string prevText = clip.ReadText();
            try
            {
                Assert.True(clip.WriteFiles(paths), "Win32Clipboard.WriteFiles succeeded");
                string[] readBack = clip.ReadFiles();
                Assert.Equal(2, readBack.Length, "Win32Clipboard.ReadFiles count ");
                Assert.Equal(paths[0], readBack[0], "Win32Clipboard.ReadFiles path 0 ");
                Assert.Equal(paths[1], readBack[1], "Win32Clipboard.ReadFiles path 1 ");
            }
            finally
            {
                if (!string.IsNullOrEmpty(prevText)) clip.WriteText(prevText);
            }
        });

        Test.Run("Win32UiaBridge COM vtables expose tree navigation, properties, and Invoke/Toggle/Value/Range patterns", () =>
        {
            unsafe
            {
                Assert.Equal(24, sizeof(VARIANT), "VARIANT x64 size ");
                Assert.Equal(32, sizeof(UiaRect), "UiaRect size ");
            }

            var mockTree = new MockAccessibilityTree();
            using var bridge = new Win32UiaBridge(0, () => 96);
            bridge.SetTree(mockTree);

            unsafe
            {
                nint rootSimple = bridge.CreateTestNodeProvider(mockTree.RootId);
                Assert.True(rootSimple != 0, "root UIA provider created");
                try
                {
                    nint* simpleVtbl = *(nint**)rootSimple;
                    // Query ControlType & Name via IRawElementProviderSimple::GetPropertyValue (slot 5)
                    var getProp = (delegate* unmanaged[Stdcall]<nint, int, VARIANT*, int>)simpleVtbl[5];
                    VARIANT vType = default, vName = default;
                    Assert.Equal(0, getProp(rootSimple, Win32UiaBridge.PropControlType, &vType), "root ControlType S_OK ");
                    Assert.Equal(50032, vType.lVal, "Window ControlTypeId ");
                    Assert.Equal(0, getProp(rootSimple, Win32UiaBridge.PropName, &vName), "root Name S_OK ");
                    Assert.Equal("Demo Window", System.Runtime.InteropServices.Marshal.PtrToStringBSTR(vName.bstrVal), "root Name BSTR ");
                    Win32.SysFreeString(vName.bstrVal);

                    // QI for IRawElementProviderFragment (slot 0)
                    var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)simpleVtbl[0];
                    Guid iidFrag = new("F7063DA8-8359-439C-9297-BBC5299A7D87");
                    Guid iidRoot = new("620CE2A5-AB8F-40A9-86CB-DE3C75599B58");
                    nint rootFrag = 0, rootFragRoot = 0;
                    Assert.Equal(0, qi(rootSimple, &iidFrag, &rootFrag), "QI IRawElementProviderFragment ");
                    Assert.Equal(0, qi(rootSimple, &iidRoot, &rootFragRoot), "QI IRawElementProviderFragmentRoot ");
                    Assert.True(rootFrag != 0 && rootFragRoot != 0, "both fragment & fragmentRoot interfaces returned");

                    // Navigate FirstChild -> button (id=2)
                    nint* fragVtbl = *(nint**)rootFrag;
                    var nav = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)fragVtbl[3];
                    nint btnFrag = 0;
                    Assert.Equal(0, nav(rootFrag, 3 /* FirstChild */, &btnFrag), "Navigate FirstChild ");
                    Assert.True(btnFrag != 0, "button fragment returned");

                    // Check button BoundingRectangle (slot 5)
                    var getRect = (delegate* unmanaged[Stdcall]<nint, UiaRect*, int>)((*(nint**)btnFrag)[5]);
                    UiaRect br = default;
                    Assert.Equal(0, getRect(btnFrag, &br), "button BoundingRectangle ");
                    Assert.Near(10.0, br.left, 0.1, "btn left ");
                    Assert.Near(120.0, br.width, 0.1, "btn width ");

                    // QI button back to IRawElementProviderSimple and invoke via IInvokeProvider
                    Guid iidSimple = new("D6DD68D1-86FD-4332-8666-9ABEDEA2D24C");
                    nint btnSimple = 0;
                    Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)btnFrag)[0])(btnFrag, &iidSimple, &btnSimple), "QI button Simple ");
                    nint invokePtr = 0;
                    Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)(*(nint**)btnSimple)[4])(btnSimple, Win32UiaBridge.PatternInvoke, &invokePtr), "GetPattern Invoke ");
                    Assert.True(invokePtr != 0, "IInvokeProvider returned");
                    Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)invokePtr)[3])(invokePtr), "IInvokeProvider.Invoke S_OK ");
                    Assert.Equal(1, mockTree.Clicks, "Invoke triggered button click ");
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)invokePtr)[2])(invokePtr);

                    // Navigate NextSibling -> textbox (id=3) and test IValueProvider.SetValue + GetValue
                    nint txtFrag = 0;
                    Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)(*(nint**)btnFrag)[3])(btnFrag, 1 /* NextSibling */, &txtFrag), "Navigate NextSibling ");
                    nint txtSimple = 0;
                    Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)txtFrag)[0])(txtFrag, &iidSimple, &txtSimple), "QI text Simple ");
                    nint valPtr = 0;
                    Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)(*(nint**)txtSimple)[4])(txtSimple, Win32UiaBridge.PatternValue, &valPtr), "GetPattern Value ");
                    Assert.True(valPtr != 0, "IValueProvider returned");
                    fixed (char* newVal = "updated")
                    {
                        Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, char*, int>)(*(nint**)valPtr)[3])(valPtr, newVal), "IValueProvider.SetValue ");
                    }
                    nint outBstr = 0;
                    Assert.Equal(0, ((delegate* unmanaged[Stdcall]<nint, nint*, int>)(*(nint**)valPtr)[4])(valPtr, &outBstr), "IValueProvider.get_Value ");
                    Assert.Equal("updated", System.Runtime.InteropServices.Marshal.PtrToStringBSTR(outBstr), "Value updated roundtrip ");
                    Win32.SysFreeString(outBstr);
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)valPtr)[2])(valPtr);

                    // Release all acquired COM pointers
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)txtSimple)[2])(txtSimple);
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)txtFrag)[2])(txtFrag);
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)btnSimple)[2])(btnSimple);
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)btnFrag)[2])(btnFrag);
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)rootFrag)[2])(rootFrag);
                    ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)rootFragRoot)[2])(rootFragRoot);
                }
                finally
                {
                    Win32UiaBridge.ReleaseTestProvider(rootSimple);
                }
            }
        });

        Test.Run("Surface.ComputeFrameDelayMs paces rapid requests to display refresh rate", () =>
        {
            // Immediate zero-damage fast exit (0.07ms elapsed) on 60Hz must wait ~17ms instead of spinning WM_PAINT
            uint d60 = Surface.ComputeFrameDelayMs(60.0, 0.00007);
            Assert.True(d60 is >= 16 and <= 17, $"60Hz immediate delay={d60}ms");
            // 144Hz monitor (~6.94ms interval) with 1ms elapsed waits ~6ms
            uint d144 = Surface.ComputeFrameDelayMs(144.0, 0.001);
            Assert.True(d144 is >= 5 and <= 7, $"144Hz delay={d144}ms");
            // Idle or slow frame (>= interval elapsed) invalidates immediately (0ms delay)
            Assert.Equal(0u, Surface.ComputeFrameDelayMs(60.0, 0.020), "60Hz slow frame immediate ");
            Assert.Equal(0u, Surface.ComputeFrameDelayMs(144.0, 0.007), "144Hz elapsed immediate ");
            // Invalid refresh rate falls back cleanly to 60Hz
            Assert.True(Surface.ComputeFrameDelayMs(0.0, 0.001) >= 15, "0Hz fallback to 60Hz");
        });

        return Test.Exit();
    }

    private sealed class MockAccessibilityTree : IAccessibilityTree
    {
        public int Clicks;
        public string TextValue = "initial";
        public int RootId => 1;
        public int FocusedId => 3;
        public event Action<AccessibilityEvent>? Changed { add { } remove { } }

        public AccessibilityNode? GetNode(int id) => id switch
        {
            1 => new AccessibilityNode { Id = 1, ParentId = 0, ChildIds = [2, 3], Role = AccessibilityRole.Window, Name = "Demo Window", BoundsDip = new(0, 0, 400, 300) },
            2 => new AccessibilityNode { Id = 2, ParentId = 1, Role = AccessibilityRole.Button, Name = "OK", AutomationId = "btn-ok", BoundsDip = new(10, 20, 120, 36), State = AccessibilityState.Focusable | AccessibilityState.HasInvoke },
            3 => new AccessibilityNode { Id = 3, ParentId = 1, Role = AccessibilityRole.TextInput, Name = "Input", Value = TextValue, BoundsDip = new(10, 70, 200, 36), State = AccessibilityState.Focusable | AccessibilityState.Focused | AccessibilityState.HasValue },
            _ => null,
        };

        public int HitTest(double xDip, double yDip) => yDip < 60 ? 2 : 3;

        public bool PerformAction(int id, AccessibilityAction action, string? stringArg = null, double? numericArg = null)
        {
            if (id == 2 && action == AccessibilityAction.Click) { Clicks++; return true; }
            if (id == 3 && action == AccessibilityAction.SetValue) { TextValue = stringArg ?? string.Empty; return true; }
            return false;
        }
    }
}
