// Encodes a Luno.Scene.Scene into a Metal MTLCommandBuffer targeting a BGRA8Unorm texture.
// Supports full feature parity with VulkanScenePass & RasterRenderer:
//   - 224-byte GpuInstance batching, Oklab stops texture, Mask/Color atlas & Image caches
//   - Dual-source subpixel text blending (MTLBlendFactorOneMinusSource1Color)
//   - 3-pass BackdropBlur frosted glass (down -> blur H -> blur V)
//   - Incremental dirty-rect partial repaint (MTLLoadActionLoad + scissor-clipped clearPS)

using System;
using System.Collections.Generic;
using System.Numerics;
using Luno.Core;
using Luno.Gpu;
using Luno.Metal.Interop;
using Luno.Scene;

namespace Luno.Metal;

internal sealed unsafe class MetalScenePass : IDisposable
{
    public const int FrameRingSize = 3;

    private struct UploadSlot
    {
        public nint InstBuffer;
        public int InstCapacity;
        public nint StopsTex;
        public int StopsWidth;
    }

    private readonly MetalDevice _device;
    private readonly SceneBuilder _builder = new();
    private readonly UploadSlot[] _slots = new UploadSlot[FrameRingSize];

    private nint _maskTex;
    private int _maskW, _maskH;
    private ulong _maskGen, _maskVer;

    private nint _colorTex;
    private int _colorW, _colorH;
    private ulong _colorGen, _colorVer;

    private readonly Dictionary<ulong, (nint Tex, int W, int H, ulong Ver)> _imageCache = [];
    private readonly Dictionary<(nuint Format, int W, int H), (nint A, nint B)> _blurPool = [];

    private Action? _waitForGpuIdle;
    private bool _disposed;

    public MetalScenePass(MetalDevice device)
    {
        _device = device;
    }

    public void Encode(
        nint cmdBuffer,
        nint targetTexture,
        nuint targetFormat,
        Scene.Scene scene,
        IntRect? damage = null)
    {
        if (damage is { } d)
        {
            ReadOnlySpan<IntRect> single = [d];
            Encode(cmdBuffer, targetTexture, targetFormat, scene, single);
        }
        else
        {
            Encode(cmdBuffer, targetTexture, targetFormat, scene, ReadOnlySpan<IntRect>.Empty);
        }
    }

    public void Encode(
        nint cmdBuffer,
        nint targetTexture,
        nuint targetFormat,
        Scene.Scene scene,
        ReadOnlySpan<IntRect> damageRects,
        int slotIndex = 0,
        Action? waitForGpuIdle = null)
    {
        int width = Math.Max(1, scene.Width);
        int height = Math.Max(1, scene.Height);

        var fullScissor = new Scissor(0, 0, width, height);
        Span<IntRect> normRects = stackalloc IntRect[DamageRects.MaxNormalized];
        int effectiveCount = 0;
        bool partialDamage = false;

        if (!damageRects.IsEmpty)
        {
            int normCount = DamageRects.NormalizeDisjoint(damageRects, width, height, normRects, out bool coversFull);
            if (!coversFull)
            {
                if (normCount == 0) return;
                effectiveCount = normCount;
                partialDamage = true;
            }
        }

        ReadOnlySpan<IntRect> effectiveDamage = partialDamage ? normRects[..effectiveCount] : default;

        _waitForGpuIdle = waitForGpuIdle;
        Scene.Scene active;
        try
        {
            active = _builder.Build(scene, ResolveImage, effectiveDamage);

            ref UploadSlot slot = ref _slots[((slotIndex % FrameRingSize) + FrameRingSize) % FrameRingSize];

            // Upload per-frame instances & stops into this slot's dedicated buffers, and atlases before opening render passes.
            nint instBuf = EnsureInstanceBuffer(ref slot, _builder.Instances);
            nint stopsTex = UploadStopsTexture(ref slot, _builder.Stops);
            nint maskTex = UploadAtlas(active.MaskAtlas, bpp: 1, ref _maskTex, ref _maskW, ref _maskH, ref _maskGen, ref _maskVer, MtlConst.PixelFormatR8Unorm, _device.DummyR8);
            nint colorTex = UploadAtlas(active.ColorAtlas, bpp: 4, ref _colorTex, ref _colorW, ref _colorH, ref _colorGen, ref _colorVer, MtlConst.PixelFormatRGBA8Unorm, _device.DummyRgba8);

            Vector4 globals = new(width, height, 0f, 0f);
            Vector4 clearPremul = active.Clear.Premul(1f);

            nint enc = BeginMainPass(cmdBuffer, targetTexture, width, height, clearPremul, partialDamage, isResume: false);
            BindCommonState(enc, instBuf, ref globals, maskTex, colorTex, stopsTex);

            // If partial damage, clear ONLY the disjoint dirty rectangles via scissor-clipped clearPS!
            if (partialDamage)
            {
                MetalObjC.SendVoid(enc, MetalObjC.Sel("setRenderPipelineState:"), _device.GetPassPipeline(targetFormat, "clearPS"));
                Vector4 cc = clearPremul;
                MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentBytes:length:atIndex:"), &cc, (nuint)sizeof(Vector4), 0);
                for (int d = 0; d < effectiveDamage.Length; d++)
                {
                    IntRect dr = effectiveDamage[d];
                    MetalObjC.SendVoid(enc, MetalObjC.Sel("setScissorRect:"), new MTLScissorRect(dr.Min.X, dr.Min.Y, dr.Max.X - dr.Min.X, dr.Max.Y - dr.Min.Y));
                    MetalObjC.SendVoid(enc, MetalObjC.Sel("drawPrimitives:vertexStart:vertexCount:"), MtlConst.PrimitiveTypeTriangleStrip, (nuint)0, (nuint)4);
                }
                BindCommonState(enc, instBuf, ref globals, maskTex, colorTex, stopsTex);
            }

            IReadOnlyList<Batch> batches = _builder.Batches;
            for (int bi = 0; bi < batches.Count; bi++)
            {
                Batch b = batches[bi];
                if (b.Count <= 0 || b.Scissor.IsEmpty) continue;

                Scissor batchClipped = b.Scissor.Intersect(fullScissor);
                if (batchClipped.IsEmpty) continue;

                if (partialDamage)
                {
                    bool anyHit = false;
                    for (int d = 0; d < effectiveDamage.Length; d++)
                    {
                        IntRect dr = effectiveDamage[d];
                        if (!batchClipped.Intersect(new Scissor(dr.Min.X, dr.Min.Y, dr.Max.X, dr.Max.Y)).IsEmpty)
                        {
                            anyHit = true;
                            break;
                        }
                    }
                    if (!anyHit) continue;
                }

                nint imageTex = b.Image != 0 ? b.Image : _device.DummyRgba8;
                if (b.Class == BatchClass.BackdropBlur)
                {
                    // End main pass, run 3-pass downsample + H/V Gaussian blur on targetTexture, resume main pass!
                    MetalObjC.SendVoid(enc, MetalObjC.Sel("endEncoding"));
                    imageTex = RunBackdropBlurPasses(cmdBuffer, targetTexture, targetFormat, b.Backdrop);
                    enc = BeginMainPass(cmdBuffer, targetTexture, width, height, clearPremul, partialDamage: true, isResume: true);
                    BindCommonState(enc, instBuf, ref globals, maskTex, colorTex, stopsTex);
                }

                MetalBlendMode blend = b.Hole
                    ? MetalBlendMode.Hole
                    : b.Class == BatchClass.Subpixel
                        ? MetalBlendMode.Dual
                        : MetalBlendMode.Over;

                MetalObjC.SendVoid(enc, MetalObjC.Sel("setRenderPipelineState:"), _device.GetScenePipeline(targetFormat, blend));
                MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentTexture:atIndex:"), imageTex, 2);

                if (!partialDamage)
                {
                    MetalObjC.SendVoid(enc, MetalObjC.Sel("setScissorRect:"), new MTLScissorRect(batchClipped.Left, batchClipped.Top, batchClipped.Width, batchClipped.Height));
                    MetalObjC.SendVoid(
                        enc,
                        MetalObjC.Sel("drawPrimitives:vertexStart:vertexCount:instanceCount:baseInstance:"),
                        MtlConst.PrimitiveTypeTriangleStrip,
                        0,
                        4,
                        (nuint)b.Count,
                        (nuint)b.Start);
                }
                else
                {
                    for (int d = 0; d < effectiveDamage.Length; d++)
                    {
                        IntRect dr = effectiveDamage[d];
                        Scissor sc = batchClipped.Intersect(new Scissor(dr.Min.X, dr.Min.Y, dr.Max.X, dr.Max.Y));
                        if (sc.IsEmpty) continue;
                        MetalObjC.SendVoid(enc, MetalObjC.Sel("setScissorRect:"), new MTLScissorRect(sc.Left, sc.Top, sc.Width, sc.Height));
                        MetalObjC.SendVoid(
                            enc,
                            MetalObjC.Sel("drawPrimitives:vertexStart:vertexCount:instanceCount:baseInstance:"),
                            MtlConst.PrimitiveTypeTriangleStrip,
                            0,
                            4,
                            (nuint)b.Count,
                            (nuint)b.Start);
                    }
                }
            }

            MetalObjC.SendVoid(enc, MetalObjC.Sel("endEncoding"));
        }
        finally
        {
            _waitForGpuIdle = null;
        }
    }

    private nint BeginMainPass(
        nint cmdBuffer,
        nint targetTexture,
        int width,
        int height,
        Vector4 clearPremul,
        bool partialDamage,
        bool isResume)
    {
        nint rpd = MetalObjC.SendNint(MetalObjC.GetClass("MTLRenderPassDescriptor"), MetalObjC.Sel("renderPassDescriptor"));
        nint ca = MetalObjC.SendNint(MetalObjC.SendNint(rpd, MetalObjC.Sel("colorAttachments")), MetalObjC.Sel("objectAtIndexedSubscript:"), (nuint)0);
        MetalObjC.SendVoid(ca, MetalObjC.Sel("setTexture:"), targetTexture);
        MetalObjC.SendVoid(ca, MetalObjC.Sel("setStoreAction:"), MtlConst.StoreActionStore);

        if (isResume || partialDamage)
        {
            MetalObjC.SendVoid(ca, MetalObjC.Sel("setLoadAction:"), MtlConst.LoadActionLoad);
        }
        else
        {
            MetalObjC.SendVoid(ca, MetalObjC.Sel("setLoadAction:"), MtlConst.LoadActionClear);
            MetalObjC.SendVoid(ca, MetalObjC.Sel("setClearColor:"), new MTLClearColor(clearPremul.X, clearPremul.Y, clearPremul.Z, clearPremul.W));
        }

        nint enc = MetalObjC.SendNint(cmdBuffer, MetalObjC.Sel("renderCommandEncoderWithDescriptor:"), rpd);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setViewport:"), new MTLViewport(0, 0, width, height));
        return enc;
    }

    private void BindCommonState(nint enc, nint instBuffer, ref Vector4 globals, nint maskTex, nint colorTex, nint stopsTex)
    {
        if (instBuffer != 0)
        {
            MetalObjC.SendVoid(enc, MetalObjC.Sel("setVertexBuffer:offset:atIndex:"), instBuffer, 0, 0);
            MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentBuffer:offset:atIndex:"), instBuffer, 0, 0);
        }
        fixed (Vector4* pGlobals = &globals)
        {
            MetalObjC.SendVoid(enc, MetalObjC.Sel("setVertexBytes:length:atIndex:"), pGlobals, (nuint)sizeof(Vector4), 1);
            MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentBytes:length:atIndex:"), pGlobals, (nuint)sizeof(Vector4), 1);
        }
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentTexture:atIndex:"), maskTex, 0);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentTexture:atIndex:"), colorTex, 1);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentTexture:atIndex:"), _device.DummyR8, 4);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentTexture:atIndex:"), stopsTex, 9);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentTexture:atIndex:"), _device.DummyRgba8, 10);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentSamplerState:atIndex:"), _device.LinearSampler, 0);
    }

    private nint RunBackdropBlurPasses(nint cmdBuffer, nint sourceTarget, nuint format, BackdropSpec spec)
    {
        (nint blurA, nint blurB) = GetOrCreateBlurTextures(format, spec.TexWidth, spec.TexHeight);

        // Pass 1: Downsample sourceTarget -> blurA
        var downPc = new MTLPassConstants
        {
            OriginX = spec.OriginX,
            OriginY = spec.OriginY,
            LimitX = spec.LimitX,
            LimitY = spec.LimitY,
            Down = spec.Down,
            Mode = 0,
        };
        RunFullPass(cmdBuffer, blurA, format, "down", sourceTarget, spec.TexWidth, spec.TexHeight, in downPc);

        if (spec.Radius > 0 && spec.Sigma > 0f)
        {
            // Pass 2: Horizontal Gaussian blur blurA -> blurB
            var blurH = new MTLPassConstants
            {
                LimitX = spec.TexWidth - 1,
                LimitY = spec.TexHeight - 1,
                DirX = 1,
                DirY = 0,
                Radius = spec.Radius,
                Sigma = spec.Sigma,
                Mode = 0,
            };
            RunFullPass(cmdBuffer, blurB, format, "blur", blurA, spec.TexWidth, spec.TexHeight, in blurH);

            // Pass 3: Vertical Gaussian blur blurB -> blurA
            var blurV = blurH;
            blurV.DirX = 0;
            blurV.DirY = 1;
            RunFullPass(cmdBuffer, blurA, format, "blur", blurB, spec.TexWidth, spec.TexHeight, in blurV);
        }

        return blurA;
    }

    private void RunFullPass(nint cmdBuffer, nint dstTex, nuint format, string fragFunc, nint srcTex, int w, int h, in MTLPassConstants pc)
    {
        nint rpd = MetalObjC.SendNint(MetalObjC.GetClass("MTLRenderPassDescriptor"), MetalObjC.Sel("renderPassDescriptor"));
        nint ca = MetalObjC.SendNint(MetalObjC.SendNint(rpd, MetalObjC.Sel("colorAttachments")), MetalObjC.Sel("objectAtIndexedSubscript:"), (nuint)0);
        MetalObjC.SendVoid(ca, MetalObjC.Sel("setTexture:"), dstTex);
        MetalObjC.SendVoid(ca, MetalObjC.Sel("setLoadAction:"), MtlConst.LoadActionDontCare);
        MetalObjC.SendVoid(ca, MetalObjC.Sel("setStoreAction:"), MtlConst.StoreActionStore);

        nint enc = MetalObjC.SendNint(cmdBuffer, MetalObjC.Sel("renderCommandEncoderWithDescriptor:"), rpd);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setViewport:"), new MTLViewport(0, 0, w, h));
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setScissorRect:"), new MTLScissorRect(0, 0, w, h));
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setRenderPipelineState:"), _device.GetPassPipeline(format, fragFunc));
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentTexture:atIndex:"), srcTex, 0);
        MTLPassConstants copy = pc;
        MetalObjC.SendVoid(enc, MetalObjC.Sel("setFragmentBytes:length:atIndex:"), &copy, (nuint)sizeof(MTLPassConstants), 0);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("drawPrimitives:vertexStart:vertexCount:"), MtlConst.PrimitiveTypeTriangleStrip, (nuint)0, (nuint)4);
        MetalObjC.SendVoid(enc, MetalObjC.Sel("endEncoding"));
    }

    private nint EnsureInstanceBuffer(ref UploadSlot slot, IReadOnlyList<GpuInstance> instances)
    {
        int count = Math.Max(1, instances.Count);
        if (count > slot.InstCapacity || slot.InstBuffer == 0)
        {
            if (slot.InstBuffer != 0) MetalObjC.Release(slot.InstBuffer);
            slot.InstCapacity = Math.Max(64, count * 2);
            nuint bytes = (nuint)(slot.InstCapacity * sizeof(GpuInstance));
            slot.InstBuffer = MetalObjC.SendNint(_device.Device, MetalObjC.Sel("newBufferWithLength:options:"), bytes, MtlConst.ResourceStorageModeShared);
        }
        if (instances.Count == 0) return slot.InstBuffer;

        var dst = (GpuInstance*)MetalObjC.SendNint(slot.InstBuffer, MetalObjC.Sel("contents"));
        for (int i = 0; i < instances.Count; i++)
        {
            dst[i] = instances[i];
        }
        return slot.InstBuffer;
    }

    private nint UploadStopsTexture(ref UploadSlot slot, IReadOnlyList<Vector4> stops)
    {
        if (stops.Count == 0) return _device.DummyRgba32F;
        if (stops.Count > slot.StopsWidth || slot.StopsTex == 0)
        {
            if (slot.StopsTex != 0) MetalObjC.Release(slot.StopsTex);
            slot.StopsWidth = Math.Max(64, stops.Count * 2);
            slot.StopsTex = _device.CreateTexture2D(MtlConst.PixelFormatRGBA32Float, slot.StopsWidth, 1, MtlConst.UsageShaderRead, MtlConst.StorageModeShared);
        }
        var data = new Vector4[stops.Count];
        for (int i = 0; i < stops.Count; i++) data[i] = stops[i];
        fixed (Vector4* p = data)
        {
            MetalObjC.SendReplaceRegion(slot.StopsTex, MetalObjC.Sel("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"), MTLRegion.Make2D(0, 0, stops.Count, 1), 0, p, (nuint)(stops.Count * sizeof(Vector4)));
        }
        return slot.StopsTex;
    }

    private nint UploadAtlas(Atlas? atlas, int bpp, ref nint tex, ref int w, ref int h, ref ulong gen, ref ulong ver, nuint format, nint dummy)
    {
        if (atlas is null || atlas.W <= 0 || atlas.H <= 0 || atlas.Pix.Length < atlas.W * atlas.H * bpp) return dummy;
        bool sizeChanged = tex == 0 || w != atlas.W || h != atlas.H;
        if (!sizeChanged && gen == atlas.Generation() && ver == atlas.Version())
        {
            return tex;
        }
        // Drain in-flight GPU work before mutating or reallocating a shared glyph atlas.
        _waitForGpuIdle?.Invoke();
        if (sizeChanged)
        {
            if (tex != 0) MetalObjC.Release(tex);
            tex = _device.CreateTexture2D(format, atlas.W, atlas.H, MtlConst.UsageShaderRead, MtlConst.StorageModeShared);
            w = atlas.W;
            h = atlas.H;
            fixed (byte* p = atlas.Pix)
            {
                MetalObjC.SendReplaceRegion(tex, MetalObjC.Sel("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"), MTLRegion.Make2D(0, 0, atlas.W, atlas.H), 0, p, (nuint)(atlas.W * bpp));
            }
        }
        else
        {
            (List<IntRect>? rects, bool full) = atlas.Changes(gen, ver);
            nint sel = MetalObjC.Sel("replaceRegion:mipmapLevel:withBytes:bytesPerRow:");
            int stride = atlas.W * bpp;
            fixed (byte* p = atlas.Pix)
            {
                if (full || rects is null || rects.Count == 0)
                {
                    MetalObjC.SendReplaceRegion(tex, sel, MTLRegion.Make2D(0, 0, atlas.W, atlas.H), 0, p, (nuint)stride);
                }
                else
                {
                    for (int i = 0; i < rects.Count; i++)
                    {
                        IntRect r = rects[i];
                        int x0 = Math.Clamp(r.Min.X, 0, atlas.W);
                        int y0 = Math.Clamp(r.Min.Y, 0, atlas.H);
                        int x1 = Math.Clamp(r.Max.X, 0, atlas.W);
                        int y1 = Math.Clamp(r.Max.Y, 0, atlas.H);
                        int rw = x1 - x0;
                        int rh = y1 - y0;
                        if (rw <= 0 || rh <= 0) continue;
                        byte* src = p + y0 * stride + x0 * bpp;
                        MetalObjC.SendReplaceRegion(tex, sel, MTLRegion.Make2D(x0, y0, rw, rh), 0, src, (nuint)stride);
                    }
                }
            }
        }
        gen = atlas.Generation();
        ver = atlas.Version();
        return tex;
    }

    private nint ResolveImage(Image img)
    {
        if (img.W <= 0 || img.H <= 0) return _device.DummyRgba8;
        ulong id = img.ID();
        ulong ver = img.Version();
        if (_imageCache.TryGetValue(id, out var entry) && entry.W == img.W && entry.H == img.H && entry.Ver == ver)
        {
            return entry.Tex;
        }

        byte[]? pix = img.Pixels();
        if (pix is null || pix.Length < img.W * img.H * 4)
        {
            return entry.Tex != 0 ? entry.Tex : _device.DummyRgba8;
        }

        nint tex = entry.Tex;
        if (tex != 0)
        {
            _waitForGpuIdle?.Invoke();
        }
        if (tex == 0 || entry.W != img.W || entry.H != img.H)
        {
            if (tex != 0) MetalObjC.Release(tex);
            tex = _device.CreateTexture2D(MtlConst.PixelFormatRGBA8Unorm, img.W, img.H, MtlConst.UsageShaderRead, MtlConst.StorageModeShared);
        }
        fixed (byte* p = pix)
        {
            MetalObjC.SendReplaceRegion(tex, MetalObjC.Sel("replaceRegion:mipmapLevel:withBytes:bytesPerRow:"), MTLRegion.Make2D(0, 0, img.W, img.H), 0, p, (nuint)(img.W * 4));
        }
        _imageCache[id] = (tex, img.W, img.H, ver);
        img.Uploaded();
        return tex;
    }

    private (nint A, nint B) GetOrCreateBlurTextures(nuint format, int w, int h)
    {
        var key = (format, w, h);
        if (_blurPool.TryGetValue(key, out (nint A, nint B) pair))
        {
            return pair;
        }
        const nuint usage = MtlConst.UsageShaderRead | MtlConst.UsageRenderTarget;
        nint a = _device.CreateTexture2D(format, w, h, usage, MtlConst.StorageModePrivate);
        nint b = _device.CreateTexture2D(format, w, h, usage, MtlConst.StorageModePrivate);
        pair = (a, b);
        _blurPool[key] = pair;
        return pair;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].InstBuffer != 0) MetalObjC.Release(_slots[i].InstBuffer);
            if (_slots[i].StopsTex != 0) MetalObjC.Release(_slots[i].StopsTex);
            _slots[i] = default;
        }
        if (_maskTex != 0) MetalObjC.Release(_maskTex);
        if (_colorTex != 0) MetalObjC.Release(_colorTex);
        foreach (var pair in _blurPool.Values)
        {
            if (pair.A != 0) MetalObjC.Release(pair.A);
            if (pair.B != 0) MetalObjC.Release(pair.B);
        }
        _blurPool.Clear();
        foreach (var kv in _imageCache.Values) MetalObjC.Release(kv.Tex);
        _imageCache.Clear();
    }
}
