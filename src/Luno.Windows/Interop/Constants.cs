// The messages, styles and structures of Win32 that the backend uses.

using System;
using System.Runtime.InteropServices;

namespace Luno.Windows.Interop;

/// <summary>Window messages.</summary>
internal static class Msg
{
    public const uint Null = 0x0000;
    public const uint Destroy = 0x0002;
    public const uint Move = 0x0003;
    public const uint Size = 0x0005;
    public const uint Activate = 0x0006;
    public const uint SetFocus = 0x0007;
    public const uint KillFocus = 0x0008;
    public const uint Close = 0x0010;
    public const uint QueryEndSession = 0x0011;
    public const uint Quit = 0x0012;
    public const uint EraseBkgnd = 0x0014;
    public const uint EndSession = 0x0016;
    public const uint ShowWindow = 0x0018;
    public const uint SettingChange = 0x001A;
    public const uint GetMinMaxInfo = 0x0024;
    public const uint Paint = 0x000F;
    public const uint SetCursor = 0x0020;
    public const uint WindowPosChanging = 0x0046;
    public const uint SetIcon = 0x0080;
    public const uint NCCalcSize = 0x0083;
    public const uint NcHitTest = 0x0084;
    public const uint NcLButtonDown = 0x00A1;
    public const uint DisplayChange = 0x007E;
    public const uint DropFiles = 0x0233;
    public const uint KeyDown = 0x0100;
    public const uint KeyUp = 0x0101;
    public const uint Char = 0x0102;
    public const uint SysKeyDown = 0x0104;
    public const uint SysKeyUp = 0x0105;
    public const uint ImeStartComposition = 0x010D;
    public const uint ImeEndComposition = 0x010E;
    public const uint ImeComposition = 0x010F;
    public const uint Timer = 0x0113;
    public const uint MouseMove = 0x0200;
    public const uint LButtonDown = 0x0201;
    public const uint LButtonUp = 0x0202;
    public const uint LButtonDblClk = 0x0203;
    public const uint RButtonDown = 0x0204;
    public const uint RButtonUp = 0x0205;
    public const uint ContextMenu = 0x007B;
    public const uint MButtonDown = 0x0207;
    public const uint MButtonUp = 0x0208;
    public const uint MouseWheel = 0x020A;
    public const uint MouseHWheel = 0x020E;
    public const uint CaptureChanged = 0x0215;
    public const uint ImeSetContext = 0x0281;
    public const uint ImeNotify = 0x0282;
    public const uint ImeChar = 0x0286;
    public const uint ImeRequest = 0x0288;
    public const uint MouseLeave = 0x02A3;
    public const uint DpiChanged = 0x02E0;

    /// <summary>WM_APP: the app's own messages start here.</summary>
    public const uint App = 0x8000;
    public const uint AppDispatch = App + 1;
    public const uint AppWake = App + 2;
    public const uint AppReady = App + 4;
    public const uint AppRun = App + 10;
    public const uint AppTray = App + 20;
    public const uint AppNotify = App + 21;
    public const uint AppVSync = App + 22;
}

/// <summary>WM_NCHITTEST return values.</summary>
internal static class Ht
{
    public const nint Transparent = -1;
    public const nint Client = 1;
    public const nint Caption = 2;
    public const nint Left = 10;
    public const nint Right = 11;
    public const nint Top = 12;
    public const nint TopLeft = 13;
    public const nint TopRight = 14;
    public const nint Bottom = 15;
    public const nint BottomLeft = 16;
    public const nint BottomRight = 17;
}

internal static class Ofn
{
    public const uint OverwritePrompt = 0x00000002;
    public const uint NoChangeDir = 0x00000008;
    public const uint PathMustExist = 0x00000800;
    public const uint FileMustExist = 0x00001000;
    public const uint Explorer = 0x00080000;
}

internal static class Nim
{
    public const uint Add = 0x00000000;
    public const uint Modify = 0x00000001;
    public const uint Delete = 0x00000002;
}

internal static class Nif
{
    public const uint Message = 0x00000001;
    public const uint Icon = 0x00000002;
    public const uint Tip = 0x00000004;
    public const uint Info = 0x00000010;
    public const uint ShowTip = 0x00000080;
}

internal static class Niif
{
    public const uint None = 0x00000000;
    public const uint Info = 0x00000001;
    public const uint Warning = 0x00000002;
    public const uint Error = 0x00000003;
    public const uint NoSound = 0x00000010;
}

internal static class Nin
{
    public const uint BalloonTimeout = 0x0404;   // WM_USER + 4
    public const uint BalloonUserClick = 0x0405; // WM_USER + 5
}

internal static class Flashw
{
    public const uint Stop = 0x00000000;
    public const uint Caption = 0x00000001;
    public const uint Tray = 0x00000002;
    public const uint All = Caption | Tray;
    public const uint Timer = 0x00000004;
    public const uint TimerNoFg = 0x0000000C;
}

internal static class Mf
{
    public const uint String = 0x00000000;
    public const uint Grayed = 0x00000001;
    public const uint Checked = 0x00000008;
    public const uint Separator = 0x00000800;
}

internal static class Tpm
{
    public const uint RightButton = 0x0002;
    public const uint Nonotify = 0x0080;
    public const uint ReturnCmd = 0x0100;
}

internal static class Tbpf
{
    public const uint NoProgress = 0x0;
    public const uint Indeterminate = 0x1;
    public const uint Normal = 0x2;
    public const uint Error = 0x4;
    public const uint Paused = 0x8;
}

/// <summary>Window styles.</summary>
internal static class Style
{
    public const uint Overlapped = 0x00000000;
    public const uint Popup = 0x80000000;
    public const uint Child = 0x40000000;
    public const uint Visible = 0x10000000;
    public const uint Maximize = 0x01000000;
    public const uint ClipSiblings = 0x04000000;
    public const uint ClipChildren = 0x02000000;
    public const uint Caption = 0x00C00000;
    public const uint SysMenu = 0x00080000;
    public const uint ThickFrame = 0x00040000;
    public const uint MinimizeBox = 0x00020000;
    public const uint MaximizeBox = 0x00010000;
    public const uint OverlappedWindow = Overlapped | Caption | SysMenu | ThickFrame | MinimizeBox | MaximizeBox;

    public const uint ExTopmost = 0x00000008;
    public const uint ExToolWindow = 0x00000080;
    public const uint ExAppWindow = 0x00040000;
    public const uint ExNoActivate = 0x08000000;

    public const int Index = -16;       // GWL_STYLE
    public const int ExIndex = -20;     // GWL_EXSTYLE
}

/// <summary>ShowWindow's commands.</summary>
internal static class ShowCmd
{
    public const int Hide = 0;
    public const int Shownormal = 1;
    public const int ShowMinimized = 2;
    public const int ShowMaximized = 3;
    public const int ShowNoActivate = 4;
    public const int Show = 5;
    public const int Minimize = 6;
    public const int Restore = 9;
}

/// <summary>SetWindowPos's flags.</summary>
internal static class Swp
{
    public const uint NoSize = 0x0001;
    public const uint NoMove = 0x0002;
    public const uint NoZOrder = 0x0004;
    public const uint NoActivate = 0x0010;
    public const uint FrameChanged = 0x0020;
    public const uint ShowWindow = 0x0040;
    public const uint HideWindow = 0x0080;
}

/// <summary>The windows ordered before all others: HWND_TOPMOST and the like.</summary>
internal static class HwndOrder
{
    public static readonly nint Topmost = -1;
    public static readonly nint NoTopmost = -2;
}

internal static class MonitorDefault
{
    public const uint ToNull = 0;
    public const uint ToPrimary = 1;
    public const uint ToNearest = 2;
}

internal static class Dwm
{
    public const int AttributeCloak = 13;
    public const int AttributeUseImmersiveDarkMode = 20;
    public const int AttributeWindowCornerPreference = 33;
    public const int CornerRound = 2;
}

/// <summary>Miscellaneous Win32 values.</summary>
/// <summary>The low word of WM_ACTIVATE's wParam.</summary>
internal static class Activation
{
    public const int Inactive = 0;
    public const int ClickActive = 2;
}

/// <summary>The kind of a WM_SIZE: the state the window is in.</summary>
internal static class WindowState
{
    public const int Restored = 0;
    public const int Minimized = 1;
    public const int Maximized = 2;
}

/// <summary>RedrawWindow's flags.</summary>
internal static class Redraw
{
    public const uint Invalidate = 0x0001;
    public const uint UpdateNow = 0x0100;
}

/// <summary>Shared resources Windows hands out by identifier.</summary>
internal static class Resource
{
    public const int IconApplication = 32512;
    public const int CursorArrow = 32512;
    public const int CursorIBeam = 32513;
    public const int CursorWait = 32514;
    public const int CursorCross = 32515;
    public const int CursorSizeNwse = 32642;
    public const int CursorSizeNesw = 32643;
    public const int CursorSizeWe = 32644;
    public const int CursorSizeNs = 32645;
    public const int CursorSizeAll = 32646;
    public const int CursorNo = 32648;
    public const int CursorHand = 32649;
    public const int CursorAppStarting = 32650;
    public const int CursorHelp = 32651;
}

internal static class ImeConst
{
    public const uint GcsCompStr = 0x0008;
    public const uint GcsCursorPos = 0x0080;
    public const uint GcsResultStr = 0x0800;
    public const nuint IscShowUiCompositionWindow = 0x80000000;
    public const uint CfsPoint = 0x0002;
    public const uint CfsExclude = 0x0080;
    public const uint IaceDefault = 0x0010;
    public const uint NiCompositionStr = 0x0015;
    public const uint CpsComplete = 0x0001;
    public const uint CpsCancel = 0x0004;
    public const nuint ImnCloseCandidate = 0x0004;
    public const nuint ImnOpenCandidate = 0x0005;
    public const nuint ImrQueryCharPosition = 0x0006;
    public const uint CfUnicodeText = 13;
    public const uint GmemMoveable = 0x0002;
    public const int HtClient = 1;
}

[StructLayout(LayoutKind.Sequential)]
internal struct COMPOSITIONFORM
{
    public uint Style;
    public POINT CurrentPos;
    public RECT Area;
}

[StructLayout(LayoutKind.Sequential)]
internal struct CANDIDATEFORM
{
    public uint Index;
    public uint Style;
    public POINT CurrentPos;
    public RECT Area;
}

[StructLayout(LayoutKind.Sequential)]
internal struct IMECHARPOSITION
{
    public uint Size;
    public uint CharPos;
    public POINT Point;
    public uint LineHeight;
    public RECT Document;
}

internal static class Tme
{
    public const uint Leave = 0x00000002;
}

internal static class Vk
{
    public const int Shift = 0x10;
    public const int Control = 0x11;
    public const int Menu = 0x12;
    public const int LWin = 0x5B;
    public const int RWin = 0x5C;
}

[StructLayout(LayoutKind.Sequential)]
internal struct TRACKMOUSEEVENT
{
    public uint Size;
    public uint Flags;
    public nint HwndTrack;
    public uint HoverTime;
}

/// <summary>OLE's values.</summary>
internal static class Ole
{
    public const uint CoinitApartmentThreaded = 0x2;
}

/// <summary>MONITOR_DPI_TYPE.</summary>
internal static class MonitorDpi
{
    public const int Effective = 0;
}

/// <summary>DPI_AWARENESS_CONTEXT handles.</summary>
internal static class DpiAwareness
{
    public static readonly nint PerMonitorV2 = -4;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
    public int Left, Top, Right, Bottom;

    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;

    public RECT(int left, int top, int right, int bottom)
    {
        Left = left;
        Top = top;
        Right = right;
        Bottom = bottom;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct POINT
{
    public int X, Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE
{
    public int Width, Height;
}

/// <summary>MSG, 48 bytes on x64.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
    public nint Hwnd;
    public uint Message;
    public nuint WParam;
    public nint LParam;
    public uint Time;
    public POINT Point;
    public uint Private;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WNDCLASSEXW
{
    public uint Size;
    public uint Style;
    public delegate* unmanaged<nint, uint, nuint, nint, nint> WndProc;
    public int ClassExtra;
    public int WindowExtra;
    public nint Instance;
    public nint Icon;
    public nint Cursor;
    public nint Background;
    public char* MenuName;
    public char* ClassName;
    public nint IconSmall;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PAINTSTRUCT
{
    public nint DC;
    public int Erase;
    public RECT Paint;
    public int Restore;
    public int IncUpdate;
    private fixed byte Reserved[32];
}

[StructLayout(LayoutKind.Sequential)]
internal struct MARGINS
{
    public int Left, Right, Top, Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MINMAXINFO
{
    public POINT Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WINDOWPOS
{
    public nint Hwnd;
    public nint InsertAfter;
    public int X, Y, Width, Height;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MONITORINFO
{
    public uint Size;
    public RECT Monitor;
    public RECT Work;
    public uint Flags;
}

/// <summary>BITMAPINFOHEADER alone: a 32-bit DIB with no color table.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFOHEADER
{
    public uint Size;
    public int Width;
    public int Height;
    public ushort Planes;
    public ushort BitCount;
    public uint Compression;
    public uint SizeImage;
    public int XPelsPerMeter;
    public int YPelsPerMeter;
    public uint ColorsUsed;
    public uint ColorsImportant;
}

/// <summary>MONITORINFOEXW: MONITORINFO, then the device's name; 104 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MONITORINFOEXW
{
    public uint Size;
    public RECT Monitor;
    public RECT Work;
    public uint Flags;
    public fixed ushort Device[32];
}

/// <summary>DEVMODEW, of a display: 220 bytes. Its unions are laid out for a
/// display, which is the larger of each.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DEVMODEW
{
    private fixed ushort DeviceName[32];
    public ushort SpecVersion, DriverVersion, Size, DriverExtra;
    public uint Fields;
    public int PositionX, PositionY;
    public uint Orientation, FixedOutput;
    public short Color, Duplex, YResolution, TTOption, Collate;
    private fixed ushort FormName[32];
    public ushort LogPixels;
    public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
    public uint ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2;
    public uint PanningWidth, PanningHeight;
}

/// <summary>OPENFILENAMEW (152 bytes on x64).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct OPENFILENAMEW
{
    public uint StructSize;
    public nint HwndOwner;
    public nint HInstance;
    public char* Filter;
    public char* CustomFilter;
    public uint MaxCustFilter;
    public uint FilterIndex;
    public char* File;
    public uint MaxFile;
    public char* FileTitle;
    public uint MaxFileTitle;
    public char* InitialDir;
    public char* Title;
    public uint Flags;
    public ushort FileOffset;
    public ushort FileExtension;
    public char* DefExt;
    public nint CustData;
    public nint Hook;
    public char* TemplateName;
    public void* ReservedPtr;
    public uint ReservedDword;
    public uint FlagsEx;
}

/// <summary>NOTIFYICONDATAW (976 bytes on x64).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NOTIFYICONDATAW
{
    public uint Size;
    public nint Hwnd;
    public uint Id;
    public uint Flags;
    public uint CallbackMessage;
    public nint Icon;
    public fixed char Tip[128];
    public uint State;
    public uint StateMask;
    public fixed char Info[256];
    public uint TimeoutOrVersion;
    public fixed char InfoTitle[64];
    public uint InfoFlags;
    public Guid GuidItem;
    public nint BalloonIcon;
}

/// <summary>ICONINFO (32 bytes on x64).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ICONINFO
{
    public int IsIcon;
    public uint XHotspot;
    public uint YHotspot;
    public nint MaskBitmap;
    public nint ColorBitmap;
}

/// <summary>FLASHWINFO (32 bytes on x64).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FLASHWINFO
{
    public uint Size;
    public nint Hwnd;
    public uint Flags;
    public uint Count;
    public uint Timeout;
}
