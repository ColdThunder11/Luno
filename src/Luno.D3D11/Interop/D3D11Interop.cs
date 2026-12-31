// Hand-written Direct3D 11 & DXGI 1.2 COM vtable interop (zero third-party bindings, NativeAOT safe).
// All system DLLs are pinned via SystemDlls.Pin to load strictly from System32.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.Core;

namespace Luno.D3D11.Interop;

internal static unsafe partial class D3D11Native
{
    static D3D11Native()
    {
        SystemDlls.Pin(typeof(D3D11Native).Assembly);
    }

    public static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    public static readonly Guid IID_IDXGIFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    public static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    // Driver types
    public const uint D3D_DRIVER_TYPE_UNKNOWN = 0;
    public const uint D3D_DRIVER_TYPE_HARDWARE = 1;
    public const uint D3D_DRIVER_TYPE_WARP = 5;

    // Feature levels
    public const uint D3D_FEATURE_LEVEL_11_0 = 0xb000;
    public const uint D3D_FEATURE_LEVEL_11_1 = 0xb100;

    // Device creation flags
    public const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    public const uint D3D11_SDK_VERSION = 7;

    // DXGI Formats
    public const uint DXGI_FORMAT_UNKNOWN = 0;
    public const uint DXGI_FORMAT_R8G8B8A8_UNORM = 28;
    public const uint DXGI_FORMAT_R8_UNORM = 61;
    public const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;

    // DXGI Usage / SwapEffect / Flags
    public const uint DXGI_USAGE_RENDER_TARGET_OUTPUT = 0x20;
    public const uint DXGI_SWAP_EFFECT_DISCARD = 0;
    public const uint DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL = 3;
    public const uint DXGI_SWAP_EFFECT_FLIP_DISCARD = 4;
    public const uint DXGI_SCALING_STRETCH = 0;
    public const uint DXGI_SCALING_NONE = 1;
    public const uint DXGI_ALPHA_MODE_IGNORE = 3;
    public const uint DXGI_MWA_NO_ALT_ENTER = 0x2;
    public const uint DXGI_ADAPTER_FLAG_SOFTWARE = 0x2;

    // DXGI / D3D11 Error codes
    public const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);
    public const int DXGI_ERROR_DEVICE_REMOVED = unchecked((int)0x887A0005);
    public const int DXGI_ERROR_DEVICE_RESET = unchecked((int)0x887A0007);
    public const int DXGI_ERROR_DRIVER_INTERNAL_ERROR = unchecked((int)0x887A0020);
    public const int DXGI_STATUS_OCCLUDED = 0x087A0001;

    // D3D11 Usage / Bind / CPU / Misc flags
    public const uint D3D11_USAGE_DEFAULT = 0;
    public const uint D3D11_USAGE_IMMUTABLE = 1;
    public const uint D3D11_USAGE_DYNAMIC = 2;
    public const uint D3D11_USAGE_STAGING = 3;

    public const uint D3D11_BIND_CONSTANT_BUFFER = 0x4;
    public const uint D3D11_BIND_SHADER_RESOURCE = 0x8;
    public const uint D3D11_BIND_RENDER_TARGET = 0x20;

    public const uint D3D11_CPU_ACCESS_WRITE = 0x10000;
    public const uint D3D11_CPU_ACCESS_READ = 0x20000;

    public const uint D3D11_RESOURCE_MISC_BUFFER_STRUCTURED = 0x40;

    public const uint D3D11_MAP_READ = 1;
    public const uint D3D11_MAP_WRITE_DISCARD = 4;

    // Primitive Topology
    public const uint D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP = 5;

    // SRV Dimension
    public const uint D3D11_SRV_DIMENSION_BUFFEREX = 11;

    // Blend factors / ops
    public const uint D3D11_BLEND_ZERO = 1;
    public const uint D3D11_BLEND_ONE = 2;
    public const uint D3D11_BLEND_INV_SRC_ALPHA = 6;
    public const uint D3D11_BLEND_INV_SRC1_COLOR = 17;
    public const uint D3D11_BLEND_INV_SRC1_ALPHA = 19;
    public const uint D3D11_BLEND_OP_ADD = 1;
    public const byte D3D11_COLOR_WRITE_ENABLE_ALL = 0x0F;

    // Rasterizer
    public const uint D3D11_FILL_SOLID = 3;
    public const uint D3D11_CULL_NONE = 1;

    // Sampler
    public const uint D3D11_FILTER_MIN_MAG_MIP_LINEAR = 0x15;
    public const uint D3D11_TEXTURE_ADDRESS_CLAMP = 3;
    public const uint D3D11_COMPARISON_NEVER = 1;

    [LibraryImport("d3d11.dll")]
    public static partial int D3D11CreateDevice(
        nint pAdapter,
        uint DriverType,
        nint Software,
        uint Flags,
        uint* pFeatureLevels,
        uint FeatureLevels,
        uint SDKVersion,
        nint* ppDevice,
        uint* pFeatureLevel,
        nint* ppImmediateContext);

    [LibraryImport("dxgi.dll")]
    public static partial int CreateDXGIFactory1(Guid* riid, nint* ppFactory);

    public static bool IsDeviceLost(int hr) =>
        hr == DXGI_ERROR_DEVICE_REMOVED
        || hr == DXGI_ERROR_DEVICE_RESET
        || hr == DXGI_ERROR_DRIVER_INTERNAL_ERROR;

    public static void Check(string name, int hr)
    {
        if (hr < 0)
        {
            throw new D3D11Exception($"d3d11: {name} failed (HRESULT 0x{(uint)hr:X8})", hr);
        }
    }

    // ---- IUnknown ----
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int QueryInterface(nint obj, in Guid iid, out nint ppv)
    {
        Guid g = iid;
        nint res = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)obj)[0])(obj, &g, &res);
        ppv = res;
        return hr;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Release(ref nint obj)
    {
        nint p = obj;
        if (p != 0)
        {
            obj = 0;
            ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)p)[2])(p);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Release(nint obj)
    {
        if (obj != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)obj)[2])(obj);
        }
    }

    // ---- IDXGIFactory1 / IDXGIFactory2 ----
    public static int Factory_MakeWindowAssociation(nint factory, nint hwnd, uint flags) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)(*(nint**)factory)[8])(factory, hwnd, flags);

    public static int Factory1_EnumAdapters1(nint factory, uint index, out nint adapter)
    {
        nint a = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)factory)[12])(factory, index, &a);
        adapter = a;
        return hr;
    }

    public static int Factory2_CreateSwapChainForHwnd(nint factory2, nint device, nint hwnd, in DXGI_SWAP_CHAIN_DESC1 desc, out nint swapChain)
    {
        DXGI_SWAP_CHAIN_DESC1 d = desc;
        nint sc = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint, nint, DXGI_SWAP_CHAIN_DESC1*, nint, nint, nint*, int>)(*(nint**)factory2)[15])(
            factory2, device, hwnd, &d, 0, 0, &sc);
        swapChain = sc;
        return hr;
    }

    // ---- IDXGIAdapter1 ----
    public static int Adapter1_GetDesc1(nint adapter, out DXGI_ADAPTER_DESC1 desc)
    {
        DXGI_ADAPTER_DESC1 d = default;
        int hr = ((delegate* unmanaged[Stdcall]<nint, DXGI_ADAPTER_DESC1*, int>)(*(nint**)adapter)[10])(adapter, &d);
        desc = d;
        return hr;
    }

    // ---- IDXGISwapChain1 ----
    public static int SwapChain_Present(nint sc, uint syncInterval, uint flags) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)(*(nint**)sc)[8])(sc, syncInterval, flags);

    public static int SwapChain_GetBuffer(nint sc, uint index, in Guid riid, out nint surface)
    {
        Guid g = riid;
        nint s = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)(*(nint**)sc)[9])(sc, index, &g, &s);
        surface = s;
        return hr;
    }

    public static int SwapChain_ResizeBuffers(nint sc, uint bufferCount, uint width, uint height, uint format, uint flags) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)(*(nint**)sc)[13])(sc, bufferCount, width, height, format, flags);

    // ---- ID3D11Device ----
    public static int Device_CreateBuffer(nint dev, in D3D11_BUFFER_DESC desc, D3D11_SUBRESOURCE_DATA* init, out nint buffer)
    {
        D3D11_BUFFER_DESC d = desc;
        nint b = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, D3D11_BUFFER_DESC*, D3D11_SUBRESOURCE_DATA*, nint*, int>)(*(nint**)dev)[3])(dev, &d, init, &b);
        buffer = b;
        return hr;
    }

    public static int Device_CreateTexture2D(nint dev, in D3D11_TEXTURE2D_DESC desc, D3D11_SUBRESOURCE_DATA* init, out nint tex)
    {
        D3D11_TEXTURE2D_DESC d = desc;
        nint t = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, D3D11_TEXTURE2D_DESC*, D3D11_SUBRESOURCE_DATA*, nint*, int>)(*(nint**)dev)[5])(dev, &d, init, &t);
        tex = t;
        return hr;
    }

    public static int Device_CreateShaderResourceView(nint dev, nint res, D3D11_SHADER_RESOURCE_VIEW_DESC* desc, out nint srv)
    {
        nint v = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint, D3D11_SHADER_RESOURCE_VIEW_DESC*, nint*, int>)(*(nint**)dev)[7])(dev, res, desc, &v);
        srv = v;
        return hr;
    }

    public static int Device_CreateRenderTargetView(nint dev, nint res, nint desc, out nint rtv)
    {
        nint v = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)(*(nint**)dev)[9])(dev, res, desc, &v);
        rtv = v;
        return hr;
    }

    public static int Device_CreateVertexShader(nint dev, ReadOnlySpan<byte> bytecode, out nint vs)
    {
        nint s = 0;
        fixed (byte* p = bytecode)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)(*(nint**)dev)[12])(dev, p, (nuint)bytecode.Length, 0, &s);
            vs = s;
            return hr;
        }
    }

    public static int Device_CreatePixelShader(nint dev, ReadOnlySpan<byte> bytecode, out nint ps)
    {
        nint s = 0;
        fixed (byte* p = bytecode)
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)(*(nint**)dev)[15])(dev, p, (nuint)bytecode.Length, 0, &s);
            ps = s;
            return hr;
        }
    }

    public static int Device_CreateBlendState(nint dev, in D3D11_BLEND_DESC desc, out nint state)
    {
        D3D11_BLEND_DESC d = desc;
        nint s = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, D3D11_BLEND_DESC*, nint*, int>)(*(nint**)dev)[20])(dev, &d, &s);
        state = s;
        return hr;
    }

    public static int Device_CreateRasterizerState(nint dev, in D3D11_RASTERIZER_DESC desc, out nint state)
    {
        D3D11_RASTERIZER_DESC d = desc;
        nint s = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, D3D11_RASTERIZER_DESC*, nint*, int>)(*(nint**)dev)[22])(dev, &d, &s);
        state = s;
        return hr;
    }

    public static int Device_CreateSamplerState(nint dev, in D3D11_SAMPLER_DESC desc, out nint state)
    {
        D3D11_SAMPLER_DESC d = desc;
        nint s = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, D3D11_SAMPLER_DESC*, nint*, int>)(*(nint**)dev)[23])(dev, &d, &s);
        state = s;
        return hr;
    }

    public static int Device_GetDeviceRemovedReason(nint dev) =>
        ((delegate* unmanaged[Stdcall]<nint, int>)(*(nint**)dev)[39])(dev);

    // ---- ID3D11DeviceContext ----
    public static void Ctx_VSSetConstantBuffers(nint ctx, uint slot, uint count, nint* bufs) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[7])(ctx, slot, count, bufs);

    public static void Ctx_PSSetShaderResources(nint ctx, uint slot, uint count, nint* srvs) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[8])(ctx, slot, count, srvs);

    public static void Ctx_PSSetShader(nint ctx, nint ps) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)(*(nint**)ctx)[9])(ctx, ps, null, 0);

    public static void Ctx_PSSetSamplers(nint ctx, uint slot, uint count, nint* samplers) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[10])(ctx, slot, count, samplers);

    public static void Ctx_VSSetShader(nint ctx, nint vs) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint*, uint, void>)(*(nint**)ctx)[11])(ctx, vs, null, 0);

    public static void Ctx_Draw(nint ctx, uint vertexCount, uint startVertex) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, void>)(*(nint**)ctx)[13])(ctx, vertexCount, startVertex);

    public static int Ctx_Map(nint ctx, nint res, uint subresource, uint mapType, uint mapFlags, out D3D11_MAPPED_SUBRESOURCE mapped)
    {
        D3D11_MAPPED_SUBRESOURCE m = default;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, D3D11_MAPPED_SUBRESOURCE*, int>)(*(nint**)ctx)[14])(
            ctx, res, subresource, mapType, mapFlags, &m);
        mapped = m;
        return hr;
    }

    public static void Ctx_Unmap(nint ctx, nint res, uint subresource) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)(*(nint**)ctx)[15])(ctx, res, subresource);

    public static void Ctx_PSSetConstantBuffers(nint ctx, uint slot, uint count, nint* bufs) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[16])(ctx, slot, count, bufs);

    public static void Ctx_IASetInputLayout(nint ctx, nint layout) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)(*(nint**)ctx)[17])(ctx, layout);

    public static void Ctx_DrawInstanced(nint ctx, uint vertexCount, uint instanceCount, uint startVertex, uint startInstance) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, void>)(*(nint**)ctx)[21])(ctx, vertexCount, instanceCount, startVertex, startInstance);

    public static void Ctx_IASetPrimitiveTopology(nint ctx, uint topology) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, void>)(*(nint**)ctx)[24])(ctx, topology);

    public static void Ctx_VSSetShaderResources(nint ctx, uint slot, uint count, nint* srvs) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)(*(nint**)ctx)[25])(ctx, slot, count, srvs);

    public static void Ctx_OMSetRenderTargets(nint ctx, uint count, nint* rtvs, nint dsv) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)(*(nint**)ctx)[33])(ctx, count, rtvs, dsv);

    public static void Ctx_OMSetBlendState(nint ctx, nint blendState, float* factor, uint mask) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, float*, uint, void>)(*(nint**)ctx)[35])(ctx, blendState, factor, mask);

    public static void Ctx_RSSetState(nint ctx, nint rs) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, void>)(*(nint**)ctx)[43])(ctx, rs);

    public static void Ctx_RSSetViewports(nint ctx, uint count, D3D11_VIEWPORT* vps) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, D3D11_VIEWPORT*, void>)(*(nint**)ctx)[44])(ctx, count, vps);

    public static void Ctx_RSSetScissorRects(nint ctx, uint count, D3D11_RECT* rects) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, D3D11_RECT*, void>)(*(nint**)ctx)[45])(ctx, count, rects);

    public static void Ctx_CopySubresourceRegion(nint ctx, nint dst, uint dstSub, uint dstX, uint dstY, uint dstZ, nint src, uint srcSub, D3D11_BOX* srcBox) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, nint, uint, D3D11_BOX*, void>)(*(nint**)ctx)[46])(
            ctx, dst, dstSub, dstX, dstY, dstZ, src, srcSub, srcBox);

    public static void Ctx_CopyResource(nint ctx, nint dst, nint src) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)(*(nint**)ctx)[47])(ctx, dst, src);

    public static void Ctx_UpdateSubresource(nint ctx, nint dst, uint dstSub, D3D11_BOX* dstBox, void* srcData, uint rowPitch, uint depthPitch) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, D3D11_BOX*, void*, uint, uint, void>)(*(nint**)ctx)[48])(
            ctx, dst, dstSub, dstBox, srcData, rowPitch, depthPitch);

    public static void Ctx_ClearRenderTargetView(nint ctx, nint rtv, Vector4 color)
    {
        Vector4 c = color;
        ((delegate* unmanaged[Stdcall]<nint, nint, float*, void>)(*(nint**)ctx)[50])(ctx, rtv, (float*)&c);
    }

    public static void Ctx_Flush(nint ctx) =>
        ((delegate* unmanaged[Stdcall]<nint, void>)(*(nint**)ctx)[111])(ctx);
}

[StructLayout(LayoutKind.Sequential)]
internal struct DXGI_SAMPLE_DESC
{
    public uint Count;
    public uint Quality;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DXGI_SWAP_CHAIN_DESC1
{
    public uint Width;
    public uint Height;
    public uint Format;
    public int Stereo;
    public DXGI_SAMPLE_DESC SampleDesc;
    public uint BufferUsage;
    public uint BufferCount;
    public uint Scaling;
    public uint SwapEffect;
    public uint AlphaMode;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DXGI_ADAPTER_DESC1
{
    public fixed char Description[128];
    public uint VendorId;
    public uint DeviceId;
    public uint SubSysId;
    public uint Revision;
    public nuint DedicatedVideoMemory;
    public nuint DedicatedSystemMemory;
    public nuint SharedSystemMemory;
    public uint AdapterLuidLow;
    public int AdapterLuidHigh;
    public uint Flags;

    public string GetDescription()
    {
        fixed (char* p = Description)
        {
            int len = 0;
            while (len < 128 && p[len] != '\0') len++;
            return new string(p, 0, len);
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BUFFER_DESC
{
    public uint ByteWidth;
    public uint Usage;
    public uint BindFlags;
    public uint CPUAccessFlags;
    public uint MiscFlags;
    public uint StructureByteStride;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_TEXTURE2D_DESC
{
    public uint Width;
    public uint Height;
    public uint MipLevels;
    public uint ArraySize;
    public uint Format;
    public DXGI_SAMPLE_DESC SampleDesc;
    public uint Usage;
    public uint BindFlags;
    public uint CPUAccessFlags;
    public uint MiscFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct D3D11_SUBRESOURCE_DATA
{
    public void* pSysMem;
    public uint SysMemPitch;
    public uint SysMemSlicePitch;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BUFFEREX_SRV
{
    public uint FirstElement;
    public uint NumElements;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_SHADER_RESOURCE_VIEW_DESC
{
    public uint Format;
    public uint ViewDimension;
    public D3D11_BUFFEREX_SRV BufferEx;
    public uint _pad; // union is 16 bytes (Texture2DMSArray / TextureCubeArray)
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RENDER_TARGET_BLEND_DESC
{
    public int BlendEnable;
    public uint SrcBlend;
    public uint DestBlend;
    public uint BlendOp;
    public uint SrcBlendAlpha;
    public uint DestBlendAlpha;
    public uint BlendOpAlpha;
    public byte RenderTargetWriteMask;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BLEND_DESC
{
    public int AlphaToCoverageEnable;
    public int IndependentBlendEnable;
    public D3D11_RENDER_TARGET_BLEND_DESC RT0;
    public D3D11_RENDER_TARGET_BLEND_DESC RT1;
    public D3D11_RENDER_TARGET_BLEND_DESC RT2;
    public D3D11_RENDER_TARGET_BLEND_DESC RT3;
    public D3D11_RENDER_TARGET_BLEND_DESC RT4;
    public D3D11_RENDER_TARGET_BLEND_DESC RT5;
    public D3D11_RENDER_TARGET_BLEND_DESC RT6;
    public D3D11_RENDER_TARGET_BLEND_DESC RT7;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RASTERIZER_DESC
{
    public uint FillMode;
    public uint CullMode;
    public int FrontCounterClockwise;
    public int DepthBias;
    public float DepthBiasClamp;
    public float SlopeScaledDepthBias;
    public int DepthClipEnable;
    public int ScissorEnable;
    public int MultisampleEnable;
    public int AntialiasedLineEnable;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_SAMPLER_DESC
{
    public uint Filter;
    public uint AddressU;
    public uint AddressV;
    public uint AddressW;
    public float MipLODBias;
    public uint MaxAnisotropy;
    public uint ComparisonFunc;
    public float BorderColor0;
    public float BorderColor1;
    public float BorderColor2;
    public float BorderColor3;
    public float MinLOD;
    public float MaxLOD;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_VIEWPORT
{
    public float TopLeftX;
    public float TopLeftY;
    public float Width;
    public float Height;
    public float MinDepth;
    public float MaxDepth;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_BOX
{
    public uint Left;
    public uint Top;
    public uint Front;
    public uint Right;
    public uint Bottom;
    public uint Back;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct D3D11_MAPPED_SUBRESOURCE
{
    public void* pData;
    public uint RowPitch;
    public uint DepthPitch;
}

/// <summary>Thrown when a Direct3D 11 or DXGI call fails.</summary>
public sealed class D3D11Exception(string message, int hresult = 0) : Exception(message)
{
    public int HResultCode { get; } = hresult;
    public bool IsDeviceLost => D3D11Native.IsDeviceLost(HResultCode);
}
