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
    internal static partial XImage* XShmCreateImage(nint display, nint visual, uint depth, int format, void* data, XShmSegmentInfo* info, uint width, uint height);

    [LibraryImport("libXext.so.6")]
    internal static partial int XShmAttach(nint display, XShmSegmentInfo* info);

    [LibraryImport("libXext.so.6")]
    internal static partial int XShmDetach(nint display, XShmSegmentInfo* info);

    [LibraryImport("libXext.so.6")]
    internal static partial int XShmPutImage(nint display, nint drawable, nint gc, XImage* image, int srcX, int srcY, int destX, int destY, uint width, uint height, int sendEvent);

    private static readonly bool Loaded = NativeProbe.HasExports("libXext.so.6",
        nameof(XShmQueryExtension), nameof(XShmCreateImage), nameof(XShmAttach), nameof(XShmDetach),
        nameof(XShmPutImage));

    // Extension support belongs to the server, not the process.
    internal static bool Available(nint display) =>
        display != 0 && Loaded && XShmQueryExtension(display) != 0;
}
