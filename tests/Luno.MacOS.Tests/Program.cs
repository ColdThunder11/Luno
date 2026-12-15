// Unit and macOS platform tests for Luno.MacOS (Cocoa/CoreText) and Luno.Metal (native Metal).
// ABI layout, key-map, filter-parser, and MSL shader integrity tests run on every OS;
// live Apple GPU Metal parity & CoreText tests run automatically on macOS.

using System;
using System.Linq;
using System.Numerics;
using Luno.Core;
using Luno.Gpu;
using Luno.MacOS;
using Luno.MacOS.Interop;
using Luno.MacOS.Text;
using Luno.Metal;
using Luno.Metal.Interop;
using Luno.Platform;
using Luno.Raster;
using Luno.Scene;
using Luno.Testing;
using Luno.Text;

namespace Luno.MacOS.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("Metal & CoreGraphics 64-bit struct layouts match macOS ABI", () =>
        {
            unsafe
            {
                if (IntPtr.Size == 8)
                {
                    Assert.Equal(48, sizeof(MTLRegion), "MTLRegion size ");
                    Assert.Equal(32, sizeof(MTLScissorRect), "MTLScissorRect size ");
                    Assert.Equal(32, sizeof(MTLClearColor), "MTLClearColor size ");
                    Assert.Equal(48, sizeof(MTLViewport), "MTLViewport size ");
                    Assert.Equal(48, sizeof(MTLPassConstants), "MTLPassConstants size ");
                    Assert.Equal(224, sizeof(GpuInstance), "GpuInstance size ");
                    Assert.Equal(16, sizeof(CGPoint), "CGPoint size ");
                    Assert.Equal(16, sizeof(Luno.MacOS.Interop.CGSize), "CGSize size ");
                    Assert.Equal(32, sizeof(Luno.MacOS.Interop.CGRect), "CGRect size ");
                    Assert.Equal(16, sizeof(CFRange), "CFRange size ");
                    Assert.Equal(48, sizeof(CGAffineTransform), "CGAffineTransform size ");
                    Assert.Equal(80, sizeof(CFRunLoopSourceContext), "CFRunLoopSourceContext size ");
                }
            }
        });

        Test.Run("Embedded shader.metal contains all entry points and 224-byte Inst layout", () =>
        {
            string msl = BuiltinMetalShaders.Source;
            Assert.True(msl.Length > 15_000, $"expected full MSL shader source, got {msl.Length} chars");
            Assert.True(msl.Contains("struct Inst {"), "struct Inst present");
            Assert.True(msl.Contains("vertex VSOut vs("), "vertex vs present");
            Assert.True(msl.Contains("fragment PSOut ps("), "fragment ps present");
            Assert.True(msl.Contains("vertex PassVSOut passVS("), "vertex passVS present");
            Assert.True(msl.Contains("fragment float4 down("), "fragment down present");
            Assert.True(msl.Contains("fragment float4 blur("), "fragment blur present");
            Assert.True(msl.Contains("fragment float4 clearPS("), "fragment clearPS present");
            Assert.True(msl.Contains("[[color(0), index(1)]]"), "dual-source PSOut alpha index(1) present");
        });

        Test.Run("MacKeyMap translates Carbon key codes, modifiers, and file filter extensions", () =>
        {
            Assert.Equal(Key.A, MacKeyMap.TranslateKeyCode(0x00), "A ");
            Assert.Equal(Key.Z, MacKeyMap.TranslateKeyCode(0x06), "Z ");
            Assert.Equal(Key.D0, MacKeyMap.TranslateKeyCode(0x1D), "0 ");
            Assert.Equal(Key.D9, MacKeyMap.TranslateKeyCode(0x19), "9 ");
            Assert.Equal(Key.Enter, MacKeyMap.TranslateKeyCode(0x24), "Return ");
            Assert.Equal(Key.Tab, MacKeyMap.TranslateKeyCode(0x30), "Tab ");
            Assert.Equal(Key.Space, MacKeyMap.TranslateKeyCode(0x31), "Space ");
            Assert.Equal(Key.Backspace, MacKeyMap.TranslateKeyCode(0x33), "Backspace ");
            Assert.Equal(Key.Escape, MacKeyMap.TranslateKeyCode(0x35), "Escape ");
            Assert.Equal(Key.Delete, MacKeyMap.TranslateKeyCode(0x75), "Forward Delete ");
            Assert.Equal(Key.Left, MacKeyMap.TranslateKeyCode(0x7B), "Left ");
            Assert.Equal(Key.Right, MacKeyMap.TranslateKeyCode(0x7C), "Right ");
            Assert.Equal(Key.Down, MacKeyMap.TranslateKeyCode(0x7D), "Down ");
            Assert.Equal(Key.Up, MacKeyMap.TranslateKeyCode(0x7E), "Up ");
            Assert.Equal(Key.F1, MacKeyMap.TranslateKeyCode(0x7A), "F1 ");
            Assert.Equal(Key.F12, MacKeyMap.TranslateKeyCode(0x6F), "F12 ");

            Modifiers all = MacKeyMap.TranslateModifiers(
                MacKeyMap.FlagShift | MacKeyMap.FlagControl | MacKeyMap.FlagOption | MacKeyMap.FlagCommand);
            Assert.Equal(Modifiers.Shift | Modifiers.Ctrl | Modifiers.Alt | Modifiers.Super, all, "all modifiers ");

            string[] pngJpg = MacKeyMap.ParseAllowedExtensions("Images (*.png;*.jpg)|*.png;*.jpg");
            Assert.Equal(2, pngJpg.Length, "two extensions ");
            Assert.Equal("png", pngJpg[0], "ext0 ");
            Assert.Equal("jpg", pngJpg[1], "ext1 ");

            string[] wildcard = MacKeyMap.ParseAllowedExtensions("PNG (*.png)|*.png|All Files (*.*)|*.*");
            Assert.Equal(0, wildcard.Length, "wildcard yields unrestricted list ");

            string script = MacOSNotificationCenter.BuildAppleScript("Luno \"提醒\"", "内容\\测试\n换行", silent: false);
            Assert.Equal("display notification \"内容\\\\测试 换行\" with title \"Luno \\\"提醒\\\"\" sound name \"default\"", script, "applescript with sound ");
            string silentScript = MacOSNotificationCenter.BuildAppleScript("Title", "Body", silent: true);
            Assert.Equal("display notification \"Body\" with title \"Title\"", silentScript, "silent applescript ");

            using var macBackend = new MacOSBackend();
            Assert.Equal(default(PlatformCapabilities), macBackend.Capabilities, "before init ");
            Assert.True(macBackend.AppIcon is not null, "macOS AppIcon (Dock) available");
            Assert.True(macBackend.Notifications is not null, "macOS Notifications available");
            Assert.True(macBackend.AppMenu is not null, "macOS AppMenu available");

            (string k1, nuint m1) = MacOSAppMenu.ParseShortcut("Cmd+S");
            Assert.Equal("s", k1, "Cmd+S key ");
            Assert.Equal((nuint)(1 << 20), m1, "Cmd+S mask ");
            (string k2, nuint m2) = MacOSAppMenu.ParseShortcut("Cmd+Shift+Z");
            Assert.Equal("z", k2, "Cmd+Shift+Z key ");
            Assert.Equal((nuint)((1 << 20) | (1 << 17)), m2, "Cmd+Shift+Z mask ");
            (string k3, nuint m3) = MacOSAppMenu.ParseShortcut("Ctrl+Opt+Comma");
            Assert.Equal(",", k3, "Ctrl+Opt+Comma key ");
            Assert.Equal((nuint)((1 << 18) | (1 << 19)), m3, "Ctrl+Opt+Comma mask ");

            Assert.Equal("AXButton", MacOSAccessibilityBridge.RoleName(AccessibilityRole.Button), "AXButton ");
            Assert.Equal("AXCheckBox", MacOSAccessibilityBridge.RoleName(AccessibilityRole.Switch), "Switch AXRole ");
            Assert.Equal("AXSwitch", MacOSAccessibilityBridge.SubroleName(AccessibilityRole.Switch, AccessibilityState.None), "Switch AXSubrole ");
            Assert.Equal("AXSecureTextField", MacOSAccessibilityBridge.SubroleName(AccessibilityRole.TextInput, AccessibilityState.Password), "Password AXSubrole ");
            Assert.Equal("AXTextArea", MacOSAccessibilityBridge.RoleName(AccessibilityRole.TextArea), "AXTextArea ");
            Assert.Equal("AXSlider", MacOSAccessibilityBridge.RoleName(AccessibilityRole.Slider), "AXSlider ");
            Assert.Equal("AXTable", MacOSAccessibilityBridge.RoleName(AccessibilityRole.DataGrid), "AXTable ");
            Assert.Equal("AXOutline", MacOSAccessibilityBridge.RoleName(AccessibilityRole.Tree), "AXOutline ");
            Assert.Equal("AXSheet", MacOSAccessibilityBridge.RoleName(AccessibilityRole.Dialog), "AXSheet ");
            Assert.Equal("AXDialog", MacOSAccessibilityBridge.SubroleName(AccessibilityRole.Dialog, AccessibilityState.Modal), "AXDialog subrole ");
            Assert.Equal("", MacOSTrayIcon.FormatMenuBarTitle("", "", hasImage: true, "Luno"), "icon-only menu bar title ");
            Assert.Equal(" 3", MacOSTrayIcon.FormatMenuBarTitle("", "3", hasImage: true, "Luno"), "icon + badge menu bar title ");
            Assert.Equal(" Luno (99+)", MacOSTrayIcon.FormatMenuBarTitle("Luno", "99+", hasImage: true, "Tip"), "icon + title + badge ");
            Assert.Equal("Lu", MacOSTrayIcon.FormatMenuBarTitle("", "", hasImage: false, "Luno"), "fallback 2-char title ");
        });

        if (!OperatingSystem.IsMacOS())
        {
            Console.WriteLine("skip [macOS] live Metal GPU parity & CoreText tests (requires macOS host)");
            return Test.Exit();
        }

        Test.Run("[macOS] native capability probes handle absent selectors", () =>
        {
            ObjC.EnsureLoaded();
            Assert.True(ObjC.RespondsTo(ObjC.GetClass("NSApplication"), "sharedApplication"));
            Assert.False(ObjC.RespondsTo(0, "sharedApplication"));
            Assert.False(ObjC.RespondsTo(ObjC.GetClass("NSApplication"), "lunoMissingSelector:"));
            Assert.False(ObjC.InstancesRespondTo("LunoMissingClass", "init"));
            Assert.True(MacOSClipboard.IsSupported);
            Assert.True(MacOSFileDialogs.IsSupported);
            Assert.True(MacOSTrayIcon.IsSupported);
            Assert.True(ObjC.HasImageIO);
        });

        Test.Run("[macOS] file URLs round-trip through a private pasteboard", () =>
        {
            ObjC.EnsureLoaded();
            nint pool = ObjC.PushPool();
            try
            {
                nint board = ObjC.SendNint(ObjC.GetClass("NSPasteboard"), ObjC.Sel("pasteboardWithUniqueName"));
                try
                {
                    string[] paths = ["/tmp/Luno test #1.txt", "/tmp/文档.txt"];
                    Assert.True(MacFileUrls.Write(board, paths));
                    Assert.False(MacFileUrls.Write(board, ["relative.txt"]));
                    Assert.True(MacFileUrls.Read(board).SequenceEqual(paths));
                }
                finally { ObjC.SendVoid(board, ObjC.Sel("releaseGlobally")); }
            }
            finally { ObjC.PopPool(pool); }
        });

        if (Environment.GetEnvironmentVariable("LUNO_SKIP_METAL") == "1")
        {
            Console.WriteLine("skip [macOS] Metal GPU parity (LUNO_SKIP_METAL=1)");
        }
        else
        {
            Test.Run("[macOS] Metal compiles shader.metal and achieves CPU pixel parity (fills, gradients, backdrop blur)", () =>
            {
                Assert.True(MetalDevice.IsAvailable());
                using var device = MetalDevice.CreateSystemDefault();
                Console.WriteLine($"  Metal GPU: {device.DeviceName}");
                using var metal = new MetalOffscreenRenderer(device);

                var scene = new Scene.Scene { Width = 240, Height = 160, Clear = new Color(18, 24, 38, 255) };
                scene.Ops.Add(new Op
                {
                    Kind = OpKind.Fill,
                    Rect = new Rect(16, 16, 208, 128),
                    Radii = new Vector4(18),
                    Continuous = true,
                    Paint = Paint.Oklab,
                    Color = new Color(40, 100, 230, 255),
                    Color2 = new Color(180, 60, 170, 255),
                    Gradient = new Vector4(16, 16, 224, 144),
                });
                scene.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 10f });
                scene.Ops.Add(new Op
                {
                    Kind = OpKind.Effect,
                    Rect = new Rect(48, 36, 144, 88),
                    Radii = new Vector4(14),
                    Continuous = true,
                    Start = 0,
                });

                byte[] gpu = metal.RenderToBgra(scene);
                var cpu = new RasterImage(scene.Width, scene.Height);
                new RasterRenderer().Render(cpu, scene);

                int maxDiff = 0;
                int over2 = 0;
                int total = scene.Width * scene.Height;
                for (int i = 0; i < total; i++)
                {
                    int off = i * 4;
                    int d = Math.Max(
                        Math.Max(Math.Abs(gpu[off] - cpu.Pixels[off]), Math.Abs(gpu[off + 1] - cpu.Pixels[off + 1])),
                        Math.Max(Math.Abs(gpu[off + 2] - cpu.Pixels[off + 2]), Math.Abs(gpu[off + 3] - cpu.Pixels[off + 3])));
                    if (d > maxDiff) maxDiff = d;
                    if (d > 2) over2++;
                }
                Console.WriteLine($"  Metal vs CPU parity: maxDiff={maxDiff}/255, over2={over2}/{total}");
                Assert.True(maxDiff <= 24, $"maxDiff={maxDiff} exceeded 24");
                Assert.True(over2 <= total / 200, $"over2={over2} exceeded 0.5%");
            });
        }

        Test.Run("[macOS] CoreTextEngine shapes and rasterizes mixed CJK + English text", () =>
        {
            using var ct = new CoreTextEngine();
            using var ts = new TextSystem(ct);
            var style = new TextStyle("system-ui", 18f);
            TextLayout layout = ts.Layout("Luno 原生 Metal + CoreText 中文混排", in style, maxWidth: 260f);
            Assert.Greater(layout.Lines.Length, 0, "shaped lines ");
            Assert.Greater(layout.Width, 60f, "layout width ");

            var scene = new Scene.Scene();
            ts.Paint(scene, layout, 10f, 10f, scale: 2f, new Color(255, 255, 255, 255));
            Assert.Greater(scene.Glyphs.Count, 5, "painted glyphs ");
            Assert.True(scene.MaskAtlas is not null && scene.MaskAtlas.Pix.Any(b => b > 0), "mask atlas non-empty");
        });

        return Test.Exit();
    }
}
