// Images that are not PNG through the desktop's gdk-pixbuf, the image loader
// of GTK and of most desktops. It is not part of X11, and a desktop may not
// have it, or may have no loader for an image: then the image comes back
// empty, and the app shows its placeholder. PNG does not come through it:
// Luno decodes that itself, as it is what Luno's own images are.

using System;
using System.Runtime.InteropServices;
using Luno.Platform;

namespace Luno.Linux;

/// <summary>Decodes images through libgdk_pixbuf-2.0, where it is installed.</summary>
internal static unsafe class GdkPixbuf
{
    private const string Library = "libgdk_pixbuf-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";

    private static int _state; // 0 not tried yet, 1 loaded, -1 not installed

    // The library's functions, found once it is loaded.
    private static delegate* unmanaged<nint> _newLoader;
    private static delegate* unmanaged<nint, byte*, nuint, void**, int> _write;
    private static delegate* unmanaged<nint, void**, int> _close;
    private static delegate* unmanaged<nint, nint> _getPixbuf;
    private static delegate* unmanaged<nint, int> _getWidth, _getHeight, _getChannels, _getRowstride, _getHasAlpha;
    private static delegate* unmanaged<nint, byte*> _getPixels;
    private static delegate* unmanaged<nint, void> _unref; // GLib's g_object_unref

    /// <summary>Loads the library and finds its functions, the first time an
    /// image is asked for: false where the desktop does not have it.</summary>
    private static bool Load()
    {
        if (_state != 0)
        {
            return _state == 1;
        }
        try
        {
            nint library = NativeLibrary.Load(Library);
            nint gobject = NativeLibrary.Load(GObject);
            _newLoader = (delegate* unmanaged<nint>)NativeLibrary.GetExport(library, "gdk_pixbuf_loader_new");
            _write = (delegate* unmanaged<nint, byte*, nuint, void**, int>)NativeLibrary.GetExport(library, "gdk_pixbuf_loader_write");
            _close = (delegate* unmanaged<nint, void**, int>)NativeLibrary.GetExport(library, "gdk_pixbuf_loader_close");
            _getPixbuf = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(library, "gdk_pixbuf_loader_get_pixbuf");
            _getWidth = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "gdk_pixbuf_get_width");
            _getHeight = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "gdk_pixbuf_get_height");
            _getChannels = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "gdk_pixbuf_get_n_channels");
            _getRowstride = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "gdk_pixbuf_get_rowstride");
            _getHasAlpha = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(library, "gdk_pixbuf_get_has_alpha");
            _getPixels = (delegate* unmanaged<nint, byte*>)NativeLibrary.GetExport(library, "gdk_pixbuf_get_pixels");
            _unref = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(gobject, "g_object_unref");
            _state = 1;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _state = -1;
        }
        return _state == 1;
    }

    /// <summary>Whether the bytes are a TIFF, classic or Big. Its loader asks
    /// libtiff's TIFFReadRGBAImage, which gives translucent pixels already
    /// premultiplied, whichever way the file holds them: every other loader
    /// gives them as the file does, their colors whole.</summary>
    private static bool IsTiff(ReadOnlySpan<byte> bytes)
    {
        return bytes.Length >= 4 && bytes[0..4] is [(byte)'I', (byte)'I', 42 or 43, 0] or [(byte)'M', (byte)'M', 0, 42 or 43];
    }

    /// <summary>Decodes an image gdk-pixbuf has a loader for into premultiplied
    /// RGBA8888 pixels, or gives an empty image for one it has not.</summary>
    internal static DecodedImage Decode(ReadOnlySpan<byte> bytes)
    {
        if (!Load() || bytes.IsEmpty || bytes.Length > int.MaxValue)
        {
            return default;
        }
        bool premultiplied = IsTiff(bytes);
        nint loader = _newLoader();
        if (loader == 0)
        {
            return default;
        }
        try
        {
            fixed (byte* data = bytes)
            {
                if (_write(loader, data, (nuint)bytes.Length, null) == 0 || _close(loader, null) == 0)
                {
                    return default;
                }
            }
            nint pixbuf = _getPixbuf(loader);
            if (pixbuf == 0)
            {
                return default;
            }
            int width = _getWidth(pixbuf), height = _getHeight(pixbuf);
            if (width <= 0 || height <= 0 || (long)width * height * 4 > int.MaxValue)
            {
                return default;
            }
            int channels = _getChannels(pixbuf), stride = _getRowstride(pixbuf);
            bool alpha = _getHasAlpha(pixbuf) != 0;
            byte* pixels = _getPixels(pixbuf);
            var rgba = new byte[width * height * 4];
            fixed (byte* target = rgba)
            {
                for (int y = 0; y < height; y++)
                {
                    byte* source = pixels + (long)y * stride;
                    byte* row = target + (long)y * width * 4;
                    for (int x = 0; x < width; x++, source += channels, row += 4)
                    {
                        byte a = alpha ? source[3] : (byte)255;
                        // The pixels are premultiplied: a color is as much of itself as its alpha leaves.
                        if (premultiplied)
                        {
                            row[0] = source[0];
                            row[1] = source[1];
                            row[2] = source[2];
                        }
                        else
                        {
                            row[0] = (byte)((source[0] * a + 127) / 255);
                            row[1] = (byte)((source[1] * a + 127) / 255);
                            row[2] = (byte)((source[2] * a + 127) / 255);
                        }
                        row[3] = a;
                    }
                }
            }
            return new DecodedImage(width, height, rgba);
        }
        finally
        {
            _unref(loader);
        }
    }
}
