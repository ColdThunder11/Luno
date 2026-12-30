// Presents Luno.Scene.Scene into a macOS CAMetalLayer with Scene.Differ incremental dirty-rect updates.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.Metal.Interop;
using Luno.Platform;
using Luno.Scene;

namespace Luno.Metal;

/// <summary>Native Metal surface renderer bound to a macOS CAMetalLayer (ISurface.Native.MetalLayer).</summary>
public sealed class MetalSurfaceRenderer : ISurfaceRenderer
{
    private readonly ISurface _surface;
    private readonly nint _metalLayer;
    private readonly MetalDevice _device;
    private readonly bool _ownsDevice;
    private readonly MetalScenePass _pass;
    private readonly Differ _differ = new() { Reach = 2f };
    private readonly nint[] _inFlightCmdBufs = new nint[MetalScenePass.FrameRingSize];
    private int _slotIndex;
    private nint _backingTex;
    private int _backingW, _backingH;
    private nint _colorSpace;
    private bool _disposed;

    public string Name => $"Metal ({_device.DeviceName})";
    public string DeviceName => _device.DeviceName;

    private MetalSurfaceRenderer(ISurface surface, nint metalLayer, MetalDevice device, bool ownsDevice)
    {
        _surface = surface;
        _metalLayer = metalLayer;
        _device = device;
        _ownsDevice = ownsDevice;
        _pass = new MetalScenePass(device);

        _colorSpace = MetalObjC.CreateSrgbColorSpace();
        MetalObjC.SendVoid(_metalLayer, MetalObjC.Sel("setDevice:"), device.Device);
        MetalObjC.SendVoid(_metalLayer, MetalObjC.Sel("setPixelFormat:"), MtlConst.PixelFormatBGRA8Unorm);
        MetalObjC.SendVoid(_metalLayer, MetalObjC.Sel("setMaximumDrawableCount:"), (nuint)2);
        MetalObjC.SendVoid(_metalLayer, MetalObjC.Sel("setFramebufferOnly:"), (byte)0);
        if (_colorSpace != 0)
        {
            MetalObjC.SendVoid(_metalLayer, MetalObjC.Sel("setColorspace:"), _colorSpace);
        }
    }

    public static MetalSurfaceRenderer Create(ISurface surface, MetalDevice? sharedDevice = null)
    {
        SurfaceNative native = surface.Native;
        if (native.MetalLayer == 0)
        {
            throw new MetalException("luno.metal: ISurface.Native.MetalLayer is null (not a macOS Metal surface)");
        }
        MetalDevice dev = sharedDevice ?? MetalDevice.CreateSystemDefault();
        return new MetalSurfaceRenderer(surface, native.MetalLayer, dev, ownsDevice: sharedDevice is null);
    }

    public void InvalidateSize() => _differ.Invalidate();

    /// <summary>Renders <paramref name="scene"/> with incremental dirty-rect updates and presents to CAMetalLayer.</summary>
    public bool Render(Scene.Scene scene)
    {
        if (_disposed || scene.Width <= 0 || scene.Height <= 0) return false;

        nint pool = MetalObjC.PushPool();
        try
        {
            bool resized = _backingTex == 0 || _backingW != scene.Width || _backingH != scene.Height;
            if (resized)
            {
                DrainInFlight();
                if (_backingTex != 0) MetalObjC.Release(_backingTex);
                const nuint usage = MtlConst.UsageShaderRead | MtlConst.UsageRenderTarget;
                _backingTex = _device.CreateTexture2D(MtlConst.PixelFormatBGRA8Unorm, scene.Width, scene.Height, usage, MtlConst.StorageModePrivate);
                _backingW = scene.Width;
                _backingH = scene.Height;
                MetalObjC.SendVoid(_metalLayer, MetalObjC.Sel("setDrawableSize:"), new CGSize(scene.Width, scene.Height));
                _differ.Invalidate();
            }

            (List<IntRect> damageRects, bool ok) = _differ.Diff(scene);
            if (!resized && ok && damageRects.Count == 0)
            {
                if (!_differ.MatchesLastFrame(scene))
                {
                    _differ.Remember(scene);
                }
                return true; // Static frame: 0 GPU draw!
            }

            ReadOnlySpan<IntRect> damageSpan = default;
            if (!resized && ok && damageRects.Count > 0)
            {
                if (scene.Effects.Count > 0)
                {
                    damageRects = _differ.AddBackdrops(scene, damageRects);
                }
                ReadOnlySpan<IntRect> candidate = CollectionsMarshal.AsSpan(damageRects);
                if (!DamageRects.ExceedsAreaThreshold(candidate, scene.Width, scene.Height))
                {
                    damageSpan = candidate;
                }
            }

            nint drawable = MetalObjC.SendNint(_metalLayer, MetalObjC.Sel("nextDrawable"));
            if (drawable == 0) return false;
            nint dstTex = MetalObjC.SendNint(drawable, MetalObjC.Sel("texture"));
            if (dstTex == 0) return false;

            nint cmdBuf = MetalObjC.SendNint(_device.Queue, MetalObjC.Sel("commandBuffer"));
            if (cmdBuf == 0) return false;

            // Wait for the command buffer that last used this upload ring slot (3 frames ago) so
            // CPU writes to the slot's shared instance/stops buffers never race with in-flight GPU reads.
            int slot = _slotIndex;
            WaitAndReleaseSlot(slot);

            // Render into persistent _backingTex (supports BackdropBlur + multi-rect LoadActionLoad)
            _pass.Encode(cmdBuf, _backingTex, MtlConst.PixelFormatBGRA8Unorm, scene, damageSpan, slot, DrainInFlight);

            // Blit _backingTex -> CAMetalLayer drawable texture (clamped to actual drawable size during rapid resize)
            nuint dstW = MetalObjC.SendNuint(dstTex, MetalObjC.Sel("width"));
            nuint dstH = MetalObjC.SendNuint(dstTex, MetalObjC.Sel("height"));
            nuint blitW = Math.Min((nuint)scene.Width, dstW);
            nuint blitH = Math.Min((nuint)scene.Height, dstH);
            if (blitW > 0 && blitH > 0)
            {
                nint blit = MetalObjC.SendNint(cmdBuf, MetalObjC.Sel("blitCommandEncoder"));
                MetalObjC.SendCopyTexture(
                    blit,
                    MetalObjC.Sel("copyFromTexture:sourceSlice:sourceLevel:sourceOrigin:sourceSize:toTexture:destinationSlice:destinationLevel:destinationOrigin:"),
                    _backingTex, 0, 0, new MTLOrigin(0, 0, 0), new MTLSize(blitW, blitH, 1),
                    dstTex, 0, 0, new MTLOrigin(0, 0, 0));
                MetalObjC.SendVoid(blit, MetalObjC.Sel("endEncoding"));
            }

            MetalObjC.Retain(cmdBuf);
            _inFlightCmdBufs[slot] = cmdBuf;
            _slotIndex = (slot + 1) % MetalScenePass.FrameRingSize;

            MetalObjC.SendVoid(cmdBuf, MetalObjC.Sel("presentDrawable:"), drawable);
            MetalObjC.SendVoid(cmdBuf, MetalObjC.Sel("commit"));

            _differ.Remember(scene);
            _surface.MarkPresented();
            return true;
        }
        finally
        {
            MetalObjC.PopPool(pool);
        }
    }

    private void WaitAndReleaseSlot(int slot)
    {
        nint prev = _inFlightCmdBufs[slot];
        if (prev != 0)
        {
            _inFlightCmdBufs[slot] = 0;
            MetalObjC.SendVoid(prev, MetalObjC.Sel("waitUntilCompleted"));
            MetalObjC.Release(prev);
        }
    }

    private void DrainInFlight()
    {
        for (int i = 0; i < _inFlightCmdBufs.Length; i++)
        {
            WaitAndReleaseSlot(i);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DrainInFlight();
        _pass.Dispose();
        if (_backingTex != 0) MetalObjC.Release(_backingTex);
        if (_colorSpace != 0) MetalObjC.ReleaseColorSpace(_colorSpace);
        if (_ownsDevice) _device.Dispose();
    }
}
