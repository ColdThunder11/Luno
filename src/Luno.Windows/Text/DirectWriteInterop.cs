// Hand-written DirectWrite COM interop (zero third-party libraries, NativeAOT compatible).

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.Core;

namespace Luno.Windows.Text;

internal static unsafe partial class DwNative
{
    static DwNative() => SystemDlls.Pin(typeof(DwNative).Assembly);

    [LibraryImport("dwrite.dll")]
    internal static partial int DWriteCreateFactory(int factoryType, Guid* iid, nint* factory);

    [LibraryImport("user32.dll")]
    internal static partial int SystemParametersInfoW(uint uiAction, uint uiParam, void* pvParam, uint fWinIni);

    [LibraryImport("kernel32.dll")]
    internal static partial int GetUserDefaultLocaleName(char* lpLocaleName, int cchLocaleName);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void* Vtbl(nint obj, int slot) => (*(void***)obj)[slot];

    internal static uint AddRef(nint obj) =>
        obj == 0 ? 0 : ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(obj, 1))(obj);

    internal static uint Release(nint obj) =>
        obj == 0 ? 0 : ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(obj, 2))(obj);

    internal static nint QueryInterface(nint obj, in Guid iid)
    {
        if (obj == 0) return 0;
        Guid g = iid;
        nint result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Vtbl(obj, 0))(obj, &g, &result);
        return hr >= 0 ? result : 0;
    }

    internal static ulong TextRange(int start, int length) => (uint)start | ((ulong)(uint)length << 32);
}

internal static class DwGuids
{
    public static readonly Guid IUnknown = new("00000000-0000-0000-c000-000000000046");
    public static readonly Guid IDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
    public static readonly Guid IDWriteFactory2 = new("0439fc60-ca44-4994-8dee-3a9af7b732ec");
    public static readonly Guid IDWriteFactory3 = new("9a1b41c3-d3bb-466a-87fc-fe67556a3b65");
    public static readonly Guid IDWriteFontFace2 = new("d8b768ff-64bc-4e66-982b-ec8e87f693f7");
    public static readonly Guid IDWriteRenderingParams1 = new("94413cf4-a6fc-4248-8b50-6674348fcad3");
    public static readonly Guid IDWritePixelSnapping = new("eaf3a2da-ecf4-4d24-b644-b34f6842024b");
    public static readonly Guid IDWriteTextRenderer = new("ef8a8135-5cc6-45fe-8825-c5a0724eb819");
}

internal static class DwConst
{
    public const int FactoryTypeShared = 0;
    public const int ENoInterface = unchecked((int)0x80004002);

    public const uint FontStyleNormal = 0;
    public const uint FontStyleItalic = 2;
    public const uint FontStretchNormal = 5;

    public const uint WordWrappingWrap = 0;
    public const uint WordWrappingNoWrap = 1;
    public const uint WordWrappingEmergencyBreak = 2;
    public const uint ReadingDirectionLtr = 0;
    public const uint ReadingDirectionRtl = 1;

    public const uint RenderingModeAliased = 1;
    public const uint RenderingModeNaturalSymmetric = 5;
    public const uint MeasuringModeNatural = 0;
    public const uint GridFitModeDefault = 0;
    public const uint AntialiasModeClearType = 0;
    public const uint AntialiasModeGrayscale = 1;
    public const uint TextureAliased1x1 = 0;
    public const uint TextureClearType3x1 = 1;
    public const uint PixelGeometryFlat = 0;
    public const uint PixelGeometryBgr = 2;

    public const uint SpiGetFontSmoothing = 0x004A;
    public const uint SpiGetFontSmoothingType = 0x200A;
    public const uint FeFontSmoothingClearType = 2;
    public const ushort PaletteIndexForeground = 0xFFFF;
    public const float MaxLayoutHeight = 1 << 24;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DwGlyphOffset
{
    public float AdvanceOffset;
    public float AscenderOffset;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DwGlyphRun
{
    public nint FontFace;
    public float FontEmSize;
    public uint GlyphCount;
    public ushort* GlyphIndices;
    public float* GlyphAdvances;
    public DwGlyphOffset* GlyphOffsets;
    public int IsSideways;
    public uint BidiLevel;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DwGlyphRunDescription
{
    public char* LocaleName;
    public char* Text;
    public uint TextLength;
    public ushort* ClusterMap;
    public uint TextPosition;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DwColorGlyphRun
{
    public DwGlyphRun GlyphRun;
    public nint GlyphRunDescription;
    public float BaselineOriginX;
    public float BaselineOriginY;
    public float R, G, B, A;
    public ushort PaletteIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DwLineMetrics
{
    public uint Length;
    public uint TrailingWhitespaceLength;
    public uint NewlineLength;
    public float Height;
    public float Baseline;
    public int IsTrimmed;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DwFontMetrics
{
    public ushort DesignUnitsPerEm;
    public ushort Ascent;
    public ushort Descent;
    public short LineGap;
    public ushort CapHeight;
    public ushort XHeight;
    public short UnderlinePosition;
    public ushort UnderlineThickness;
    public short StrikethroughPosition;
    public ushort StrikethroughThickness;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DwRect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}
