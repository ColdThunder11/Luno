// Headless Direct3D 11 offscreen renderer: renders a Scene into an R8G8B8A8_UNORM
// texture and reads back premultiplied RGBA8888 pixels via a staging texture for
// pixel-by-pixel comparison against Luno.Raster and automated tests.

using System;
using Luno.Core;
using Luno.D3D11.Interop;

namespace Luno.D3D11;

/// <summary>Renders <see cref="Scene.Scene"/>s offscreen on Direct3D 11 and reads back premultiplied RGBA8888 pixels.</summary>
public sealed unsafe class D3D11OffscreenRenderer : IDisposable
{
    private readonly D3D11Device _device;
    private readonly bool _ownsDevice;
    private readonly D3D11ScenePass _pass;

    private nint _targetTex;
    private nint _targetRtv;
    private nint _targetSrv;
    private nint _stagingTex;
    private int _width;
    private int _height;
    private bool _disposed;

    public string DeviceName => _device.AdapterName;

    private D3D11OffscreenRenderer(D3D11Device device, bool ownsDevice)
    {
        _device = device;
        _ownsDevice = ownsDevice;
        try
        {
            _pass = new D3D11ScenePass(device);
        }
        catch
        {
            if (ownsDevice) device.Dispose();
            throw;
        }
    }

    public static D3D11OffscreenRenderer Create(bool allowSoftware = false, D3D11Device? sharedDevice = null)
    {
        D3D11Device dev = sharedDevice ?? D3D11Device.Create(allowSoftware);
        return new D3D11OffscreenRenderer(dev, ownsDevice: sharedDevice is null);
    }

    public byte[] RenderToPremulRgba(Scene.Scene scene, IntRect? damage = null)
    {
        if (damage is { } dmg)
        {
            ReadOnlySpan<IntRect> single = [dmg];
            return RenderToPremulRgba(scene, single);
        }
        return RenderToPremulRgba(scene, ReadOnlySpan<IntRect>.Empty);
    }

    public byte[] RenderToPremulRgba(Scene.Scene scene, ReadOnlySpan<IntRect> damageRects)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int width = scene.Width;
        int height = scene.Height;
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        EnsureTarget(width, height);
        _pass.Render(_targetRtv, _targetSrv, D3D11Native.DXGI_FORMAT_R8G8B8A8_UNORM, scene, damageRects);

        D3D11Native.Ctx_CopyResource(_device.Context, _stagingTex, _targetTex);
        D3D11Native.Check("Map(staging)", D3D11Native.Ctx_Map(_device.Context, _stagingTex, 0, D3D11Native.D3D11_MAP_READ, 0, out D3D11_MAPPED_SUBRESOURCE mapped));
        try
        {
            int rowBytes = width * 4;
            byte[] pixels = new byte[rowBytes * height];
            fixed (byte* dstBase = pixels)
            {
                byte* srcBase = (byte*)mapped.pData;
                for (int y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy(srcBase + (long)y * mapped.RowPitch, dstBase + (long)y * rowBytes, rowBytes, rowBytes);
                }
            }
            return pixels;
        }
        finally
        {
            D3D11Native.Ctx_Unmap(_device.Context, _stagingTex, 0);
        }
    }

    private void EnsureTarget(int width, int height)
    {
        if (_targetTex != 0 && _width == width && _height == height)
        {
            return;
        }

        D3D11Native.Release(ref _stagingTex);
        D3D11Native.Release(ref _targetSrv);
        D3D11Native.Release(ref _targetRtv);
        D3D11Native.Release(ref _targetTex);

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = D3D11Native.DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Usage = D3D11Native.D3D11_USAGE_DEFAULT,
            BindFlags = D3D11Native.D3D11_BIND_RENDER_TARGET | D3D11Native.D3D11_BIND_SHADER_RESOURCE,
        };
        D3D11Native.Check("CreateTexture2D(offscreen)", D3D11Native.Device_CreateTexture2D(_device.Device, desc, null, out _targetTex));
        D3D11Native.Check("CreateRTV(offscreen)", D3D11Native.Device_CreateRenderTargetView(_device.Device, _targetTex, 0, out _targetRtv));
        D3D11Native.Check("CreateSRV(offscreen)", D3D11Native.Device_CreateShaderResourceView(_device.Device, _targetTex, null, out _targetSrv));

        var stagingDesc = desc;
        stagingDesc.Usage = D3D11Native.D3D11_USAGE_STAGING;
        stagingDesc.BindFlags = 0;
        stagingDesc.CPUAccessFlags = D3D11Native.D3D11_CPU_ACCESS_READ;
        D3D11Native.Check("CreateTexture2D(staging)", D3D11Native.Device_CreateTexture2D(_device.Device, stagingDesc, null, out _stagingTex));

        _width = width;
        _height = height;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _pass.Dispose();
        D3D11Native.Release(ref _stagingTex);
        D3D11Native.Release(ref _targetSrv);
        D3D11Native.Release(ref _targetRtv);
        D3D11Native.Release(ref _targetTex);
        if (_ownsDevice)
        {
            _device.Dispose();
        }
    }
}
