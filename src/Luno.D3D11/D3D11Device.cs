// Direct3D 11 device wrapper owning the ID3D11Device, immediate context, DXGI factory,
// compiled shaders, pipeline states (blend/rasterizer/sampler), and 1x1 fallback textures.

using System;
using Luno.D3D11.Interop;
using Luno.D3D11.Shaders;

namespace Luno.D3D11;

/// <summary>Owns a Direct3D 11 device, immediate context, and shared immutable pipeline objects.</summary>
public sealed unsafe class D3D11Device : IDisposable
{
    private nint _factory2;
    private nint _device;
    private nint _context;

    private nint _vsMain;
    private nint _psGeneral;
    private nint _psPlain;
    private nint _psDual;
    private nint _vsPass;
    private nint _psClear;
    private nint _psDown;
    private nint _psBlur;

    private nint _blendOpaque;
    private nint _blendOver;
    private nint _blendDual;
    private nint _blendHole;
    private nint _rasterizer;
    private nint _samplerLinear;

    private nint _dummyR8Tex;
    private nint _dummyR8Srv;
    private nint _dummyRgbaTex;
    private nint _dummyRgbaSrv;

    private bool _disposed;

    public string AdapterName { get; }
    public bool IsSoftware { get; }

    internal nint Factory2 => _factory2;
    internal nint Device => _device;
    internal nint Context => _context;
    internal nint VsMain => _vsMain;
    internal nint PsGeneral => _psGeneral;
    internal nint PsPlain => _psPlain;
    internal nint PsDual => _psDual;
    internal nint VsPass => _vsPass;
    internal nint PsClear => _psClear;
    internal nint PsDown => _psDown;
    internal nint PsBlur => _psBlur;
    internal nint BlendOpaque => _blendOpaque;
    internal nint BlendOver => _blendOver;
    internal nint BlendDual => _blendDual;
    internal nint BlendHole => _blendHole;
    internal nint Rasterizer => _rasterizer;
    internal nint SamplerLinear => _samplerLinear;
    internal nint DummyR8Srv => _dummyR8Srv;
    internal nint DummyRgbaSrv => _dummyRgbaSrv;

    private D3D11Device(nint factory2, nint device, nint context, string adapterName, bool isSoftware)
    {
        _factory2 = factory2;
        _device = device;
        _context = context;
        AdapterName = adapterName;
        IsSoftware = isSoftware;

        try
        {
            CreateShadersAndStates();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Checks whether a hardware Direct3D 11.0+ adapter is available without compiling shaders.</summary>
    public static bool IsAvailable()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            Guid iidFactory1 = D3D11Native.IID_IDXGIFactory1;
            nint factory1 = 0;
            if (D3D11Native.CreateDXGIFactory1(&iidFactory1, &factory1) < 0 || factory1 == 0)
            {
                return false;
            }
            try
            {
                uint* levels = stackalloc uint[2];
                levels[0] = D3D11Native.D3D_FEATURE_LEVEL_11_1;
                levels[1] = D3D11Native.D3D_FEATURE_LEVEL_11_0;
                for (uint i = 0; ; i++)
                {
                    int enumHr = D3D11Native.Factory1_EnumAdapters1(factory1, i, out nint adapter);
                    if (enumHr == D3D11Native.DXGI_ERROR_NOT_FOUND || adapter == 0) break;
                    if (enumHr < 0)
                    {
                        D3D11Native.Release(adapter);
                        break;
                    }
                    try
                    {
                        D3D11Native.Adapter1_GetDesc1(adapter, out DXGI_ADAPTER_DESC1 desc);
                        if ((desc.Flags & D3D11Native.DXGI_ADAPTER_FLAG_SOFTWARE) != 0) continue;

                        uint fl = 0;
                        int hr = D3D11Native.D3D11CreateDevice(
                            adapter,
                            D3D11Native.D3D_DRIVER_TYPE_UNKNOWN,
                            0,
                            D3D11Native.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                            levels,
                            2,
                            D3D11Native.D3D11_SDK_VERSION,
                            null,
                            &fl,
                            null);
                        if (hr < 0)
                        {
                            hr = D3D11Native.D3D11CreateDevice(
                                adapter,
                                D3D11Native.D3D_DRIVER_TYPE_UNKNOWN,
                                0,
                                D3D11Native.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                levels + 1,
                                1,
                                D3D11Native.D3D11_SDK_VERSION,
                                null,
                                &fl,
                                null);
                        }
                        if (hr >= 0) return true;
                    }
                    finally
                    {
                        D3D11Native.Release(adapter);
                    }
                }
                return false;
            }
            finally
            {
                D3D11Native.Release(factory1);
            }
        }
        catch (Exception ex) when (ex is D3D11Exception or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>Creates a Direct3D 11 device on the preferred hardware adapter (or WARP software adapter when
    /// <paramref name="allowSoftware"/> is true and no hardware adapter is available).</summary>
    public static D3D11Device Create(bool allowSoftware = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Luno.D3D11 requires Windows.");
        }

        Guid iidFactory1 = D3D11Native.IID_IDXGIFactory1;
        nint factory1 = 0;
        D3D11Native.Check("CreateDXGIFactory1", D3D11Native.CreateDXGIFactory1(&iidFactory1, &factory1));

        nint factory2 = 0;
        try
        {
            D3D11Native.Check("QueryInterface(IDXGIFactory2)", D3D11Native.QueryInterface(factory1, D3D11Native.IID_IDXGIFactory2, out factory2));
        }
        finally
        {
            D3D11Native.Release(factory1);
        }

        nint chosenAdapter = 0;
        string adapterName = "Direct3D 11";
        bool isSoftware = false;

        try
        {
            // Enumerate adapters: prefer first non-software hardware adapter.
            nint softwareFallback = 0;
            string softwareName = "Microsoft Basic Render Driver";
            for (uint i = 0; ; i++)
            {
                int enumHr = D3D11Native.Factory1_EnumAdapters1(factory2, i, out nint adapter);
                if (enumHr == D3D11Native.DXGI_ERROR_NOT_FOUND || adapter == 0)
                {
                    break;
                }
                if (enumHr < 0)
                {
                    D3D11Native.Release(adapter);
                    break;
                }

                D3D11Native.Adapter1_GetDesc1(adapter, out DXGI_ADAPTER_DESC1 desc);
                bool soft = (desc.Flags & D3D11Native.DXGI_ADAPTER_FLAG_SOFTWARE) != 0;
                if (!soft && chosenAdapter == 0)
                {
                    chosenAdapter = adapter;
                    adapterName = desc.GetDescription();
                    isSoftware = false;
                }
                else if (soft && softwareFallback == 0)
                {
                    softwareFallback = adapter;
                    softwareName = desc.GetDescription();
                }
                else
                {
                    D3D11Native.Release(adapter);
                }
            }

            if (chosenAdapter == 0)
            {
                if (!allowSoftware)
                {
                    D3D11Native.Release(softwareFallback);
                    throw new D3D11Exception("d3d11: no hardware DXGI adapter available");
                }
                chosenAdapter = softwareFallback;
                adapterName = softwareName;
                isSoftware = true;
            }
            else
            {
                D3D11Native.Release(softwareFallback);
            }

            uint* levels = stackalloc uint[2];
            levels[0] = D3D11Native.D3D_FEATURE_LEVEL_11_1;
            levels[1] = D3D11Native.D3D_FEATURE_LEVEL_11_0;

            uint driverType = chosenAdapter != 0
                ? D3D11Native.D3D_DRIVER_TYPE_UNKNOWN
                : (allowSoftware ? D3D11Native.D3D_DRIVER_TYPE_WARP : D3D11Native.D3D_DRIVER_TYPE_HARDWARE);

            nint dev = 0, ctx = 0;
            uint fl = 0;
            int hr = D3D11Native.D3D11CreateDevice(
                chosenAdapter,
                driverType,
                0,
                D3D11Native.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                levels,
                2,
                D3D11Native.D3D11_SDK_VERSION,
                &dev,
                &fl,
                &ctx);
            if (hr < 0)
            {
                // Retry with FL 11_0 only (older drivers may reject FL 11_1 array entry on some configs).
                uint fl11 = D3D11Native.D3D_FEATURE_LEVEL_11_0;
                hr = D3D11Native.D3D11CreateDevice(
                    chosenAdapter,
                    driverType,
                    0,
                    D3D11Native.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    &fl11,
                    1,
                    D3D11Native.D3D11_SDK_VERSION,
                    &dev,
                    &fl,
                    &ctx);
            }
            D3D11Native.Check("D3D11CreateDevice", hr);

            D3D11Native.Release(ref chosenAdapter);
            nint f2 = factory2;
            factory2 = 0;
            return new D3D11Device(f2, dev, ctx, adapterName, isSoftware);
        }
        catch
        {
            D3D11Native.Release(ref chosenAdapter);
            D3D11Native.Release(ref factory2);
            throw;
        }
    }

    private void CreateShadersAndStates()
    {
        D3D11Native.Check("CreateVertexShader(main)", D3D11Native.Device_CreateVertexShader(_device, BuiltinD3D11Shaders.Vertex, out _vsMain));
        D3D11Native.Check("CreatePixelShader(general)", D3D11Native.Device_CreatePixelShader(_device, BuiltinD3D11Shaders.Fragment, out _psGeneral));
        D3D11Native.Check("CreatePixelShader(plain)", D3D11Native.Device_CreatePixelShader(_device, BuiltinD3D11Shaders.FragmentPlain, out _psPlain));
        D3D11Native.Check("CreatePixelShader(dual)", D3D11Native.Device_CreatePixelShader(_device, BuiltinD3D11Shaders.FragmentDual, out _psDual));
        D3D11Native.Check("CreateVertexShader(pass)", D3D11Native.Device_CreateVertexShader(_device, BuiltinD3D11Shaders.PassVertex, out _vsPass));
        D3D11Native.Check("CreatePixelShader(clear)", D3D11Native.Device_CreatePixelShader(_device, BuiltinD3D11Shaders.Clear, out _psClear));
        D3D11Native.Check("CreatePixelShader(down)", D3D11Native.Device_CreatePixelShader(_device, BuiltinD3D11Shaders.Down, out _psDown));
        D3D11Native.Check("CreatePixelShader(blur)", D3D11Native.Device_CreatePixelShader(_device, BuiltinD3D11Shaders.Blur, out _psBlur));

        // 1. Opaque blend (Clear / Down / Blur)
        var bOpaque = new D3D11_BLEND_DESC
        {
            RT0 = new D3D11_RENDER_TARGET_BLEND_DESC
            {
                BlendEnable = 0,
                RenderTargetWriteMask = D3D11Native.D3D11_COLOR_WRITE_ENABLE_ALL,
            },
        };
        D3D11Native.Check("CreateBlendState(opaque)", D3D11Native.Device_CreateBlendState(_device, bOpaque, out _blendOpaque));

        // 2. Premultiplied source-over: dst = src + dst * (1 - src.a)
        var bOver = new D3D11_BLEND_DESC
        {
            RT0 = new D3D11_RENDER_TARGET_BLEND_DESC
            {
                BlendEnable = 1,
                SrcBlend = D3D11Native.D3D11_BLEND_ONE,
                DestBlend = D3D11Native.D3D11_BLEND_INV_SRC_ALPHA,
                BlendOp = D3D11Native.D3D11_BLEND_OP_ADD,
                SrcBlendAlpha = D3D11Native.D3D11_BLEND_ONE,
                DestBlendAlpha = D3D11Native.D3D11_BLEND_INV_SRC_ALPHA,
                BlendOpAlpha = D3D11Native.D3D11_BLEND_OP_ADD,
                RenderTargetWriteMask = D3D11Native.D3D11_COLOR_WRITE_ENABLE_ALL,
            },
        };
        D3D11Native.Check("CreateBlendState(over)", D3D11Native.Device_CreateBlendState(_device, bOver, out _blendOver));

        // 3. Dual-source subpixel ClearType blending: dst.rgb = src0.rgb + dst.rgb * (1 - src1.rgb)
        var bDual = new D3D11_BLEND_DESC
        {
            RT0 = new D3D11_RENDER_TARGET_BLEND_DESC
            {
                BlendEnable = 1,
                SrcBlend = D3D11Native.D3D11_BLEND_ONE,
                DestBlend = D3D11Native.D3D11_BLEND_INV_SRC1_COLOR,
                BlendOp = D3D11Native.D3D11_BLEND_OP_ADD,
                SrcBlendAlpha = D3D11Native.D3D11_BLEND_ONE,
                DestBlendAlpha = D3D11Native.D3D11_BLEND_INV_SRC1_ALPHA,
                BlendOpAlpha = D3D11Native.D3D11_BLEND_OP_ADD,
                RenderTargetWriteMask = D3D11Native.D3D11_COLOR_WRITE_ENABLE_ALL,
            },
        };
        D3D11Native.Check("CreateBlendState(dual)", D3D11Native.Device_CreateBlendState(_device, bDual, out _blendDual));

        // 4. Hole cutout: dst = dst * (1 - src.a)
        var bHole = new D3D11_BLEND_DESC
        {
            RT0 = new D3D11_RENDER_TARGET_BLEND_DESC
            {
                BlendEnable = 1,
                SrcBlend = D3D11Native.D3D11_BLEND_ZERO,
                DestBlend = D3D11Native.D3D11_BLEND_INV_SRC_ALPHA,
                BlendOp = D3D11Native.D3D11_BLEND_OP_ADD,
                SrcBlendAlpha = D3D11Native.D3D11_BLEND_ZERO,
                DestBlendAlpha = D3D11Native.D3D11_BLEND_INV_SRC_ALPHA,
                BlendOpAlpha = D3D11Native.D3D11_BLEND_OP_ADD,
                RenderTargetWriteMask = D3D11Native.D3D11_COLOR_WRITE_ENABLE_ALL,
            },
        };
        D3D11Native.Check("CreateBlendState(hole)", D3D11Native.Device_CreateBlendState(_device, bHole, out _blendHole));

        var rsDesc = new D3D11_RASTERIZER_DESC
        {
            FillMode = D3D11Native.D3D11_FILL_SOLID,
            CullMode = D3D11Native.D3D11_CULL_NONE,
            DepthClipEnable = 1,
            ScissorEnable = 1,
        };
        D3D11Native.Check("CreateRasterizerState", D3D11Native.Device_CreateRasterizerState(_device, rsDesc, out _rasterizer));

        var sampDesc = new D3D11_SAMPLER_DESC
        {
            Filter = D3D11Native.D3D11_FILTER_MIN_MAG_MIP_LINEAR,
            AddressU = D3D11Native.D3D11_TEXTURE_ADDRESS_CLAMP,
            AddressV = D3D11Native.D3D11_TEXTURE_ADDRESS_CLAMP,
            AddressW = D3D11Native.D3D11_TEXTURE_ADDRESS_CLAMP,
            ComparisonFunc = D3D11Native.D3D11_COMPARISON_NEVER,
            MinLOD = 0f,
            MaxLOD = float.MaxValue,
        };
        D3D11Native.Check("CreateSamplerState", D3D11Native.Device_CreateSamplerState(_device, sampDesc, out _samplerLinear));

        // 1x1 dummy textures so shader slots are always validly bound.
        uint zero = 0;
        var r8Desc = new D3D11_TEXTURE2D_DESC
        {
            Width = 1,
            Height = 1,
            MipLevels = 1,
            ArraySize = 1,
            Format = D3D11Native.DXGI_FORMAT_R8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Usage = D3D11Native.D3D11_USAGE_IMMUTABLE,
            BindFlags = D3D11Native.D3D11_BIND_SHADER_RESOURCE,
        };
        var r8Init = new D3D11_SUBRESOURCE_DATA { pSysMem = &zero, SysMemPitch = 1 };
        D3D11Native.Check("CreateTexture2D(dummyR8)", D3D11Native.Device_CreateTexture2D(_device, r8Desc, &r8Init, out _dummyR8Tex));
        D3D11Native.Check("CreateSRV(dummyR8)", D3D11Native.Device_CreateShaderResourceView(_device, _dummyR8Tex, null, out _dummyR8Srv));

        var rgbaDesc = r8Desc;
        rgbaDesc.Format = D3D11Native.DXGI_FORMAT_R8G8B8A8_UNORM;
        var rgbaInit = new D3D11_SUBRESOURCE_DATA { pSysMem = &zero, SysMemPitch = 4 };
        D3D11Native.Check("CreateTexture2D(dummyRgba)", D3D11Native.Device_CreateTexture2D(_device, rgbaDesc, &rgbaInit, out _dummyRgbaTex));
        D3D11Native.Check("CreateSRV(dummyRgba)", D3D11Native.Device_CreateShaderResourceView(_device, _dummyRgbaTex, null, out _dummyRgbaSrv));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        D3D11Native.Release(ref _dummyRgbaSrv);
        D3D11Native.Release(ref _dummyRgbaTex);
        D3D11Native.Release(ref _dummyR8Srv);
        D3D11Native.Release(ref _dummyR8Tex);
        D3D11Native.Release(ref _samplerLinear);
        D3D11Native.Release(ref _rasterizer);
        D3D11Native.Release(ref _blendHole);
        D3D11Native.Release(ref _blendDual);
        D3D11Native.Release(ref _blendOver);
        D3D11Native.Release(ref _blendOpaque);
        D3D11Native.Release(ref _psBlur);
        D3D11Native.Release(ref _psDown);
        D3D11Native.Release(ref _psClear);
        D3D11Native.Release(ref _vsPass);
        D3D11Native.Release(ref _psDual);
        D3D11Native.Release(ref _psPlain);
        D3D11Native.Release(ref _psGeneral);
        D3D11Native.Release(ref _vsMain);
        D3D11Native.Release(ref _context);
        D3D11Native.Release(ref _device);
        D3D11Native.Release(ref _factory2);
    }
}
