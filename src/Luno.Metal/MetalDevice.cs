// Shared native Metal device, command queue, compiled shader library, and render pipeline cache.

using System;
using System.Collections.Generic;
using Luno.Metal.Interop;

namespace Luno.Metal;

internal enum MetalBlendMode : byte
{
    Over = 0,
    Hole = 1,
    Dual = 2,
    Replace = 3,
}

public sealed class MetalException(string message) : Exception(message);

/// <summary>Wraps MTLDevice, MTLCommandQueue, compiled shader.metal library, and cached pipeline states.</summary>
public sealed unsafe class MetalDevice : IDisposable
{
    /// <summary>Checks for a default Metal device without compiling shaders.</summary>
    public static bool IsAvailable()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        try
        {
            MetalObjC.EnsureLoaded();
            nint pool = MetalObjC.PushPool();
            try
            {
                nint device = MetalObjC.CreateSystemDefaultDevice();
                if (device == 0) return false;
                MetalObjC.Release(device);
                return true;
            }
            finally
            {
                MetalObjC.PopPool(pool);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private readonly Dictionary<(nuint Format, MetalBlendMode Mode, string Frag), nint> _pipelines = [];
    private bool _disposed;

    internal nint Device { get; }
    internal nint Queue { get; }
    internal nint Library { get; }
    internal nint LinearSampler { get; }
    internal nint DummyR8 { get; }
    internal nint DummyRgba8 { get; }
    internal nint DummyRgba32F { get; }

    public string DeviceName { get; }

    private MetalDevice(nint device, nint queue, nint library, string name)
    {
        Device = device;
        Queue = queue;
        Library = library;
        DeviceName = name;

        LinearSampler = CreateLinearSampler(device);
        DummyR8 = CreateDummyTexture(device, MtlConst.PixelFormatR8Unorm, 1);
        DummyRgba8 = CreateDummyTexture(device, MtlConst.PixelFormatRGBA8Unorm, 4);
        DummyRgba32F = CreateDummyTexture(device, MtlConst.PixelFormatRGBA32Float, 16);
    }

    public static MetalDevice CreateSystemDefault()
    {
        MetalObjC.EnsureLoaded();
        nint pool = MetalObjC.PushPool();
        try
        {
            nint dev = MetalObjC.CreateSystemDefaultDevice();
            if (dev == 0)
            {
                throw new MetalException("luno.metal: MTLCreateSystemDefaultDevice returned null (no Metal GPU available)");
            }

            string name = MetalObjC.ReadNSString(MetalObjC.SendNint(dev, MetalObjC.Sel("name"))) ?? "Apple GPU";
            nint queue = MetalObjC.SendNint(dev, MetalObjC.Sel("newCommandQueue"));
            if (queue == 0)
            {
                MetalObjC.Release(dev);
                throw new MetalException("luno.metal: failed to create MTLCommandQueue");
            }

            nint srcNs = MetalObjC.CreateNSString(BuiltinMetalShaders.Source);
            nint err = 0;
            nint lib = MetalObjC.SendNint(dev, MetalObjC.Sel("newLibraryWithSource:options:error:"), srcNs, 0, &err);
            if (lib == 0)
            {
                string msg = err != 0
                    ? MetalObjC.ReadNSString(MetalObjC.SendNint(err, MetalObjC.Sel("localizedDescription"))) ?? "unknown error"
                    : "unknown error";
                MetalObjC.Release(queue);
                MetalObjC.Release(dev);
                throw new MetalException($"luno.metal: shader.metal compilation failed: {msg}");
            }

            return new MetalDevice(dev, queue, lib, name);
        }
        finally
        {
            MetalObjC.PopPool(pool);
        }
    }

    internal nint GetScenePipeline(nuint pixelFormat, MetalBlendMode mode) =>
        GetOrBuildPipeline(pixelFormat, mode, "vs", "ps");

    internal nint GetPassPipeline(nuint pixelFormat, string fragFunc) =>
        GetOrBuildPipeline(pixelFormat, MetalBlendMode.Replace, "passVS", fragFunc);

    private nint GetOrBuildPipeline(nuint pixelFormat, MetalBlendMode mode, string vertFunc, string fragFunc)
    {
        var key = (pixelFormat, mode, fragFunc);
        if (_pipelines.TryGetValue(key, out nint cached))
        {
            return cached;
        }

        nint pool = MetalObjC.PushPool();
        try
        {
            nint vsFn = MetalObjC.SendNint(Library, MetalObjC.Sel("newFunctionWithName:"), MetalObjC.CreateNSString(vertFunc));
            nint psFn;
            if (fragFunc == "ps")
            {
                // Specialize the scene function with its default (all features enabled) constants.
                nint values = MetalObjC.SendNint(MetalObjC.GetClass("MTLFunctionConstantValues"), MetalObjC.Sel("new"));
                nint error = 0;
                psFn = MetalObjC.SendNint(Library, MetalObjC.Sel("newFunctionWithName:constantValues:error:"),
                    MetalObjC.CreateNSString(fragFunc), values, &error);
                MetalObjC.Release(values);
                if (error != 0 && psFn == 0)
                {
                    if (vsFn != 0) MetalObjC.Release(vsFn);
                    string? message = MetalObjC.ReadNSString(MetalObjC.SendNint(error, MetalObjC.Sel("localizedDescription")));
                    throw new MetalException($"luno.metal: scene shader specialization failed: {message}");
                }
            }
            else
            {
                psFn = MetalObjC.SendNint(Library, MetalObjC.Sel("newFunctionWithName:"), MetalObjC.CreateNSString(fragFunc));
            }
            if (vsFn == 0 || psFn == 0)
            {
                if (vsFn != 0) MetalObjC.Release(vsFn);
                if (psFn != 0) MetalObjC.Release(psFn);
                throw new MetalException($"luno.metal: missing shader function {vertFunc}/{fragFunc}");
            }

            try
            {
                nint descCls = MetalObjC.GetClass("MTLRenderPipelineDescriptor");
                nint desc = MetalObjC.SendNint(MetalObjC.SendNint(descCls, MetalObjC.Sel("alloc")), MetalObjC.Sel("init"));
                try
                {
                    MetalObjC.SendVoid(desc, MetalObjC.Sel("setVertexFunction:"), vsFn);
                    MetalObjC.SendVoid(desc, MetalObjC.Sel("setFragmentFunction:"), psFn);

                    nint attachments = MetalObjC.SendNint(desc, MetalObjC.Sel("colorAttachments"));
                    nint att0 = MetalObjC.SendNint(attachments, MetalObjC.Sel("objectAtIndexedSubscript:"), (nuint)0);
                    MetalObjC.SendVoid(att0, MetalObjC.Sel("setPixelFormat:"), pixelFormat);

                    if (mode != MetalBlendMode.Replace)
                    {
                        MetalObjC.SendVoid(att0, MetalObjC.Sel("setBlendingEnabled:"), (byte)1);
                        MetalObjC.SendVoid(att0, MetalObjC.Sel("setRgbBlendOperation:"), MtlConst.BlendOperationAdd);
                        MetalObjC.SendVoid(att0, MetalObjC.Sel("setAlphaBlendOperation:"), MtlConst.BlendOperationAdd);

                        switch (mode)
                        {
                            case MetalBlendMode.Over:
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setSourceRGBBlendFactor:"), MtlConst.BlendFactorOne);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setDestinationRGBBlendFactor:"), MtlConst.BlendFactorOneMinusSourceAlpha);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setSourceAlphaBlendFactor:"), MtlConst.BlendFactorOne);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setDestinationAlphaBlendFactor:"), MtlConst.BlendFactorOneMinusSourceAlpha);
                                break;
                            case MetalBlendMode.Hole:
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setSourceRGBBlendFactor:"), MtlConst.BlendFactorZero);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setDestinationRGBBlendFactor:"), MtlConst.BlendFactorOneMinusSourceAlpha);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setSourceAlphaBlendFactor:"), MtlConst.BlendFactorZero);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setDestinationAlphaBlendFactor:"), MtlConst.BlendFactorOneMinusSourceAlpha);
                                break;
                            case MetalBlendMode.Dual:
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setSourceRGBBlendFactor:"), MtlConst.BlendFactorOne);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setDestinationRGBBlendFactor:"), MtlConst.BlendFactorOneMinusSource1Color);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setSourceAlphaBlendFactor:"), MtlConst.BlendFactorOne);
                                MetalObjC.SendVoid(att0, MetalObjC.Sel("setDestinationAlphaBlendFactor:"), MtlConst.BlendFactorOneMinusSource1Alpha);
                                break;
                        }
                    }

                    nint err = 0;
                    nint pso = MetalObjC.SendNint(Device, MetalObjC.Sel("newRenderPipelineStateWithDescriptor:error:"), desc, &err);
                    if (pso == 0)
                    {
                        string msg = err != 0
                            ? MetalObjC.ReadNSString(MetalObjC.SendNint(err, MetalObjC.Sel("localizedDescription"))) ?? "unknown error"
                            : "unknown error";
                        throw new MetalException($"luno.metal: pipeline creation failed ({vertFunc}/{fragFunc}/{mode}): {msg}");
                    }

                    _pipelines[key] = pso;
                    return pso;
                }
                finally
                {
                    MetalObjC.Release(desc);
                }
            }
            finally
            {
                MetalObjC.Release(vsFn);
                MetalObjC.Release(psFn);
            }
        }
        finally
        {
            MetalObjC.PopPool(pool);
        }
    }

    internal nint CreateTexture2D(nuint pixelFormat, int width, int height, nuint usage, nuint storageMode)
    {
        nint descCls = MetalObjC.GetClass("MTLTextureDescriptor");
        nint desc = MetalObjC.SendTextureDesc2D(
            descCls,
            MetalObjC.Sel("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
            pixelFormat,
            (nuint)Math.Max(1, width),
            (nuint)Math.Max(1, height),
            0);
        MetalObjC.SendVoid(desc, MetalObjC.Sel("setUsage:"), usage);
        MetalObjC.SendVoid(desc, MetalObjC.Sel("setStorageMode:"), storageMode);
        nint tex = MetalObjC.SendNint(Device, MetalObjC.Sel("newTextureWithDescriptor:"), desc);
        if (tex == 0)
        {
            throw new MetalException($"luno.metal: failed to create {width}x{height} texture");
        }
        return tex;
    }

    private static nint CreateLinearSampler(nint device)
    {
        nint cls = MetalObjC.GetClass("MTLSamplerDescriptor");
        nint desc = MetalObjC.SendNint(MetalObjC.SendNint(cls, MetalObjC.Sel("alloc")), MetalObjC.Sel("init"));
        try
        {
            MetalObjC.SendVoid(desc, MetalObjC.Sel("setMinFilter:"), MtlConst.SamplerMinMagFilterLinear);
            MetalObjC.SendVoid(desc, MetalObjC.Sel("setMagFilter:"), MtlConst.SamplerMinMagFilterLinear);
            MetalObjC.SendVoid(desc, MetalObjC.Sel("setSAddressMode:"), MtlConst.SamplerAddressModeClampToEdge);
            MetalObjC.SendVoid(desc, MetalObjC.Sel("setTAddressMode:"), MtlConst.SamplerAddressModeClampToEdge);
            return MetalObjC.SendNint(device, MetalObjC.Sel("newSamplerStateWithDescriptor:"), desc);
        }
        finally
        {
            MetalObjC.Release(desc);
        }
    }

    private static nint CreateDummyTexture(nint device, nuint pixelFormat, int bytesPerPixel)
    {
        nint descCls = MetalObjC.GetClass("MTLTextureDescriptor");
        nint desc = MetalObjC.SendTextureDesc2D(
            descCls,
            MetalObjC.Sel("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
            pixelFormat,
            1,
            1,
            0);
        MetalObjC.SendVoid(desc, MetalObjC.Sel("setUsage:"), MtlConst.UsageShaderRead);
        MetalObjC.SendVoid(desc, MetalObjC.Sel("setStorageMode:"), MtlConst.StorageModeShared);
        nint tex = MetalObjC.SendNint(device, MetalObjC.Sel("newTextureWithDescriptor:"), desc);
        byte* zero = stackalloc byte[16];
        for (int i = 0; i < 16; i++) zero[i] = 0;
        MetalObjC.SendReplaceRegion(tex, MetalObjC.Sel("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"), MTLRegion.Make2D(0, 0, 1, 1), 0, zero, (nuint)bytesPerPixel);
        return tex;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (nint pso in _pipelines.Values) MetalObjC.Release(pso);
        _pipelines.Clear();
        MetalObjC.Release(DummyR8);
        MetalObjC.Release(DummyRgba8);
        MetalObjC.Release(DummyRgba32F);
        MetalObjC.Release(LinearSampler);
        MetalObjC.Release(Library);
        MetalObjC.Release(Queue);
        MetalObjC.Release(Device);
    }
}
