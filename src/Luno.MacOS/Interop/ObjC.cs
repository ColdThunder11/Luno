// Hand-written Objective-C Runtime, CoreFoundation, CoreGraphics, CoreText, and AppKit bindings
// for macOS (zero third-party dependencies, NativeAOT compatible).

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace Luno.MacOS.Interop;

/// <summary>NSPoint / CGPoint (16 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CGPoint
{
    public double X, Y;
    public CGPoint(double x, double y) { X = x; Y = y; }
}

/// <summary>NSSize / CGSize (16 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CGSize
{
    public double Width, Height;
    public CGSize(double width, double height) { Width = width; Height = height; }
}

/// <summary>NSRect / CGRect (32 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CGRect
{
    public CGPoint Origin;
    public CGSize Size;

    public CGRect(double x, double y, double w, double h)
    {
        Origin = new CGPoint(x, y);
        Size = new CGSize(w, h);
    }
}

/// <summary>NSRange / CFRange (16 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CFRange
{
    public nint Location, Length;
    public CFRange(nint location, nint length) { Location = location; Length = length; }
}

/// <summary>CGAffineTransform (48 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CGAffineTransform
{
    public double A, B, C, D, Tx, Ty;
    public static readonly CGAffineTransform Identity = new() { A = 1, D = 1 };
}

/// <summary>CFRunLoopSourceContext (80 bytes on 64-bit macOS).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CFRunLoopSourceContext
{
    public nint Version;
    public void* Info;
    public nint Retain;
    public nint Release;
    public nint CopyDescription;
    public nint Equal;
    public nint Hash;
    public nint Schedule;
    public nint Cancel;
    public delegate* unmanaged[Cdecl]<void*, void> Perform;
}

internal static class AppKitConst
{
    // NSWindowStyleMask
    public const nuint StyleBorderless = 0;
    public const nuint StyleTitled = 1 << 0;
    public const nuint StyleClosable = 1 << 1;
    public const nuint StyleMiniaturizable = 1 << 2;
    public const nuint StyleResizable = 1 << 3;
    public const nuint StyleFullSizeContentView = 1 << 15;

    // NSBackingStoreType
    public const nuint BackingStoreBuffered = 2;

    // NSApplicationActivationPolicy
    public const nint ActivationPolicyRegular = 0;

    // NSTrackingAreaOptions
    public const nuint TrackingMouseEnteredAndExited = 0x01;
    public const nuint TrackingMouseMoved = 0x02;
    public const nuint TrackingActiveAlways = 0x80;
    public const nuint TrackingInVisibleRect = 0x200;

    // NSModalResponse
    public const nint ModalResponseOK = 1;

    // NSWindowLevel
    public const nint FloatingWindowLevel = 3;
    public const nint NormalWindowLevel = 0;

    // NSNotFound (64-bit)
    public static readonly nint NSNotFound = nint.MaxValue;
}

internal static unsafe class ObjC
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const string FoundationFramework = "/System/Library/Frameworks/Foundation.framework/Foundation";
    private const string CoreFoundationFramework = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreGraphicsFramework = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string ImageIOFramework = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    private const string CoreTextFramework = "/System/Library/Frameworks/CoreText.framework/CoreText";
    private const string QuartzCoreFramework = "/System/Library/Frameworks/QuartzCore.framework/QuartzCore";
    private const string AppKitFramework = "/System/Library/Frameworks/AppKit.framework/AppKit";

    private static readonly ConcurrentDictionary<string, nint> SelectorCache = new();
    private static readonly object LoadGate = new();
    private static volatile bool _loaded;

    private static nint _libCF;
    private static nint _libCG;
    internal static bool HasImageIO => CGImageSourceCreateWithData != null && CGImageSourceCreateImageAtIndex != null;
    private static nint _libCT;
    private static nint _libAppKit;

    private static nint _msgSend;
    private static nint _msgSendStret;
    private static delegate* unmanaged[Cdecl]<nint> _poolPush;
    private static delegate* unmanaged[Cdecl]<nint, void> _poolPop;
    private static delegate* unmanaged[Cdecl]<byte*, nint> _objcGetClass;
    private static delegate* unmanaged[Cdecl]<byte*, nint> _selRegisterName;
    private static delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint> _objcAllocateClassPair;
    private static delegate* unmanaged[Cdecl]<nint, void> _objcRegisterClassPair;
    private static delegate* unmanaged[Cdecl]<nint, nint, nint, byte*, byte> _classAddMethod;
    private static delegate* unmanaged[Cdecl]<byte*, nint> _objcGetProtocol;
    private static delegate* unmanaged[Cdecl]<nint, nint, byte> _classAddProtocol;

    // CoreFoundation
    internal static delegate* unmanaged[Cdecl]<nint> CFRunLoopGetMain;
    internal static delegate* unmanaged[Cdecl]<nint, nint, CFRunLoopSourceContext*, nint> CFRunLoopSourceCreate;
    internal static delegate* unmanaged[Cdecl]<nint, nint, nint, void> CFRunLoopAddSource;
    internal static delegate* unmanaged[Cdecl]<nint, void> CFRunLoopSourceSignal;
    internal static delegate* unmanaged[Cdecl]<nint, void> CFRunLoopWakeUp;
    internal static delegate* unmanaged[Cdecl]<nint, void> CFRelease;
    internal static delegate* unmanaged[Cdecl]<nint, nint> CFRetain;
    internal static delegate* unmanaged[Cdecl]<nint, char*, nint, nint> CFStringCreateWithCharacters;
    internal static delegate* unmanaged[Cdecl]<nint, nint, nint, nint> CFAttributedStringCreate;
    internal static delegate* unmanaged[Cdecl]<nint, nint*, nint*, nint, nint, nint, nint> CFDictionaryCreate;
    internal static delegate* unmanaged[Cdecl]<nint, byte*, nint, nint> CFDataCreate;
    internal static nint KCFRunLoopCommonModes;
    internal static nint KCFTypeDictionaryKeyCallBacks;
    internal static nint KCFTypeDictionaryValueCallBacks;

    // CoreGraphics
    internal static delegate* unmanaged[Cdecl]<nint, nint> CGColorSpaceCreateWithName;
    internal static delegate* unmanaged[Cdecl]<nint> CGColorSpaceCreateDeviceGray;
    internal static delegate* unmanaged[Cdecl]<nint, void> CGColorSpaceRelease;
    internal static delegate* unmanaged[Cdecl]<void*, nuint, nuint, nuint, nuint, nint, uint, nint> CGBitmapContextCreate;
    internal static delegate* unmanaged[Cdecl]<nint, void> CGContextRelease;
    internal static delegate* unmanaged[Cdecl]<nint, double, double, double, double, void> CGContextSetRGBFillColor;
    internal static delegate* unmanaged[Cdecl]<nint, double, double, void> CGContextSetGrayFillColor;
    internal static delegate* unmanaged[Cdecl]<nint, byte, void> CGContextSetShouldAntialias;
    internal static delegate* unmanaged[Cdecl]<nint, byte, void> CGContextSetShouldSmoothFonts;
    internal static delegate* unmanaged[Cdecl]<nint, byte, void> CGContextSetAllowsFontSmoothing;
    internal static delegate* unmanaged[Cdecl]<nint, byte, void> CGContextSetAllowsFontSubpixelPositioning;
    internal static delegate* unmanaged[Cdecl]<nint, byte, void> CGContextSetShouldSubpixelPositionFonts;
    internal static delegate* unmanaged[Cdecl]<nint, double, double, void> CGContextScaleCTM;
    internal static delegate* unmanaged[Cdecl]<nint, nint> CGBitmapContextCreateImage;
    internal static delegate* unmanaged[Cdecl]<nint, void> CGImageRelease;
    internal static delegate* unmanaged[Cdecl]<nint, nuint> CGImageGetWidth;
    internal static delegate* unmanaged[Cdecl]<nint, nuint> CGImageGetHeight;
    internal static delegate* unmanaged[Cdecl]<nint, CGRect, nint, void> CGContextDrawImage;
    internal static delegate* unmanaged[Cdecl]<nint, nint, nint> CGImageSourceCreateWithData;
    internal static delegate* unmanaged[Cdecl]<nint, nuint, nint, nint> CGImageSourceCreateImageAtIndex;
    internal static delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint, nint> CGDataProviderCreateWithData;
    internal static delegate* unmanaged[Cdecl]<nint, void> CGDataProviderRelease;
    internal static delegate* unmanaged[Cdecl]<nuint, nuint, nuint, nuint, nuint, nint, uint, nint, double*, byte, int, nint> CGImageCreate;
    internal static nint KCGColorSpaceSRGB;

    // CoreText
    internal static delegate* unmanaged[Cdecl]<nint, double, CGAffineTransform*, nint> CTFontCreateWithName;
    internal static delegate* unmanaged[Cdecl]<uint, double, nint, nint> CTFontCreateUIFontForLanguage;
    internal static delegate* unmanaged[Cdecl]<nint, double> CTFontGetAscent;
    internal static delegate* unmanaged[Cdecl]<nint, double> CTFontGetDescent;
    internal static delegate* unmanaged[Cdecl]<nint, double> CTFontGetLeading;
    internal static delegate* unmanaged[Cdecl]<nint, double> CTFontGetCapHeight;
    internal static delegate* unmanaged[Cdecl]<nint, uint> CTFontGetSymbolicTraits;
    internal static delegate* unmanaged[Cdecl]<nint, uint, ushort*, CGRect*, nint, CGRect> CTFontGetBoundingRectsForGlyphs;
    internal static delegate* unmanaged[Cdecl]<nint, ushort*, CGPoint*, nuint, nint, void> CTFontDrawGlyphs;
    internal static delegate* unmanaged[Cdecl]<nint, nint> CTTypesetterCreateWithAttributedString;
    internal static delegate* unmanaged[Cdecl]<nint, nint, double, nint> CTTypesetterSuggestLineBreak;
    internal static delegate* unmanaged[Cdecl]<nint, CFRange, nint> CTTypesetterCreateLine;
    internal static delegate* unmanaged[Cdecl]<nint, nint> CTLineGetGlyphRuns;
    internal static delegate* unmanaged[Cdecl]<nint, double*, double*, double*, double> CTLineGetTypographicBounds;
    internal static delegate* unmanaged[Cdecl]<nint, nint> CTRunGetGlyphCount;
    internal static delegate* unmanaged[Cdecl]<nint, nint> CTRunGetAttributes;
    internal static delegate* unmanaged[Cdecl]<nint, CFRange, ushort*, void> CTRunGetGlyphs;
    internal static delegate* unmanaged[Cdecl]<nint, CFRange, CGPoint*, void> CTRunGetPositions;
    internal static delegate* unmanaged[Cdecl]<nint, CFRange, CGSize*, void> CTRunGetAdvances;
    internal static delegate* unmanaged[Cdecl]<nint, CFRange, nint*, void> CTRunGetStringIndices;
    internal static delegate* unmanaged[Cdecl]<nint, uint> CTRunGetStatus;
    internal static delegate* unmanaged[Cdecl]<nint, nint> CFArrayGetCount;
    internal static delegate* unmanaged[Cdecl]<nint, nint, nint> CFArrayGetValueAtIndex;
    internal static delegate* unmanaged[Cdecl]<nint, nint, nint> CFDictionaryGetValue;
    internal static nint KCTFontAttributeName;

    // AppKit string constants
    internal static nint NSPasteboardTypeString;
    internal static nint NSPasteboardTypeFileURL;
    internal static delegate* unmanaged[Cdecl]<nint, nint, void> NSAccessibilityPostNotification;

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (LoadGate)
        {
            if (_loaded) return;
            if (!OperatingSystem.IsMacOS())
            {
                throw new PlatformNotSupportedException("luno.macos: native Cocoa/CoreText backend requires macOS");
            }

            if (RuntimeInformation.ProcessArchitecture is not (Architecture.Arm64 or Architecture.X64))
                throw new PlatformNotSupportedException("Luno.AppKit requires macOS arm64 or x64.");

            nint objc = NativeLibrary.Load(LibObjC);
            NativeLibrary.Load(FoundationFramework);
            _libCF = NativeLibrary.Load(CoreFoundationFramework);
            _libCG = NativeLibrary.Load(CoreGraphicsFramework);
            _libCT = NativeLibrary.Load(CoreTextFramework);
            NativeLibrary.Load(QuartzCoreFramework);
            _libAppKit = NativeLibrary.Load(AppKitFramework);

            _msgSend = NativeLibrary.GetExport(objc, "objc_msgSend");
            _msgSendStret = RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? NativeLibrary.GetExport(objc, "objc_msgSend_stret")
                : _msgSend;
            _poolPush = (delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(objc, "objc_autoreleasePoolPush");
            _poolPop = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(objc, "objc_autoreleasePoolPop");
            _objcGetClass = (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(objc, "objc_getClass");
            _selRegisterName = (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(objc, "sel_registerName");
            _objcAllocateClassPair = (delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint>)NativeLibrary.GetExport(objc, "objc_allocateClassPair");
            _objcRegisterClassPair = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(objc, "objc_registerClassPair");
            _classAddMethod = (delegate* unmanaged[Cdecl]<nint, nint, nint, byte*, byte>)NativeLibrary.GetExport(objc, "class_addMethod");
            _objcGetProtocol = (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(objc, "objc_getProtocol");
            _classAddProtocol = (delegate* unmanaged[Cdecl]<nint, nint, byte>)NativeLibrary.GetExport(objc, "class_addProtocol");

            // CoreFoundation
            CFRunLoopGetMain = (delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(_libCF, "CFRunLoopGetMain");
            CFRunLoopSourceCreate = (delegate* unmanaged[Cdecl]<nint, nint, CFRunLoopSourceContext*, nint>)NativeLibrary.GetExport(_libCF, "CFRunLoopSourceCreate");
            CFRunLoopAddSource = (delegate* unmanaged[Cdecl]<nint, nint, nint, void>)NativeLibrary.GetExport(_libCF, "CFRunLoopAddSource");
            CFRunLoopSourceSignal = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(_libCF, "CFRunLoopSourceSignal");
            CFRunLoopWakeUp = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(_libCF, "CFRunLoopWakeUp");
            CFRelease = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(_libCF, "CFRelease");
            CFRetain = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCF, "CFRetain");
            CFStringCreateWithCharacters = (delegate* unmanaged[Cdecl]<nint, char*, nint, nint>)NativeLibrary.GetExport(_libCF, "CFStringCreateWithCharacters");
            CFAttributedStringCreate = (delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)NativeLibrary.GetExport(_libCF, "CFAttributedStringCreate");
            CFDictionaryCreate = (delegate* unmanaged[Cdecl]<nint, nint*, nint*, nint, nint, nint, nint>)NativeLibrary.GetExport(_libCF, "CFDictionaryCreate");
            CFDataCreate = (delegate* unmanaged[Cdecl]<nint, byte*, nint, nint>)NativeLibrary.GetExport(_libCF, "CFDataCreate");
            CFArrayGetCount = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCF, "CFArrayGetCount");
            CFArrayGetValueAtIndex = (delegate* unmanaged[Cdecl]<nint, nint, nint>)NativeLibrary.GetExport(_libCF, "CFArrayGetValueAtIndex");
            CFDictionaryGetValue = (delegate* unmanaged[Cdecl]<nint, nint, nint>)NativeLibrary.GetExport(_libCF, "CFDictionaryGetValue");
            KCFRunLoopCommonModes = *(nint*)NativeLibrary.GetExport(_libCF, "kCFRunLoopCommonModes");
            KCFTypeDictionaryKeyCallBacks = NativeLibrary.GetExport(_libCF, "kCFTypeDictionaryKeyCallBacks");
            KCFTypeDictionaryValueCallBacks = NativeLibrary.GetExport(_libCF, "kCFTypeDictionaryValueCallBacks");

            // CoreGraphics
            CGColorSpaceCreateWithName = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCG, "CGColorSpaceCreateWithName");
            CGColorSpaceCreateDeviceGray = (delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(_libCG, "CGColorSpaceCreateDeviceGray");
            CGColorSpaceRelease = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(_libCG, "CGColorSpaceRelease");
            CGBitmapContextCreate = (delegate* unmanaged[Cdecl]<void*, nuint, nuint, nuint, nuint, nint, uint, nint>)NativeLibrary.GetExport(_libCG, "CGBitmapContextCreate");
            CGContextRelease = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(_libCG, "CGContextRelease");
            CGContextSetRGBFillColor = (delegate* unmanaged[Cdecl]<nint, double, double, double, double, void>)NativeLibrary.GetExport(_libCG, "CGContextSetRGBFillColor");
            CGContextSetGrayFillColor = (delegate* unmanaged[Cdecl]<nint, double, double, void>)NativeLibrary.GetExport(_libCG, "CGContextSetGrayFillColor");
            CGContextSetShouldAntialias = (delegate* unmanaged[Cdecl]<nint, byte, void>)NativeLibrary.GetExport(_libCG, "CGContextSetShouldAntialias");
            CGContextSetShouldSmoothFonts = (delegate* unmanaged[Cdecl]<nint, byte, void>)NativeLibrary.GetExport(_libCG, "CGContextSetShouldSmoothFonts");
            CGContextSetAllowsFontSmoothing = (delegate* unmanaged[Cdecl]<nint, byte, void>)NativeLibrary.GetExport(_libCG, "CGContextSetAllowsFontSmoothing");
            CGContextSetAllowsFontSubpixelPositioning = (delegate* unmanaged[Cdecl]<nint, byte, void>)NativeLibrary.GetExport(_libCG, "CGContextSetAllowsFontSubpixelPositioning");
            CGContextSetShouldSubpixelPositionFonts = (delegate* unmanaged[Cdecl]<nint, byte, void>)NativeLibrary.GetExport(_libCG, "CGContextSetShouldSubpixelPositionFonts");
            CGContextScaleCTM = (delegate* unmanaged[Cdecl]<nint, double, double, void>)NativeLibrary.GetExport(_libCG, "CGContextScaleCTM");
            CGBitmapContextCreateImage = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCG, "CGBitmapContextCreateImage");
            CGImageRelease = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(_libCG, "CGImageRelease");
            CGImageGetWidth = (delegate* unmanaged[Cdecl]<nint, nuint>)NativeLibrary.GetExport(_libCG, "CGImageGetWidth");
            CGImageGetHeight = (delegate* unmanaged[Cdecl]<nint, nuint>)NativeLibrary.GetExport(_libCG, "CGImageGetHeight");
            CGContextDrawImage = (delegate* unmanaged[Cdecl]<nint, CGRect, nint, void>)NativeLibrary.GetExport(_libCG, "CGContextDrawImage");
            if (NativeLibrary.TryLoad(ImageIOFramework, out nint imageIO) &&
                NativeLibrary.TryGetExport(imageIO, "CGImageSourceCreateWithData", out nint create) &&
                NativeLibrary.TryGetExport(imageIO, "CGImageSourceCreateImageAtIndex", out nint read))
            {
                CGImageSourceCreateWithData = (delegate* unmanaged[Cdecl]<nint, nint, nint>)create;
                CGImageSourceCreateImageAtIndex = (delegate* unmanaged[Cdecl]<nint, nuint, nint, nint>)read;
            }
            CGDataProviderCreateWithData = (delegate* unmanaged[Cdecl]<nint, byte*, nuint, nint, nint>)NativeLibrary.GetExport(_libCG, "CGDataProviderCreateWithData");
            CGDataProviderRelease = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(_libCG, "CGDataProviderRelease");
            CGImageCreate = (delegate* unmanaged[Cdecl]<nuint, nuint, nuint, nuint, nuint, nint, uint, nint, double*, byte, int, nint>)NativeLibrary.GetExport(_libCG, "CGImageCreate");
            KCGColorSpaceSRGB = *(nint*)NativeLibrary.GetExport(_libCG, "kCGColorSpaceSRGB");

            // CoreText
            CTFontCreateWithName = (delegate* unmanaged[Cdecl]<nint, double, CGAffineTransform*, nint>)NativeLibrary.GetExport(_libCT, "CTFontCreateWithName");
            CTFontCreateUIFontForLanguage = (delegate* unmanaged[Cdecl]<uint, double, nint, nint>)NativeLibrary.GetExport(_libCT, "CTFontCreateUIFontForLanguage");
            CTFontGetAscent = (delegate* unmanaged[Cdecl]<nint, double>)NativeLibrary.GetExport(_libCT, "CTFontGetAscent");
            CTFontGetDescent = (delegate* unmanaged[Cdecl]<nint, double>)NativeLibrary.GetExport(_libCT, "CTFontGetDescent");
            CTFontGetLeading = (delegate* unmanaged[Cdecl]<nint, double>)NativeLibrary.GetExport(_libCT, "CTFontGetLeading");
            CTFontGetCapHeight = (delegate* unmanaged[Cdecl]<nint, double>)NativeLibrary.GetExport(_libCT, "CTFontGetCapHeight");
            CTFontGetSymbolicTraits = (delegate* unmanaged[Cdecl]<nint, uint>)NativeLibrary.GetExport(_libCT, "CTFontGetSymbolicTraits");
            CTFontGetBoundingRectsForGlyphs = (delegate* unmanaged[Cdecl]<nint, uint, ushort*, CGRect*, nint, CGRect>)NativeLibrary.GetExport(_libCT, "CTFontGetBoundingRectsForGlyphs");
            CTFontDrawGlyphs = (delegate* unmanaged[Cdecl]<nint, ushort*, CGPoint*, nuint, nint, void>)NativeLibrary.GetExport(_libCT, "CTFontDrawGlyphs");
            CTTypesetterCreateWithAttributedString = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCT, "CTTypesetterCreateWithAttributedString");
            CTTypesetterSuggestLineBreak = (delegate* unmanaged[Cdecl]<nint, nint, double, nint>)NativeLibrary.GetExport(_libCT, "CTTypesetterSuggestLineBreak");
            CTTypesetterCreateLine = (delegate* unmanaged[Cdecl]<nint, CFRange, nint>)NativeLibrary.GetExport(_libCT, "CTTypesetterCreateLine");
            CTLineGetGlyphRuns = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCT, "CTLineGetGlyphRuns");
            CTLineGetTypographicBounds = (delegate* unmanaged[Cdecl]<nint, double*, double*, double*, double>)NativeLibrary.GetExport(_libCT, "CTLineGetTypographicBounds");
            CTRunGetGlyphCount = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCT, "CTRunGetGlyphCount");
            CTRunGetAttributes = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(_libCT, "CTRunGetAttributes");
            CTRunGetGlyphs = (delegate* unmanaged[Cdecl]<nint, CFRange, ushort*, void>)NativeLibrary.GetExport(_libCT, "CTRunGetGlyphs");
            CTRunGetPositions = (delegate* unmanaged[Cdecl]<nint, CFRange, CGPoint*, void>)NativeLibrary.GetExport(_libCT, "CTRunGetPositions");
            CTRunGetAdvances = (delegate* unmanaged[Cdecl]<nint, CFRange, CGSize*, void>)NativeLibrary.GetExport(_libCT, "CTRunGetAdvances");
            CTRunGetStringIndices = (delegate* unmanaged[Cdecl]<nint, CFRange, nint*, void>)NativeLibrary.GetExport(_libCT, "CTRunGetStringIndices");
            CTRunGetStatus = (delegate* unmanaged[Cdecl]<nint, uint>)NativeLibrary.GetExport(_libCT, "CTRunGetStatus");
            KCTFontAttributeName = *(nint*)NativeLibrary.GetExport(_libCT, "kCTFontAttributeName");

            // AppKit constants
            if (NativeLibrary.TryGetExport(_libAppKit, "NSPasteboardTypeString", out nint pbStr)) NSPasteboardTypeString = *(nint*)pbStr;
            if (NativeLibrary.TryGetExport(_libAppKit, "NSPasteboardTypeFileURL", out nint pbFile)) NSPasteboardTypeFileURL = *(nint*)pbFile;
            if (NativeLibrary.TryGetExport(_libAppKit, "NSAccessibilityPostNotification", out nint axNotify))
                NSAccessibilityPostNotification = (delegate* unmanaged[Cdecl]<nint, nint, void>)axNotify;

            if (!RespondsTo(GetClass("NSApplication"), "sharedApplication") ||
                GetClass("NSWindow") == 0 || GetClass("NSView") == 0 || !RespondsTo(GetClass("CALayer"), "layer"))
                throw new PlatformNotSupportedException("Luno requires AppKit window support and QuartzCore layers.");
            _loaded = true;
        }
    }

    public static nint PushPool() => _poolPush();
    public static void PopPool(nint pool) => _poolPop(pool);

    public static nint GetClass(string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name + '\0');
        fixed (byte* p = bytes) return _objcGetClass(p);
    }

    public static bool RespondsTo(nint target, string selector) =>
        target != 0 && SendBool(target, Sel("respondsToSelector:"), Sel(selector)) != 0;

    public static bool InstancesRespondTo(string type, string selector) =>
        SendBool(GetClass(type), Sel("instancesRespondToSelector:"), Sel(selector)) != 0;

    public static nint Sel(string name) => SelectorCache.GetOrAdd(name, static n =>
    {
        byte[] bytes = Encoding.UTF8.GetBytes(n + '\0');
        fixed (byte* p = bytes) return _selRegisterName(p);
    });

    public static nint AllocateClassPair(string superClass, string newClassName)
    {
        nint superCls = GetClass(superClass);
        byte[] bytes = Encoding.UTF8.GetBytes(newClassName + '\0');
        fixed (byte* p = bytes) return _objcAllocateClassPair(superCls, p, 0);
    }

    public static void RegisterClassPair(nint cls) => _objcRegisterClassPair(cls);

    public static bool AddMethod(nint cls, string selector, nint imp, string typeEncoding)
    {
        byte[] enc = Encoding.UTF8.GetBytes(typeEncoding + '\0');
        fixed (byte* p = enc) return _classAddMethod(cls, Sel(selector), imp, p) != 0;
    }

    public static bool AddProtocol(nint cls, string protocolName)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(protocolName + '\0');
        fixed (byte* p = bytes)
        {
            nint proto = _objcGetProtocol(p);
            return proto != 0 && _classAddProtocol(cls, proto) != 0;
        }
    }

    public static nint NSString(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text + '\0');
        fixed (byte* p = utf8) return SendNint(GetClass("NSString"), Sel("stringWithUTF8String:"), (nint)p);
    }

    public static string ReadNSString(nint ns)
    {
        if (ns == 0) return string.Empty;
        nint utf8 = SendNint(ns, Sel("UTF8String"));
        return utf8 == 0 ? string.Empty : Marshal.PtrToStringUTF8(utf8) ?? string.Empty;
    }

    public static nint AllocInit(string className) =>
        SendNint(SendNint(GetClass(className), Sel("alloc")), Sel("init"));

    public static void Retain(nint obj) { if (obj != 0) SendVoid(obj, Sel("retain")); }
    public static void Release(nint obj) { if (obj != 0) SendVoid(obj, Sel("release")); }

    // ---- Typed objc_msgSend wrappers ----
    public static void PostWakeEvent(nint app)
    {
        const nuint applicationDefined = 15;
        nint sel = Sel("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:");
        nint evt = ((delegate* unmanaged[Cdecl]<nint, nint, nuint, CGPoint, nuint, double, nint, nint, short, nint, nint, nint>)_msgSend)(
            GetClass("NSEvent"), sel, applicationDefined, default, 0, 0, 0, 0, 0, 0, 0);
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte, void>)_msgSend)(app, Sel("postEvent:atStart:"), evt, 1);
    }


    public static void SendVoid(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, void>)_msgSend)(t, s);

    public static void SendVoid(nint t, nint s, nint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, void>)_msgSend)(t, s, a);

    public static void SendVoid(nint t, nint s, nuint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, void>)_msgSend)(t, s, a);

    public static void SendVoid(nint t, nint s, byte a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, byte, void>)_msgSend)(t, s, a);

    public static void SendVoid(nint t, nint s, double a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, double, void>)_msgSend)(t, s, a);

    public static void SendVoid(nint t, nint s, CGSize a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGSize, void>)_msgSend)(t, s, a);

    public static void SendVoid(nint t, nint s, CGRect a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, void>)_msgSend)(t, s, a);

    public static void SendVoid(nint t, nint s, CGRect a, nint b) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, nint, void>)_msgSend)(t, s, a, b);

    public static void SendVoid(nint t, nint s, CGRect a, byte b) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, byte, void>)_msgSend)(t, s, a, b);

    public static void SendVoid(nint t, nint s, nint a, nint b, nint c, nint d) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, void>)_msgSend)(t, s, a, b, c, d);

    public static nint SendNint(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint>)_msgSend)(t, s);

    public static nint SendNint(nint t, nint s, nint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)_msgSend)(t, s, a);

    public static nint SendNint(nint t, nint s, nuint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint, nint>)_msgSend)(t, s, a);

    public static nint SendNint(nint t, nint s, double a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, double, nint>)_msgSend)(t, s, a);

    public static nint SendNint(nint t, nint s, double a, double b) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, double, double, nint>)_msgSend)(t, s, a, b);

    public static nint SendNint(nint t, nint s, nint a, nint b) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint>)_msgSend)(t, s, a, b);

    public static nint SendNint(nint t, nint s, nint a, nint b, nint c) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint>)_msgSend)(t, s, a, b, c);

    public static nint SendNint(nint t, nint s, CGRect a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, nint>)_msgSend)(t, s, a);

    public static nint SendInitWindow(nint t, nint s, CGRect contentRect, nuint styleMask, nuint backing, byte defer) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, nuint, nuint, byte, nint>)_msgSend)(t, s, contentRect, styleMask, backing, defer);

    public static nint SendInitTrackingArea(nint t, nint s, CGRect rect, nuint options, nint owner, nint userInfo) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, nuint, nint, nint, nint>)_msgSend)(t, s, rect, options, owner, userInfo);

    public static nuint SendNuint(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nuint>)_msgSend)(t, s);

    public static ushort SendUShort(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, ushort>)_msgSend)(t, s);

    public static byte SendBool(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, byte>)_msgSend)(t, s);

    public static byte SendBool(nint t, nint s, nint a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)_msgSend)(t, s, a);

    public static double SendDouble(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, double>)_msgSend)(t, s);

    public static CGPoint SendPoint(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGPoint>)_msgSend)(t, s);

    public static CGPoint SendPoint(nint t, nint s, CGPoint p, nint view) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGPoint, nint, CGPoint>)_msgSend)(t, s, p, view);

    public static CGSize SendSize(nint t, nint s) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGSize>)_msgSend)(t, s);

    public static nint SendColorRGBA(nint cls, nint s, double r, double g, double b, double a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, double, double, double, double, nint>)_msgSend)(cls, s, r, g, b, a);

    public static nint SendInitWithCGImage(nint t, nint s, nint cgImage, CGSize size) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, nint, CGSize, nint>)_msgSend)(t, s, cgImage, size);

    public static CGRect SendRect(nint t, nint s)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            CGRect r;
            ((delegate* unmanaged[Cdecl]<CGRect*, nint, nint, void>)_msgSendStret)(&r, t, s);
            return r;
        }
        return ((delegate* unmanaged[Cdecl]<nint, nint, CGRect>)_msgSend)(t, s);
    }

    public static CGRect SendRect(nint t, nint s, CGRect r)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            CGRect res;
            ((delegate* unmanaged[Cdecl]<CGRect*, nint, nint, CGRect, void>)_msgSendStret)(&res, t, s, r);
            return res;
        }
        return ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, CGRect>)_msgSend)(t, s, r);
    }

    public static CGRect SendRect(nint t, nint s, CGRect r, nint view)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            CGRect res;
            ((delegate* unmanaged[Cdecl]<CGRect*, nint, nint, CGRect, nint, void>)_msgSendStret)(&res, t, s, r, view);
            return res;
        }
        return ((delegate* unmanaged[Cdecl]<nint, nint, CGRect, nint, CGRect>)_msgSend)(t, s, r, view);
    }

    public static CGPoint SendPoint(nint t, nint s, CGPoint p) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, CGPoint, CGPoint>)_msgSend)(t, s, p);

    public static nint SendNint(nint t, nint s, int a) =>
        ((delegate* unmanaged[Cdecl]<nint, nint, int, nint>)_msgSend)(t, s, a);
}
