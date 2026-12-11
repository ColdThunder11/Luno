// 64-bit Metal & CoreGraphics value types and constants (zero third-party dependencies).
// Sizes and alignments match macOS arm64 & x86_64 ABIs.

using System.Runtime.InteropServices;

namespace Luno.Metal.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct MTLOrigin
{
    public nuint X, Y, Z;
    public MTLOrigin(nuint x, nuint y, nuint z = 0) { X = x; Y = y; Z = z; }
}

[StructLayout(LayoutKind.Sequential)]
internal struct MTLSize
{
    public nuint Width, Height, Depth;
    public MTLSize(nuint width, nuint height, nuint depth = 1) { Width = width; Height = height; Depth = depth; }
}

/// <summary>MTLRegion (48 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MTLRegion
{
    public MTLOrigin Origin;
    public MTLSize Size;

    public static MTLRegion Make2D(int x, int y, int width, int height) => new()
    {
        Origin = new MTLOrigin((nuint)x, (nuint)y, 0),
        Size = new MTLSize((nuint)width, (nuint)height, 1),
    };
}

/// <summary>MTLScissorRect (32 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MTLScissorRect
{
    public nuint X, Y, Width, Height;

    public MTLScissorRect(int x, int y, int width, int height)
    {
        X = (nuint)x;
        Y = (nuint)y;
        Width = (nuint)width;
        Height = (nuint)height;
    }
}

/// <summary>MTLClearColor (32 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MTLClearColor
{
    public double Red, Green, Blue, Alpha;

    public MTLClearColor(double r, double g, double b, double a)
    {
        Red = r;
        Green = g;
        Blue = b;
        Alpha = a;
    }
}

/// <summary>MTLViewport (48 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MTLViewport
{
    public double OriginX, OriginY, Width, Height, ZNear, ZFar;

    public MTLViewport(double x, double y, double w, double h, double zNear = 0.0, double zFar = 1.0)
    {
        OriginX = x;
        OriginY = y;
        Width = w;
        Height = h;
        ZNear = zNear;
        ZFar = zFar;
    }
}

/// <summary>CGSize (16 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CGSize
{
    public double Width, Height;
    public CGSize(double width, double height) { Width = width; Height = height; }
}

/// <summary>CGRect (32 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CGRect
{
    public double X, Y, Width, Height;
}

/// <summary>Matches `struct Pass` in shader.metal (48 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MTLPassConstants
{
    public int OriginX, OriginY;
    public int LimitX, LimitY;
    public int ShiftX, ShiftY;
    public int DirX, DirY;
    public int Down;
    public int Radius;
    public float Sigma;
    public int Mode;
}

internal static class MtlConst
{
    // MTLPixelFormat
    public const nuint PixelFormatR8Unorm = 10;
    public const nuint PixelFormatRGBA8Unorm = 70;
    public const nuint PixelFormatBGRA8Unorm = 80;
    public const nuint PixelFormatRGBA16Float = 115;
    public const nuint PixelFormatRGBA32Float = 125;

    // MTLTextureUsage
    public const nuint UsageShaderRead = 1;
    public const nuint UsageRenderTarget = 4;

    // MTLStorageMode / MTLResourceOptions
    public const nuint StorageModeShared = 0;
    public const nuint StorageModePrivate = 2;
    public const nuint ResourceStorageModeShared = 0;

    // MTLLoadAction / MTLStoreAction
    public const nuint LoadActionDontCare = 0;
    public const nuint LoadActionLoad = 1;
    public const nuint LoadActionClear = 2;
    public const nuint StoreActionStore = 1;

    // MTLPrimitiveType
    public const nuint PrimitiveTypeTriangleStrip = 4;

    // MTLBlendFactor
    public const nuint BlendFactorZero = 0;
    public const nuint BlendFactorOne = 1;
    public const nuint BlendFactorOneMinusSourceAlpha = 5;
    public const nuint BlendFactorOneMinusSource1Color = 16;
    public const nuint BlendFactorOneMinusSource1Alpha = 18;

    // MTLBlendOperation
    public const nuint BlendOperationAdd = 0;

    // MTLSamplerMinMagFilter / MTLSamplerAddressMode
    public const nuint SamplerMinMagFilterLinear = 1;
    public const nuint SamplerAddressModeClampToEdge = 0;
}
