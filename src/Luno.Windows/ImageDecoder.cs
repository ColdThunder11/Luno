// Zero-dependency native Windows image decoder via Windows Imaging Component (WIC COM).
// Decodes PNG, JPEG, BMP, GIF, TIFF, ICO, WebP, and HEIF (system codecs) into premultiplied RGBA8888.
// Works on both STA UI threads and MTA background threads (e.g. async network image loading).

using System;
using System.IO;
using System.Runtime.InteropServices;
using Luno.Platform;
using Luno.Windows.Interop;

namespace Luno.Windows;

internal sealed unsafe class Win32ImageDecoder : IImageDecoder
{
    private static readonly Guid ClsidWicImagingFactory = new("CACAF262-9370-4615-A13B-9F5539DA4C0A");
    private static readonly Guid IidIWicImagingFactory = new("EC5EC8A9-C395-4314-9C77-54D7A935FF70");
    // Universal across all Windows versions (Vista+); we swizzle PBGRA -> PRGBA in place.
    private static readonly Guid PixelFormat32bppPBGRA = new("6FDDC324-4E03-4BFE-B185-3D77768DC910");

    private const uint ClsctxInprocServer = 1;
    private const uint GenericRead = 0x80000000;
    private const uint WicDecodeMetadataCacheOnLoad = 0x00000001;
    private const uint WicBitmapDitherTypeNone = 0;
    private const uint WicBitmapPaletteTypeCustom = 0;
    private const int CoENotInitialized = unchecked((int)0x800401F0);
    private const uint CoInitMultithreaded = 0x0;

    public DecodedImage DecodeFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("Image file not found.", path);
        }

        nint factory = CreateFactory();
        try
        {
            nint decoder = 0;
            fixed (char* pPath = path)
            {
                // IWICImagingFactory::CreateDecoderFromFilename (slot 3)
                int hr = ((delegate* unmanaged[Stdcall]<nint, char*, Guid*, uint, uint, nint*, int>)Vtbl(factory, 3))(
                    factory, pPath, null, GenericRead, WicDecodeMetadataCacheOnLoad, &decoder);
                if (hr < 0 || decoder == 0)
                {
                    throw new InvalidDataException($"WIC failed to decode '{path}' (HRESULT 0x{hr:X8}).");
                }
            }
            try
            {
                return DecodeFirstFrame(factory, decoder);
            }
            finally
            {
                Release(decoder);
            }
        }
        finally
        {
            Release(factory);
        }
    }

    public DecodedImage Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            throw new InvalidDataException("Image data is empty.");
        }

        nint factory = CreateFactory();
        try
        {
            // IWICImagingFactory::CreateStream (slot 14)
            nint stream = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(factory, 14))(factory, &stream);
            if (hr < 0 || stream == 0)
            {
                throw new InvalidOperationException($"WIC CreateStream failed (HRESULT 0x{hr:X8}).");
            }
            try
            {
                fixed (byte* ptr = bytes)
                {
                    // IWICStream::InitializeFromMemory (slot 16)
                    hr = ((delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)Vtbl(stream, 16))(stream, ptr, (uint)bytes.Length);
                    if (hr < 0)
                    {
                        throw new InvalidDataException($"WIC InitializeFromMemory failed (HRESULT 0x{hr:X8}).");
                    }

                    // IWICImagingFactory::CreateDecoderFromStream (slot 4)
                    nint decoder = 0;
                    hr = ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, uint, nint*, int>)Vtbl(factory, 4))(
                        factory, stream, null, WicDecodeMetadataCacheOnLoad, &decoder);
                    if (hr < 0 || decoder == 0)
                    {
                        throw new InvalidDataException($"WIC failed to decode image stream (HRESULT 0x{hr:X8}).");
                    }
                    try
                    {
                        return DecodeFirstFrame(factory, decoder);
                    }
                    finally
                    {
                        Release(decoder);
                    }
                }
            }
            finally
            {
                Release(stream);
            }
        }
        finally
        {
            Release(factory);
        }
    }

    private static DecodedImage DecodeFirstFrame(nint factory, nint decoder)
    {
        // IWICBitmapDecoder::GetFrame (slot 13)
        nint frame = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Vtbl(decoder, 13))(decoder, 0, &frame);
        if (hr < 0 || frame == 0)
        {
            throw new InvalidDataException($"WIC GetFrame(0) failed (HRESULT 0x{hr:X8}).");
        }

        try
        {
            // IWICBitmapSource::GetSize (slot 3)
            uint w = 0, h = 0;
            hr = ((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Vtbl(frame, 3))(frame, &w, &h);
            if (hr < 0 || w == 0 || h == 0 || w > 32768 || h > 32768)
            {
                throw new InvalidDataException($"WIC invalid image dimensions {w}x{h} (HRESULT 0x{hr:X8}).");
            }

            // IWICImagingFactory::CreateFormatConverter (slot 10)
            nint converter = 0;
            hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(factory, 10))(factory, &converter);
            if (hr < 0 || converter == 0)
            {
                throw new InvalidOperationException($"WIC CreateFormatConverter failed (HRESULT 0x{hr:X8}).");
            }

            try
            {
                Guid dstFmt = PixelFormat32bppPBGRA;
                // IWICFormatConverter::Initialize (slot 8)
                hr = ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, uint, nint, double, uint, int>)Vtbl(converter, 8))(
                    converter, frame, &dstFmt, WicBitmapDitherTypeNone, 0, 0.0, WicBitmapPaletteTypeCustom);
                if (hr < 0)
                {
                    throw new InvalidDataException($"WIC format conversion to 32bppPBGRA failed (HRESULT 0x{hr:X8}).");
                }

                uint stride = checked(w * 4u);
                uint totalBytes = checked(stride * h);
                byte[] pixels = new byte[totalBytes];

                fixed (byte* dst = pixels)
                {
                    // IWICBitmapSource::CopyPixels (slot 7)
                    hr = ((delegate* unmanaged[Stdcall]<nint, void*, uint, uint, byte*, int>)Vtbl(converter, 7))(
                        converter, null, stride, totalBytes, dst);
                    if (hr < 0)
                    {
                        throw new InvalidDataException($"WIC CopyPixels failed (HRESULT 0x{hr:X8}).");
                    }

                    // Swizzle premultiplied BGRA -> premultiplied RGBA in place.
                    int len = pixels.Length;
                    for (int i = 0; i < len; i += 4)
                    {
                        (dst[i], dst[i + 2]) = (dst[i + 2], dst[i]);
                    }
                }

                return new DecodedImage((int)w, (int)h, pixels);
            }
            finally
            {
                Release(converter);
            }
        }
        finally
        {
            Release(frame);
        }
    }

    private static nint CreateFactory()
    {
        Guid clsid = ClsidWicImagingFactory;
        Guid iid = IidIWicImagingFactory;
        nint factory = 0;
        int hr = Win32.CoCreateInstance(&clsid, 0, ClsctxInprocServer, &iid, &factory);
        if (hr == CoENotInitialized)
        {
            Win32.CoInitializeEx(null, CoInitMultithreaded);
            hr = Win32.CoCreateInstance(&clsid, 0, ClsctxInprocServer, &iid, &factory);
        }
        if (hr < 0 || factory == 0)
        {
            throw new InvalidOperationException($"Failed to create WICImagingFactory (HRESULT 0x{hr:X8}).");
        }
        return factory;
    }

    private static void* Vtbl(nint comObj, int slot) => (*(void***)comObj)[slot];

    private static void Release(nint comObj)
    {
        if (comObj != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(comObj, 2))(comObj);
        }
    }
}
