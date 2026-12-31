// Windowed Direct3D 11 surface renderer: pairs a DXGI 1.2 HWND swapchain with a single
// persistent offscreen backing texture for zero-artifact incremental dirty-rect updates,
// BackdropBlur support, and zero-damage early exit before Present.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.D3D11.Interop;
using Luno.Platform;
using Luno.Scene;

namespace Luno.D3D11;

/// <summary>Draws a <see cref="Scene.Scene"/> onto a Windows HWND surface using Direct3D 11.</summary>
public sealed unsafe class D3D11SurfaceRenderer : ISurfaceRenderer
{
    private readonly D3D11Device _device;
    private readonly bool _ownsDevice;
    private readonly D3D11ScenePass _pass;
    private readonly Differ _differ = new() { Reach = 2f };
    private readonly nint _hwnd;

    private nint _swapChain;
    private nint _backingTex;
    private nint _backingRtv;
    private nint _backingSrv;
    private int _width;
    private int _height;
    private bool _backingValid;
    private bool _needsResize = true;
    private bool _disposed;

    public string Name => $"D3D11 ({_device.AdapterName})";
    public string DeviceName => _device.AdapterName;
    public int Width => _width;
    public int Height => _height;

    private D3D11SurfaceRenderer(D3D11Device device, bool ownsDevice, nint hwnd)
    {
        _device = device;
        _ownsDevice = ownsDevice;
        _hwnd = hwnd;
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

    /// <summary>Creates a Direct3D 11 renderer bound to a Win32 HWND surface.</summary>
    public static D3D11SurfaceRenderer Create(ISurface surface, bool allowSoftware = false, D3D11Device? sharedDevice = null)
    {
        SurfaceNative native = surface.Native;
        if (native.Hwnd == 0)
        {
            throw new D3D11Exception("d3d11: surface has no Win32 HWND");
        }
        D3D11Device dev = sharedDevice ?? D3D11Device.Create(allowSoftware);
        return new D3D11SurfaceRenderer(dev, ownsDevice: sharedDevice is null, native.Hwnd);
    }

    public void InvalidateSize()
    {
        _needsResize = true;
        _differ.Invalidate();
    }

    public bool Render(Scene.Scene scene)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return RenderCore(scene);
        }
        catch (D3D11Exception ex) when (ex.IsDeviceLost)
        {
            throw new SurfaceDeviceLostException(ex.Message, ex);
        }
    }

    private bool RenderCore(Scene.Scene scene)
    {
        int width = scene.Width;
        int height = scene.Height;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        // Fast zero-damage exit BEFORE touching swapchain or calling Present:
        // static frames do 0 GPU draws, 0 copies, and 0 Present calls.
        bool diffComputed = false;
        List<IntRect>? diffRects = null;
        bool diffOk = false;
        if (_backingValid && !_needsResize && _swapChain != 0 && _width == width && _height == height)
        {
            (diffRects, diffOk) = _differ.Diff(scene);
            diffComputed = true;
            if (diffOk && diffRects.Count == 0)
            {
                if (!_differ.MatchesLastFrame(scene))
                {
                    _differ.Remember(scene);
                }
                return true;
            }
        }

        EnsureSwapChainAndBacking(width, height);

        ReadOnlySpan<IntRect> damageSpan = default;
        if (!_backingValid)
        {
            _differ.Invalidate();
            _ = _differ.Diff(scene);
        }
        else
        {
            if (!diffComputed)
            {
                (diffRects, diffOk) = _differ.Diff(scene);
            }
            if (diffOk && diffRects is { Count: > 0 })
            {
                if (scene.Effects.Count > 0)
                {
                    diffRects = _differ.AddBackdrops(scene, diffRects);
                }
                ReadOnlySpan<IntRect> candidate = CollectionsMarshal.AsSpan(diffRects);
                if (!DamageRects.ExceedsAreaThreshold(candidate, width, height))
                {
                    damageSpan = candidate;
                }
            }
        }

        _pass.Render(_backingRtv, _backingSrv, D3D11Native.DXGI_FORMAT_B8G8R8A8_UNORM, scene, damageSpan);
        _differ.Remember(scene);
        _backingValid = true;

        // Copy persistent backing image -> swapchain backbuffer and present.
        D3D11Native.Check("GetBuffer(0)", D3D11Native.SwapChain_GetBuffer(_swapChain, 0, D3D11Native.IID_ID3D11Texture2D, out nint backBuf));
        try
        {
            D3D11Native.Ctx_CopyResource(_device.Context, backBuf, _backingTex);
        }
        finally
        {
            D3D11Native.Release(backBuf);
        }

        int presentHr = D3D11Native.SwapChain_Present(_swapChain, syncInterval: 1, flags: 0);
        if (presentHr < 0)
        {
            if (D3D11Native.IsDeviceLost(presentHr))
            {
                int reason = D3D11Native.Device_GetDeviceRemovedReason(_device.Device);
                throw new D3D11Exception($"d3d11: Present lost device (hr=0x{(uint)presentHr:X8}, reason=0x{(uint)reason:X8})", presentHr);
            }
            D3D11Native.Check("Present", presentHr);
        }
        return true;
    }

    private void EnsureSwapChainAndBacking(int width, int height)
    {
        if (!_needsResize && _swapChain != 0 && _backingTex != 0 && _width == width && _height == height)
        {
            return;
        }

        if (_swapChain == 0)
        {
            var desc = new DXGI_SWAP_CHAIN_DESC1
            {
                Width = (uint)width,
                Height = (uint)height,
                Format = D3D11Native.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                BufferUsage = D3D11Native.DXGI_USAGE_RENDER_TARGET_OUTPUT,
                BufferCount = 2,
                Scaling = D3D11Native.DXGI_SCALING_STRETCH,
                SwapEffect = D3D11Native.DXGI_SWAP_EFFECT_FLIP_DISCARD,
                AlphaMode = D3D11Native.DXGI_ALPHA_MODE_IGNORE,
            };
            int hr = D3D11Native.Factory2_CreateSwapChainForHwnd(_device.Factory2, _device.Device, _hwnd, desc, out _swapChain);
            if (hr < 0)
            {
                // Fallback for older OS builds / drivers without FLIP_DISCARD.
                desc.SwapEffect = D3D11Native.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
                hr = D3D11Native.Factory2_CreateSwapChainForHwnd(_device.Factory2, _device.Device, _hwnd, desc, out _swapChain);
                if (hr < 0)
                {
                    desc.SwapEffect = D3D11Native.DXGI_SWAP_EFFECT_DISCARD;
                    hr = D3D11Native.Factory2_CreateSwapChainForHwnd(_device.Factory2, _device.Device, _hwnd, desc, out _swapChain);
                }
            }
            D3D11Native.Check("CreateSwapChainForHwnd", hr);
            _ = D3D11Native.Factory_MakeWindowAssociation(_device.Factory2, _hwnd, D3D11Native.DXGI_MWA_NO_ALT_ENTER);
        }
        else
        {
            nint nullRtv = 0;
            D3D11Native.Ctx_OMSetRenderTargets(_device.Context, 1, &nullRtv, 0);
            D3D11Native.Ctx_Flush(_device.Context);
            int hr = D3D11Native.SwapChain_ResizeBuffers(_swapChain, 0, (uint)width, (uint)height, D3D11Native.DXGI_FORMAT_B8G8R8A8_UNORM, 0);
            D3D11Native.Check("ResizeBuffers", hr);
        }

        if (_backingTex == 0 || _width != width || _height != height)
        {
            D3D11Native.Release(ref _backingSrv);
            D3D11Native.Release(ref _backingRtv);
            D3D11Native.Release(ref _backingTex);

            var texDesc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = D3D11Native.DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                Usage = D3D11Native.D3D11_USAGE_DEFAULT,
                BindFlags = D3D11Native.D3D11_BIND_RENDER_TARGET | D3D11Native.D3D11_BIND_SHADER_RESOURCE,
            };
            D3D11Native.Check("CreateTexture2D(backing)", D3D11Native.Device_CreateTexture2D(_device.Device, texDesc, null, out _backingTex));
            D3D11Native.Check("CreateRTV(backing)", D3D11Native.Device_CreateRenderTargetView(_device.Device, _backingTex, 0, out _backingRtv));
            D3D11Native.Check("CreateSRV(backing)", D3D11Native.Device_CreateShaderResourceView(_device.Device, _backingTex, null, out _backingSrv));
            _backingValid = false;
        }

        _width = width;
        _height = height;
        _needsResize = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _pass.Dispose();
        D3D11Native.Release(ref _backingSrv);
        D3D11Native.Release(ref _backingRtv);
        D3D11Native.Release(ref _backingTex);
        D3D11Native.Release(ref _swapChain);
        if (_ownsDevice)
        {
            _device.Dispose();
        }
    }
}
