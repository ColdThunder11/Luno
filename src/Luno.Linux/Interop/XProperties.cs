// Reading and writing window properties: how the window manager protocols
// carry a window's state and hints, how selections exchange data, and how
// Luno puts its icon on its windows.

using System;
using System.Buffers.Binary;
using Luno.Linux.Interop;

namespace Luno.Linux;

internal static unsafe class XProperties
{
    /// <summary>How much of a property is read at most: 32-bit words, or bytes
    /// of an 8-bit property such as a large selection.</summary>
    private const long Limit = 1 << 22;

    /// <summary>A property's bytes, whatever its format. Empty when the window
    /// does not have the property.</summary>
    internal static byte[] Bytes(nint display, nint window, nint property, nint type = 0)
        => Read(display, window, property, type, out _);

    /// <summary>A property's type and bytes, whatever its format. Empty, with
    /// type none, when the window does not have the property.</summary>
    internal static byte[] Read(nint display, nint window, nint property, out nint actualType)
        => Read(display, window, property, 0, out actualType);

    /// <summary>A property's type and bytes, whatever its format. Empty, with
    /// type none, when the window does not have the property.</summary>
    internal static byte[] Read(nint display, nint window, nint property, nint type, out nint actualType)
    {
        if (Xlib.XGetWindowProperty(display, window, property, 0, Limit, 0, type, out actualType, out int format, out nuint items, out _, out nint value) != 0
            || value == 0)
        {
            actualType = 0;
            return [];
        }
        try
        {
            // A 32-bit property gives its words one C long each: they go back to 4 bytes.
            if (format == 32)
            {
                long* words = (long*)value;
                var packed = new byte[items * 4];
                for (nuint i = 0; i < items; i++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(packed.AsSpan((int)i * 4, 4), (int)words[i]);
                }
                return packed;
            }
            var data = new byte[items * (nuint)(format / 8)];
            new ReadOnlySpan<byte>((void*)value, data.Length).CopyTo(data);
            return data;
        }
        finally
        {
            _ = Xlib.XFree((void*)value);
        }
    }

    /// <summary>A property's values, as 32-bit words. Empty when the window
    /// does not have the property.</summary>
    internal static long[] Words(nint display, nint window, nint property)
    {
        if (Xlib.XGetWindowProperty(display, window, property, 0, Limit, 0, 0, out _, out int format, out nuint items, out _, out nint value) != 0
            || value == 0)
        {
            return [];
        }
        try
        {
            if (format != 32)
            {
                return [];
            }
            return new Span<long>((long*)value, (int)items).ToArray();
        }
        finally
        {
            _ = Xlib.XFree((void*)value);
        }
    }

    /// <summary>Sets a property from its values, as 32-bit words.</summary>
    internal static void Set(nint display, nint window, nint property, nint type, ReadOnlySpan<long> words)
    {
        fixed (long* p = words)
        {
            _ = Xlib.XChangeProperty(display, window, property, type, 32, PropMode.Replace, (byte*)p, words.Length);
        }
    }

    /// <summary>Sets a property from bytes, an 8-bit property: a string as
    /// UTF-8, or a selection.s text. Apart from <see cref="Set"/>, whose words
    /// are 32-bit: a collection of small constants would go to either, and
    /// wrongly to the bytes.</summary>
    internal static void SetBytes(nint display, nint window, nint property, nint type, ReadOnlySpan<byte> bytes)
    {
        fixed (byte* p = bytes)
        {
            _ = Xlib.XChangeProperty(display, window, property, type, 8, PropMode.Replace, p, bytes.Length);
        }
    }
}
