// Offscreen Metal renderer with BGRA8Unorm CPU readback for pixel-parity verification on macOS.

using System;
using Luno.Core;
using Luno.Metal.Interop;

namespace Luno.Metal;

/// <summary>Renders a Luno.Scene.Scene offscreen on Metal GPU and reads back premultiplied BGRA8888 pixels.</summary>
public sealed unsafe class MetalOffscreenRenderer : IDisposable
{
    private readonly MetalDevice _device;
    private readonly bool _ownsDevice;
    private readonly MetalScenePass _pass;
    private nint _targetTex;
    private int _width, _height;
    private bool _disposed;

    public string DeviceName => _device.DeviceName;

    public MetalOffscreenRenderer(MetalDevice? sharedDevice = null)
    {
        _device = sharedDevice ?? MetalDevice.CreateSystemDefault();
        _ownsDevice = sharedDevice is null;
        _pass = new MetalScenePass(_device);
    }

    public byte[] RenderToBgra(Scene.Scene scene, IntRect? damage = null)
    {
        int w = Math.Max(1, scene.Width);
        int h = Math.Max(1, scene.Height);

        nint pool = MetalObjC.PushPool();
        try
        {
            if (_targetTex == 0 || _width != w || _height != h)
            {
                if (_targetTex != 0) MetalObjC.Release(_targetTex);
                const nuint usage = MtlConst.UsageShaderRead | MtlConst.UsageRenderTarget;
                _targetTex = _device.CreateTexture2D(MtlConst.PixelFormatBGRA8Unorm, w, h, usage, MtlConst.StorageModeShared);
                _width = w;
                _height = h;
                damage = null;
            }

            nint cmdBuf = MetalObjC.SendNint(_device.Queue, MetalObjC.Sel("commandBuffer"));
            _pass.Encode(cmdBuf, _targetTex, MtlConst.PixelFormatBGRA8Unorm, scene, damage);
            MetalObjC.SendVoid(cmdBuf, MetalObjC.Sel("commit"));
            MetalObjC.SendVoid(cmdBuf, MetalObjC.Sel("waitUntilCompleted"));

            byte[] pixels = new byte[w * h * 4];
            fixed (byte* p = pixels)
            {
                MetalObjC.SendGetBytes(
                    _targetTex,
                    MetalObjC.Sel("getBytes:bytesPerRow:fromRegion:mipmapLevel:"),
                    p,
                    (nuint)(w * 4),
                    MTLRegion.Make2D(0, 0, w, h),
                    0);
            }
            return pixels;
        }
        finally
        {
            MetalObjC.PopPool(pool);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pass.Dispose();
        if (_targetTex != 0) MetalObjC.Release(_targetTex);
        if (_ownsDevice) _device.Dispose();
    }
}
