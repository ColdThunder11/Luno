// MIT-SHM (libXext): images whose pixels the server reads in shared memory,
// which puts a frame on a window without copying it through the connection.
// Without the extension the backend draws its frames with XPutImage.

using System;
using System.Runtime.InteropServices;

namespace Luno.Linux.Interop;

/// <summary>The System V shared memory segment an image's pixels are in.</summary>
[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct XShmSegmentInfo
{
    /// <summary>The segment as the server knows it: XShmAttach fills it.</summary>
    [FieldOffset(0)] public nint Segment;

    /// <summary>The segment's System V id.</summary>
    [FieldOffset(8)] public int Id;

    /// <summary>The segment, mapped in this process.</summary>
    [FieldOffset(16)] public nint Address;

    [FieldOffset(24)] public int ReadOnly;
}

internal static unsafe partial class XShm
{
    [LibraryImport("libXext.so.6")]
    private static partial int XShmQueryExtension(nint display);

    [LibraryImport("libXext.so.6")]
    internal static partial int XShmQueryVersion(nint display, int* major, int* minor);

    [LibraryImport("libXext.so.6")]
    internal static partial XImage* XShmCreateImage(nint display, nint visual, uint depth, int format, void* data, XShmSegmentInfo* info, uint width, uint height);

    [LibraryImport("libXext.so.6")]
    internal static partial int XShmAttach(nint display, XShmSegmentInfo* info);

    [LibraryImport("libXext.so.6")]
    internal static partial int XShmDetach(nint display, XShmSegmentInfo* info);

    [LibraryImport("libXext.so.6")]
    internal static partial int XShmPutImage(nint display, nint drawable, nint gc, XImage* image, int srcX, int srcY, int destX, int destY, uint width, uint height, int sendEvent);

    private static int _state; // 0 unknown, 1 there, -1 not loaded

    /// <summary>Whether the server has the extension and the library loads:
    /// asked once, as loading is what fails where the library is missing.</summary>
    internal static bool Available(nint display)
    {
        if (_state == 0)
        {
            try
            {
                _state = XShmQueryExtension(display) != 0 ? 1 : -1;
            }
            catch (DllNotFoundException)
            {
                _state = -1;
            }
        }
        return _state == 1;
    }
}
