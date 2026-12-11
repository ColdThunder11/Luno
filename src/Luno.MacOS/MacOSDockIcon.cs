// Native macOS Dock Icon controller (IAppIcon):
//   - SetIcon: RGBA8888 -> CGImage -> NSImage -> NSApp.setApplicationIconImage:
//   - SetBadge: NSApp.dockTile.setBadgeLabel: + display
//   - SetProgress: custom NSView + NSImageView + two NSBox track/fill subviews on NSApp.dockTile
//   - RequestAttention / CancelAttention: NSApp.requestUserAttention: / cancelUserAttentionRequest:

using System;
using Luno.MacOS.Interop;
using Luno.Platform;

namespace Luno.MacOS;

internal sealed unsafe class MacOSDockIcon : IAppIcon, IDisposable
{
    private const nuint NSCriticalRequest = 0;
    private const nuint NSInformationalRequest = 10;
    private const uint CGBitmapByteOrder32Big = 4u << 12;
    private const uint CGImageAlphaPremultipliedLast = 1u;

    private nint _dockView;
    private nint _dockIconView;
    private nint _dockTrackBox;
    private nint _dockFillBox;
    private nint _attentionRequestId = -1;
    private bool _disposed;

    public void SetIcon(ReadOnlySpan<byte> rgbaPixels, int width, int height)
    {
        if (_disposed || !OperatingSystem.IsMacOS()) return;
        ObjC.EnsureLoaded();

        nint pool = ObjC.PushPool();
        try
        {
            nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            if (nsApp == 0) return;

            if (rgbaPixels.IsEmpty || width <= 0 || height <= 0 || rgbaPixels.Length < width * height * 4)
            {
                ObjC.SendVoid(nsApp, ObjC.Sel("setApplicationIconImage:"), 0);
                RefreshDockProgressIcon(nsApp);
                return;
            }

            // Premultiply straight RGBA8888 into a temporary buffer for CoreGraphics.
            byte[] premul = new byte[width * height * 4];
            for (int i = 0; i < premul.Length; i += 4)
            {
                byte a = rgbaPixels[i + 3];
                if (a == 255)
                {
                    premul[i] = rgbaPixels[i];
                    premul[i + 1] = rgbaPixels[i + 1];
                    premul[i + 2] = rgbaPixels[i + 2];
                    premul[i + 3] = 255;
                }
                else if (a > 0)
                {
                    premul[i] = (byte)((rgbaPixels[i] * a + 127) / 255);
                    premul[i + 1] = (byte)((rgbaPixels[i + 1] * a + 127) / 255);
                    premul[i + 2] = (byte)((rgbaPixels[i + 2] * a + 127) / 255);
                    premul[i + 3] = a;
                }
            }

            nint cs = ObjC.CGColorSpaceCreateWithName(ObjC.KCGColorSpaceSRGB);
            fixed (byte* p = premul)
            {
                nint ctx = ObjC.CGBitmapContextCreate(p, (nuint)width, (nuint)height, 8, (nuint)(width * 4), cs, CGBitmapByteOrder32Big | CGImageAlphaPremultipliedLast);
                if (ctx != 0)
                {
                    nint cgImg = ObjC.CGBitmapContextCreateImage(ctx);
                    if (cgImg != 0)
                    {
                        nint nsImgAlloc = ObjC.SendNint(ObjC.GetClass("NSImage"), ObjC.Sel("alloc"));
                        nint nsImg = ObjC.SendInitWithCGImage(nsImgAlloc, ObjC.Sel("initWithCGImage:size:"), cgImg, new CGSize(width, height));
                        if (nsImg != 0)
                        {
                            ObjC.SendVoid(nsApp, ObjC.Sel("setApplicationIconImage:"), nsImg);
                            ObjC.Release(nsImg);
                        }
                        ObjC.CGImageRelease(cgImg);
                    }
                    ObjC.CGContextRelease(ctx);
                }
            }
            ObjC.CGColorSpaceRelease(cs);
            RefreshDockProgressIcon(nsApp);
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void SetBadge(string? label)
    {
        if (_disposed || !OperatingSystem.IsMacOS()) return;
        ObjC.EnsureLoaded();

        nint pool = ObjC.PushPool();
        try
        {
            nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            nint tile = nsApp != 0 ? ObjC.SendNint(nsApp, ObjC.Sel("dockTile")) : 0;
            if (tile == 0) return;

            nint nsStr = string.IsNullOrWhiteSpace(label) ? 0 : ObjC.NSString(label.Trim());
            ObjC.SendVoid(tile, ObjC.Sel("setBadgeLabel:"), nsStr);
            ObjC.SendVoid(tile, ObjC.Sel("display"));
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void SetProgress(AppIconProgressState state, double value = 0.0)
    {
        if (_disposed || !OperatingSystem.IsMacOS()) return;
        ObjC.EnsureLoaded();

        nint pool = ObjC.PushPool();
        try
        {
            nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            nint tile = nsApp != 0 ? ObjC.SendNint(nsApp, ObjC.Sel("dockTile")) : 0;
            if (tile == 0) return;

            if (state == AppIconProgressState.None)
            {
                ClearDockProgressViews(tile);
                return;
            }

            CGSize size = ObjC.SendSize(tile, ObjC.Sel("size"));
            if (size.Width <= 0 || size.Height <= 0) size = new CGSize(128, 128);
            const double height = 14.0;
            const double inset = 6.0;

            if (_dockView == 0)
            {
                var frame = new CGRect(0, 0, size.Width, size.Height);
                _dockView = ObjC.AllocInit("NSView");
                ObjC.SendVoid(_dockView, ObjC.Sel("setFrame:"), frame);

                _dockIconView = ObjC.AllocInit("NSImageView");
                ObjC.SendVoid(_dockIconView, ObjC.Sel("setFrame:"), frame);
                ObjC.SendVoid(_dockView, ObjC.Sel("addSubview:"), _dockIconView);

                _dockTrackBox = CreateBox(0.15, 0.15, 0.15, 0.80, 0.65, 0.65, 0.65, 1.0, 1.5, height * 0.5);
                _dockFillBox = CreateBox(0.20, 0.60, 1.00, 1.00, 0.20, 0.60, 1.00, 1.0, 0.0, height * 0.5);
                ObjC.SendVoid(_dockView, ObjC.Sel("addSubview:"), _dockTrackBox);
                ObjC.SendVoid(_dockView, ObjC.Sel("addSubview:"), _dockFillBox);
                ObjC.SendVoid(tile, ObjC.Sel("setContentView:"), _dockView);
            }

            // Color the progress fill bar based on state (Normal=blue, Paused=amber, Error=red)
            (double fr, double fg, double fb) = state switch
            {
                AppIconProgressState.Paused => (0.95, 0.70, 0.18),
                AppIconProgressState.Error => (0.92, 0.24, 0.28),
                _ => (0.20, 0.60, 1.00),
            };
            nint fillColor = ObjC.SendColorRGBA(ObjC.GetClass("NSColor"), ObjC.Sel("colorWithSRGBRed:green:blue:alpha:"), fr, fg, fb, 1.0);
            ObjC.SendVoid(_dockFillBox, ObjC.Sel("setFillColor:"), fillColor);

            nint appIconImg = ObjC.SendNint(nsApp, ObjC.Sel("applicationIconImage"));
            ObjC.SendVoid(_dockIconView, ObjC.Sel("setImage:"), appIconImg);

            var track = new CGRect(inset, inset, Math.Max(height, size.Width - 2 * inset), height);
            ObjC.SendVoid(_dockTrackBox, ObjC.Sel("setFrame:"), track);

            double frac = state == AppIconProgressState.Indeterminate ? 1.0 : Math.Clamp(value, 0.0, 1.0);
            ObjC.SendVoid(_dockFillBox, ObjC.Sel("setHidden:"), (byte)(frac <= 0.0 ? 1 : 0));
            var fill = new CGRect(track.Origin.X, track.Origin.Y, Math.Max(height, track.Size.Width * frac), height);
            ObjC.SendVoid(_dockFillBox, ObjC.Sel("setFrame:"), fill);

            ObjC.SendVoid(tile, ObjC.Sel("display"));
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void RequestAttention(AttentionKind kind = AttentionKind.Informational)
    {
        if (_disposed || !OperatingSystem.IsMacOS()) return;
        ObjC.EnsureLoaded();

        nint pool = ObjC.PushPool();
        try
        {
            nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            if (nsApp == 0) return;
            nuint reqType = kind == AttentionKind.Critical ? NSCriticalRequest : NSInformationalRequest;
            _attentionRequestId = ObjC.SendNint(nsApp, ObjC.Sel("requestUserAttention:"), reqType);
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    public void CancelAttention()
    {
        if (_disposed || _attentionRequestId < 0 || !OperatingSystem.IsMacOS()) return;
        ObjC.EnsureLoaded();

        nint pool = ObjC.PushPool();
        try
        {
            nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
            if (nsApp != 0)
            {
                ObjC.SendVoid(nsApp, ObjC.Sel("cancelUserAttentionRequest:"), _attentionRequestId);
            }
            _attentionRequestId = -1;
        }
        finally
        {
            ObjC.PopPool(pool);
        }
    }

    private void RefreshDockProgressIcon(nint nsApp)
    {
        if (_dockView == 0 || _dockIconView == 0) return;
        nint tile = ObjC.SendNint(nsApp, ObjC.Sel("dockTile"));
        nint appIconImg = ObjC.SendNint(nsApp, ObjC.Sel("applicationIconImage"));
        ObjC.SendVoid(_dockIconView, ObjC.Sel("setImage:"), appIconImg);
        if (tile != 0) ObjC.SendVoid(tile, ObjC.Sel("display"));
    }

    private void ClearDockProgressViews(nint tile)
    {
        if (_dockView == 0) return;
        if (tile != 0) ObjC.SendVoid(tile, ObjC.Sel("setContentView:"), 0);
        ObjC.Release(_dockFillBox);
        ObjC.Release(_dockTrackBox);
        ObjC.Release(_dockIconView);
        ObjC.Release(_dockView);
        _dockFillBox = _dockTrackBox = _dockIconView = _dockView = 0;
        if (tile != 0) ObjC.SendVoid(tile, ObjC.Sel("display"));
    }

    private static nint CreateBox(double fr, double fg, double fb, double fa, double br, double bg, double bb, double ba, double borderW, double radius)
    {
        nint box = ObjC.AllocInit("NSBox");
        ObjC.SendVoid(box, ObjC.Sel("setBoxType:"), (nuint)4);       // NSBoxCustom
        ObjC.SendVoid(box, ObjC.Sel("setTitlePosition:"), (nuint)0); // NSNoTitle
        nint colorCls = ObjC.GetClass("NSColor");
        ObjC.SendVoid(box, ObjC.Sel("setFillColor:"), ObjC.SendColorRGBA(colorCls, ObjC.Sel("colorWithSRGBRed:green:blue:alpha:"), fr, fg, fb, fa));
        ObjC.SendVoid(box, ObjC.Sel("setBorderColor:"), ObjC.SendColorRGBA(colorCls, ObjC.Sel("colorWithSRGBRed:green:blue:alpha:"), br, bg, bb, ba));
        ObjC.SendVoid(box, ObjC.Sel("setBorderWidth:"), borderW);
        ObjC.SendVoid(box, ObjC.Sel("setCornerRadius:"), radius);
        return box;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (OperatingSystem.IsMacOS())
        {
            nint pool = ObjC.PushPool();
            try
            {
                nint nsApp = ObjC.SendNint(ObjC.GetClass("NSApplication"), ObjC.Sel("sharedApplication"));
                nint tile = nsApp != 0 ? ObjC.SendNint(nsApp, ObjC.Sel("dockTile")) : 0;
                ClearDockProgressViews(tile);
            }
            finally
            {
                ObjC.PopPool(pool);
            }
        }
    }
}
