// Hand-written Objective-C runtime and Metal framework bindings (zero third-party dependencies).
// Uses typed unmanaged function pointers over objc_msgSend for NativeAOT compatibility and zero boxing.

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace Luno.Metal.Interop;

internal static unsafe class MetalObjC
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const string MetalFramework = "/System/Library/Frameworks/Metal.framework/Metal";
    private const string QuartzCoreFramework = "/System/Library/Frameworks/QuartzCore.framework/QuartzCore";
    private const string CoreGraphicsFramework = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string FoundationFramework = "/System/Library/Frameworks/Foundation.framework/Foundation";

    private static readonly ConcurrentDictionary<string, nint> SelectorCache = new();
    private static readonly object LoadGate = new();
    private static bool _loaded;

    private static nint _msgSend;
    private static nint _msgSendStret;
    private static delegate* unmanaged[Cdecl]<nint> _createSystemDefaultDevice;
    private static delegate* unmanaged[Cdecl]<nint> _poolPush;
    private static delegate* unmanaged[Cdecl]<nint, void> _poolPop;
    private static delegate* unmanaged[Cdecl]<byte*, nint> _objcGetClass;
    private static delegate* unmanaged[Cdecl]<byte*, nint> _selRegisterName;
    private static delegate* unmanaged[Cdecl]<nint, nint> _cgColorSpaceCreateWithName;
    private static delegate* unmanaged[Cdecl]<nint, void> _cgColorSpaceRelease;
    private static nint _kCGColorSpaceSRGB;

    public static bool IsAvailable => OperatingSystem.IsMacOS();

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (LoadGate)
        {
            if (_loaded) return;
            if (!OperatingSystem.IsMacOS())
            {
                throw new PlatformNotSupportedException("luno.metal: native Metal renderer requires macOS");
            }

            nint objc = NativeLibrary.Load(LibObjC);
            NativeLibrary.Load(FoundationFramework);
            NativeLibrary.Load(QuartzCoreFramework);
            nint cg = NativeLibrary.Load(CoreGraphicsFramework);
            nint metal = NativeLibrary.Load(MetalFramework);

            _msgSend = NativeLibrary.GetExport(objc, "objc_msgSend");
            _msgSendStret = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? NativeLibrary.GetExport(objc, "objc_msgSend_stret")
                : _msgSend;
            _poolPush = (delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(objc, "objc_autoreleasePoolPush");
            _poolPop = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(objc, "objc_autoreleasePoolPop");
            _objcGetClass = (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(objc, "objc_getClass");
            _selRegisterName = (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(objc, "sel_registerName");

            _createSystemDefaultDevice = (delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(metal, "MTLCreateSystemDefaultDevice");
            _cgColorSpaceCreateWithName = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(cg, "CGColorSpaceCreateWithName");
            _cgColorSpaceRelease = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(cg, "CGColorSpaceRelease");
            nint srgbSym = NativeLibrary.GetExport(cg, "kCGColorSpaceSRGB");
            _kCGColorSpaceSRGB = *(nint*)srgbSym;

            _loaded = true;
        }
    }

    public static nint PushPool() => _poolPush();
    public static void PopPool(nint pool) => _poolPop(pool);

    public static nint CreateSystemDefaultDevice() => _createSystemDefaultDevice();

    public static nint CreateSrgbColorSpace() => _cgColorSpaceCreateWithName(_kCGColorSpaceSRGB);
    public static void ReleaseColorSpace(nint cs) { if (cs != 0) _cgColorSpaceRelease(cs); }

    public static nint GetClass(string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name + '\0');
        fixed (byte* p = bytes)
        {
            return _objcGetClass(p);
        }
    }

    public static nint Sel(string name) => SelectorCache.GetOrAdd(name, static n =>
    {
        byte[] bytes = Encoding.UTF8.GetBytes(n + '\0');
        fixed (byte* p = bytes)
        {
            return _selRegisterName(p);
        }
    });

    // ---- Foundation NSString helpers ----

    public static nint CreateNSString(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text + '\0');
        nint cls = GetClass("NSString");
        fixed (byte* p = utf8)
        {
            return SendNint(cls, Sel("stringWithUTF8String:"), (nint)p);
        }
    }

    public static string? ReadNSString(nint nsString)
    {
        if (nsString == 0) return null;
        nint utf8 = SendNint(nsString, Sel("UTF8String"));
        return utf8 == 0 ? string.Empty : Marshal.PtrToStringUTF8(utf8);
    }

    public static void Retain(nint obj) { if (obj != 0) SendVoid(obj, Sel("retain")); }
    public static void Release(nint obj) { if (obj != 0) SendVoid(obj, Sel("release")); }

    // ---- Typed objc_msgSend wrappers ----

    public static void SendVoid(nint target, nint sel) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_msgSend)(target, sel);

    public static void SendVoid(nint target, nint sel, nint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, void>)_msgSend)(target, sel, a);

    public static void SendVoid(nint target, nint sel, nuint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, void>)_msgSend)(target, sel, a);

    public static void SendVoid(nint target, nint sel, byte a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)_msgSend)(target, sel, a);

    public static void SendVoid(nint target, nint sel, nint a, nuint b) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nuint, void>)_msgSend)(target, sel, a, b);

    public static void SendVoid(nint target, nint sel, nint a, nuint b, nuint c) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nuint, nuint, void>)_msgSend)(target, sel, a, b, c);

    public static void SendVoid(nint target, nint sel, void* a, nuint b, nuint c) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, void*, nuint, nuint, void>)_msgSend)(target, sel, a, b, c);

    public static void SendVoid(nint target, nint sel, nuint a, nuint b, nuint c) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, nuint, nuint, void>)_msgSend)(target, sel, a, b, c);

    public static void SendVoid(nint target, nint sel, nuint a, nuint b, nuint c, nuint d) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, nuint, nuint, nuint, void>)_msgSend)(target, sel, a, b, c, d);

    public static void SendVoid(nint target, nint sel, nuint a, nuint b, nuint c, nuint d, nuint e) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, nuint, nuint, nuint, nuint, void>)_msgSend)(target, sel, a, b, c, d, e);

    public static void SendVoid(nint target, nint sel, double a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, double, void>)_msgSend)(target, sel, a);

    public static void SendVoid(nint target, nint sel, CGSize size) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGSize, void>)_msgSend)(target, sel, size);

    public static void SendVoid(nint target, nint sel, MTLClearColor color) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, MTLClearColor, void>)_msgSend)(target, sel, color);

    public static void SendVoid(nint target, nint sel, MTLScissorRect rect) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, MTLScissorRect, void>)_msgSend)(target, sel, rect);

    public static void SendVoid(nint target, nint sel, MTLViewport viewport) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, MTLViewport, void>)_msgSend)(target, sel, viewport);

    public static void SendReplaceRegion(nint texture, nint sel, MTLRegion region, nuint mipmapLevel, void* bytes, nuint bytesPerRow) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, MTLRegion, nuint, void*, nuint, void>)_msgSend)(texture, sel, region, mipmapLevel, bytes, bytesPerRow);

    public static void SendGetBytes(nint texture, nint sel, void* bytes, nuint bytesPerRow, MTLRegion region, nuint mipmapLevel) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, void*, nuint, MTLRegion, nuint, void>)_msgSend)(texture, sel, bytes, bytesPerRow, region, mipmapLevel);

    public static void SendCopyTexture(
        nint blitEncoder, nint sel,
        nint srcTex, nuint srcSlice, nuint srcLevel, MTLOrigin srcOrigin, MTLSize srcSize,
        nint dstTex, nuint dstSlice, nuint dstLevel, MTLOrigin dstOrigin) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nuint, nuint, MTLOrigin, MTLSize, nint, nuint, nuint, MTLOrigin, void>)_msgSend)(
            blitEncoder, sel, srcTex, srcSlice, srcLevel, srcOrigin, srcSize, dstTex, dstSlice, dstLevel, dstOrigin);

    public static nint SendNint(nint target, nint sel) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_msgSend)(target, sel);

    public static nint SendNint(nint target, nint sel, nint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)_msgSend)(target, sel, a);

    public static nint SendNint(nint target, nint sel, nuint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, nint>)_msgSend)(target, sel, a);

    public static nint SendNint(nint target, nint sel, nuint a, nuint b) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, nuint, nint>)_msgSend)(target, sel, a, b);

    public static nint SendNint(nint target, nint sel, nint a, nint* err) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint*, nint>)_msgSend)(target, sel, a, err);

    public static nint SendNint(nint target, nint sel, nint a, nint b, nint* err) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint*, nint>)_msgSend)(target, sel, a, b, err);

    public static nint SendTextureDesc2D(nint cls, nint sel, nuint pixelFormat, nuint width, nuint height, byte mipmapped) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, nuint, nuint, byte, nint>)_msgSend)(cls, sel, pixelFormat, width, height, mipmapped);

    public static nuint SendNuint(nint target, nint sel) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint>)_msgSend)(target, sel);

    public static CGRect SendRect(nint target, nint sel)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            CGRect r;
            ((delegate* unmanaged[Cdecl]<CGRect*, nint, nint, void>)_msgSendStret)(&r, target, sel);
            return r;
        }
        return ((delegate* unmanaged[Cdecl]<nint, nint, CGRect>)_msgSend)(target, sel);
    }
}
