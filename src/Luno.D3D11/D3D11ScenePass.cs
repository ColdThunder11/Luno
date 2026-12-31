// Shared Direct3D 11 scene rendering core used by both D3D11SurfaceRenderer and D3D11OffscreenRenderer.
// Implements full parity with VulkanScenePass, MetalScenePass, and RasterRenderer:
//   - Dynamic StructuredBuffer<GpuInstance> & StructuredBuffer<float4> stops (MAP_WRITE_DISCARD)
//   - Incremental Mask/Color glyph atlas sub-rect updates via UpdateSubresource + D3D11_BOX
//   - Cached Image SRVs, 3-pass BackdropBlur pool, dual-source ClearType text, Hole cutout
//   - Multi-rectangle disjoint incremental dirty-rect updates (strictly honoring caller damage)

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.D3D11.Interop;
using Luno.Gpu;
using Luno.Scene;

namespace Luno.D3D11;

internal sealed unsafe class D3D11ScenePass : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DrawGlobalsCB
    {
        public Vector4 Globals;
        public uint BaseInst;
        public uint Pad0, Pad1, Pad2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PassParamsCB
    {
        public int OriginX, OriginY;
        public int LimitX, LimitY;
        public int ShiftX, ShiftY;
        public int DirX, DirY;
        public int Down;
        public int Radius;
        public float Sigma;
        public int Mode;
    }

    private struct BlurTarget
    {
        public nint Tex, Rtv, Srv;
    }

    private struct ImageCacheEntry
    {
        public nint Tex, Srv;
        public int W, H;
        public ulong Ver;
    }

    private readonly D3D11Device _dev;
    private readonly SceneBuilder _builder = new();

    private nint _cbDraw;
    private nint _cbPass;
    private nint _cbClear;

    private nint _instBuf;
    private nint _instSrv;
    private int _instCap;

    private nint _stopsBuf;
    private nint _stopsSrv;
    private int _stopsCap;

    private nint _maskTex;
    private nint _maskSrv;
    private int _maskW, _maskH;
    private ulong _maskGen, _maskVer;

    private nint _colorTex;
    private nint _colorSrv;
    private int _colorW, _colorH;
    private ulong _colorGen, _colorVer;

    private readonly Dictionary<ulong, ImageCacheEntry> _imageCache = [];
    private readonly Dictionary<(uint Format, int W, int H), (BlurTarget A, BlurTarget B)> _blurPool = [];
    private bool _disposed;

    public D3D11ScenePass(D3D11Device dev)
    {
        _dev = dev;
        try
        {
            _cbDraw = CreateDynamicConstantBuffer((uint)sizeof(DrawGlobalsCB));
            _cbPass = CreateDynamicConstantBuffer((uint)sizeof(PassParamsCB));
            _cbClear = CreateDynamicConstantBuffer((uint)sizeof(Vector4));
            EnsureInstanceBuffer(256);
            EnsureStopsBuffer(64);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Render(
        nint targetRtv,
        nint targetSrv,
        uint targetFormat,
        Scene.Scene scene,
        ReadOnlySpan<IntRect> damageRects)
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
        Scene.Scene active = _builder.Build(scene, ResolveImage, effectiveDamage);

        UploadInstances(_builder.Instances);
        UploadStops(_builder.Stops);
        nint maskSrv = UploadAtlas(active.MaskAtlas, bpp: 1, D3D11Native.DXGI_FORMAT_R8_UNORM,
            ref _maskTex, ref _maskSrv, ref _maskW, ref _maskH, ref _maskGen, ref _maskVer, _dev.DummyR8Srv);
        nint colorSrv = UploadAtlas(active.ColorAtlas, bpp: 4, D3D11Native.DXGI_FORMAT_R8G8B8A8_UNORM,
            ref _colorTex, ref _colorSrv, ref _colorW, ref _colorH, ref _colorGen, ref _colorVer, _dev.DummyRgbaSrv);

        nint ctx = _dev.Context;
        Vector4 globals = new(width, height, 0f, 0f);
        Vector4 clearPremul = active.Clear.Premul(1f);

        // Setup common pipeline state
        D3D11Native.Ctx_IASetInputLayout(ctx, 0);
        D3D11Native.Ctx_IASetPrimitiveTopology(ctx, D3D11Native.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
        D3D11Native.Ctx_RSSetState(ctx, _dev.Rasterizer);

        nint sampler = _dev.SamplerLinear;
        D3D11Native.Ctx_PSSetSamplers(ctx, 0, 1, &sampler);

        // Unbind SRVs that might alias target before binding RTV
        nint zeroSrv = 0;
        D3D11Native.Ctx_PSSetShaderResources(ctx, 7, 1, &zeroSrv);

        BindTarget(ctx, targetRtv, width, height);

        if (!partialDamage)
        {
            D3D11Native.Ctx_ClearRenderTargetView(ctx, targetRtv, clearPremul);
        }
        else
        {
            // Clear ONLY the disjoint dirty rectangles via scissor-clipped opaque clear pass.
            WriteConstantBuffer(_cbClear, clearPremul);
            nint cbClear = _cbClear;
            D3D11Native.Ctx_VSSetShader(ctx, _dev.VsPass);
            D3D11Native.Ctx_PSSetShader(ctx, _dev.PsClear);
            D3D11Native.Ctx_PSSetConstantBuffers(ctx, 2, 1, &cbClear);
            D3D11Native.Ctx_OMSetBlendState(ctx, _dev.BlendOpaque, null, 0xFFFFFFFFu);

            for (int d = 0; d < effectiveDamage.Length; d++)
            {
                IntRect dr = effectiveDamage[d];
                var sr = new D3D11_RECT { Left = dr.Min.X, Top = dr.Min.Y, Right = dr.Max.X, Bottom = dr.Max.Y };
                D3D11Native.Ctx_RSSetScissorRects(ctx, 1, &sr);
                D3D11Native.Ctx_Draw(ctx, 4, 0);
            }
        }

        BindMainResources(ctx, maskSrv, colorSrv);
        uint lastBaseInst = uint.MaxValue;
        nint lastPs = 0;
        nint lastBlend = 0;
        nint lastImageSrv = 0;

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

            nint imageSrv = b.Image != 0 ? b.Image : _dev.DummyRgbaSrv;
            if (b.Class == BatchClass.BackdropBlur)
            {
                // Unbind target RTV before sampling targetSrv in the 3-pass downsample + blur.
                nint nullRtv = 0;
                D3D11Native.Ctx_OMSetRenderTargets(ctx, 1, &nullRtv, 0);
                // Unbind t4 in case it still points to a pooled blur texture we are about to write.
                D3D11Native.Ctx_PSSetShaderResources(ctx, 4, 1, &zeroSrv);
                lastImageSrv = 0;

                imageSrv = RunBackdropBlurPasses(ctx, targetSrv, targetFormat, b.Backdrop);

                // Restore main render target and shaders.
                D3D11Native.Ctx_PSSetShaderResources(ctx, 7, 1, &zeroSrv);
                BindTarget(ctx, targetRtv, width, height);
                BindMainResources(ctx, maskSrv, colorSrv);
                lastPs = 0;
                lastBlend = 0;
                lastBaseInst = uint.MaxValue;
            }

            nint wantPs = b.Class == BatchClass.Subpixel
                ? _dev.PsDual
                : b.Class == BatchClass.Plain
                    ? _dev.PsPlain
                    : _dev.PsGeneral;

            nint wantBlend = b.Hole
                ? _dev.BlendHole
                : b.Class == BatchClass.Subpixel
                    ? _dev.BlendDual
                    : _dev.BlendOver;

            if (wantPs != lastPs)
            {
                D3D11Native.Ctx_PSSetShader(ctx, wantPs);
                lastPs = wantPs;
            }
            if (wantBlend != lastBlend)
            {
                D3D11Native.Ctx_OMSetBlendState(ctx, wantBlend, null, 0xFFFFFFFFu);
                lastBlend = wantBlend;
            }
            if (imageSrv != lastImageSrv)
            {
                D3D11Native.Ctx_PSSetShaderResources(ctx, 4, 1, &imageSrv);
                lastImageSrv = imageSrv;
            }

            uint baseInst = (uint)b.Start;
            if (baseInst != lastBaseInst)
            {
                WriteConstantBuffer(_cbDraw, new DrawGlobalsCB { Globals = globals, BaseInst = baseInst });
                lastBaseInst = baseInst;
            }

            if (!partialDamage)
            {
                var sr = new D3D11_RECT
                {
                    Left = batchClipped.Left,
                    Top = batchClipped.Top,
                    Right = batchClipped.Right,
                    Bottom = batchClipped.Bottom,
                };
                D3D11Native.Ctx_RSSetScissorRects(ctx, 1, &sr);
                D3D11Native.Ctx_DrawInstanced(ctx, 4, (uint)b.Count, 0, 0);
            }
            else
            {
                for (int d = 0; d < effectiveDamage.Length; d++)
                {
                    IntRect dr = effectiveDamage[d];
                    Scissor sc = batchClipped.Intersect(new Scissor(dr.Min.X, dr.Min.Y, dr.Max.X, dr.Max.Y));
                    if (sc.IsEmpty) continue;
                    var sr = new D3D11_RECT { Left = sc.Left, Top = sc.Top, Right = sc.Right, Bottom = sc.Bottom };
                    D3D11Native.Ctx_RSSetScissorRects(ctx, 1, &sr);
                    D3D11Native.Ctx_DrawInstanced(ctx, 4, (uint)b.Count, 0, 0);
                }
            }
        }

        // Unbind t4 so pooled blur SRVs or backing SRVs never remain bound across frames.
        D3D11Native.Ctx_PSSetShaderResources(ctx, 4, 1, &zeroSrv);
    }

    private void BindTarget(nint ctx, nint rtv, int width, int height)
    {
        nint r = rtv;
        D3D11Native.Ctx_OMSetRenderTargets(ctx, 1, &r, 0);
        var vp = new D3D11_VIEWPORT
        {
            TopLeftX = 0f,
            TopLeftY = 0f,
            Width = width,
            Height = height,
            MinDepth = 0f,
            MaxDepth = 1f,
        };
        D3D11Native.Ctx_RSSetViewports(ctx, 1, &vp);
    }

    private void BindMainResources(nint ctx, nint maskSrv, nint colorSrv)
    {
        D3D11Native.Ctx_VSSetShader(ctx, _dev.VsMain);

        nint cbDraw = _cbDraw;
        D3D11Native.Ctx_VSSetConstantBuffers(ctx, 0, 1, &cbDraw);
        D3D11Native.Ctx_PSSetConstantBuffers(ctx, 0, 1, &cbDraw);

        nint vsSrv = _instSrv;
        D3D11Native.Ctx_VSSetShaderResources(ctx, 0, 1, &vsSrv);

        nint* psSrvs = stackalloc nint[7];
        psSrvs[0] = _instSrv;
        psSrvs[1] = maskSrv;
        psSrvs[2] = colorSrv;
        psSrvs[3] = _stopsSrv;
        psSrvs[4] = _dev.DummyRgbaSrv;
        psSrvs[5] = _dev.DummyRgbaSrv;
        psSrvs[6] = _dev.DummyR8Srv;
        D3D11Native.Ctx_PSSetShaderResources(ctx, 0, 7, psSrvs);
    }

    private nint RunBackdropBlurPasses(nint ctx, nint sourceSrv, uint format, BackdropSpec spec)
    {
        (BlurTarget blurA, BlurTarget blurB) = GetOrCreateBlurTargets(format, spec.TexWidth, spec.TexHeight);

        D3D11Native.Ctx_VSSetShader(ctx, _dev.VsPass);
        D3D11Native.Ctx_OMSetBlendState(ctx, _dev.BlendOpaque, null, 0xFFFFFFFFu);
        nint cbPass = _cbPass;
        D3D11Native.Ctx_PSSetConstantBuffers(ctx, 1, 1, &cbPass);

        // Pass 1: Downsample sourceSrv -> blurA
        var downPc = new PassParamsCB
        {
            OriginX = spec.OriginX,
            OriginY = spec.OriginY,
            LimitX = spec.LimitX,
            LimitY = spec.LimitY,
            Down = spec.Down,
            Mode = 0,
        };
        RunFullPass(ctx, blurA.Rtv, _dev.PsDown, sourceSrv, spec.TexWidth, spec.TexHeight, in downPc);

        if (spec.Radius > 0 && spec.Sigma > 0f)
        {
            // Pass 2: Horizontal Gaussian blur blurA -> blurB
            var blurH = new PassParamsCB
            {
                LimitX = spec.TexWidth - 1,
                LimitY = spec.TexHeight - 1,
                DirX = 1,
                DirY = 0,
                Radius = spec.Radius,
                Sigma = spec.Sigma,
                Mode = 0,
            };
            RunFullPass(ctx, blurB.Rtv, _dev.PsBlur, blurA.Srv, spec.TexWidth, spec.TexHeight, in blurH);

            // Pass 3: Vertical Gaussian blur blurB -> blurA
            var blurV = blurH;
            blurV.DirX = 0;
            blurV.DirY = 1;
            RunFullPass(ctx, blurA.Rtv, _dev.PsBlur, blurB.Srv, spec.TexWidth, spec.TexHeight, in blurV);
        }

        return blurA.Srv;
    }

    private void RunFullPass(nint ctx, nint dstRtv, nint ps, nint srcSrv, int w, int h, in PassParamsCB pc)
    {
        nint nullSrv = 0;
        D3D11Native.Ctx_PSSetShaderResources(ctx, 7, 1, &nullSrv);
        BindTarget(ctx, dstRtv, w, h);

        var sr = new D3D11_RECT { Left = 0, Top = 0, Right = w, Bottom = h };
        D3D11Native.Ctx_RSSetScissorRects(ctx, 1, &sr);

        WriteConstantBuffer(_cbPass, pc);
        D3D11Native.Ctx_PSSetShader(ctx, ps);
        nint s = srcSrv;
        D3D11Native.Ctx_PSSetShaderResources(ctx, 7, 1, &s);
        D3D11Native.Ctx_Draw(ctx, 4, 0);

        // Unbind RTV immediately so subsequent passes can safely bind dst as SRV.
        nint nullRtv = 0;
        D3D11Native.Ctx_OMSetRenderTargets(ctx, 1, &nullRtv, 0);
        D3D11Native.Ctx_PSSetShaderResources(ctx, 7, 1, &nullSrv);
    }

    private (BlurTarget A, BlurTarget B) GetOrCreateBlurTargets(uint format, int w, int h)
    {
        var key = (format, w, h);
        if (_blurPool.TryGetValue(key, out var pair))
        {
            return pair;
        }
        if (_blurPool.Count >= 8)
        {
            ClearBlurPool();
        }
        var created = (CreateBlurTarget(format, w, h), CreateBlurTarget(format, w, h));
        _blurPool[key] = created;
        return created;
    }

    private BlurTarget CreateBlurTarget(uint format, int w, int h)
    {
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)Math.Max(1, w),
            Height = (uint)Math.Max(1, h),
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Usage = D3D11Native.D3D11_USAGE_DEFAULT,
            BindFlags = D3D11Native.D3D11_BIND_RENDER_TARGET | D3D11Native.D3D11_BIND_SHADER_RESOURCE,
        };
        D3D11Native.Check("CreateTexture2D(blur)", D3D11Native.Device_CreateTexture2D(_dev.Device, desc, null, out nint tex));
        nint rtv = 0, srv = 0;
        try
        {
            D3D11Native.Check("CreateRTV(blur)", D3D11Native.Device_CreateRenderTargetView(_dev.Device, tex, 0, out rtv));
            D3D11Native.Check("CreateSRV(blur)", D3D11Native.Device_CreateShaderResourceView(_dev.Device, tex, null, out srv));
            return new BlurTarget { Tex = tex, Rtv = rtv, Srv = srv };
        }
        catch
        {
            D3D11Native.Release(srv);
            D3D11Native.Release(rtv);
            D3D11Native.Release(tex);
            throw;
        }
    }

    private nint CreateDynamicConstantBuffer(uint byteWidth)
    {
        uint aligned = (byteWidth + 15u) & ~15u;
        var desc = new D3D11_BUFFER_DESC
        {
            ByteWidth = aligned,
            Usage = D3D11Native.D3D11_USAGE_DYNAMIC,
            BindFlags = D3D11Native.D3D11_BIND_CONSTANT_BUFFER,
            CPUAccessFlags = D3D11Native.D3D11_CPU_ACCESS_WRITE,
        };
        D3D11Native.Check("CreateBuffer(cb)", D3D11Native.Device_CreateBuffer(_dev.Device, desc, null, out nint buf));
        return buf;
    }

    private void WriteConstantBuffer<T>(nint cb, in T value) where T : unmanaged
    {
        D3D11Native.Check("Map(cb)", D3D11Native.Ctx_Map(_dev.Context, cb, 0, D3D11Native.D3D11_MAP_WRITE_DISCARD, 0, out D3D11_MAPPED_SUBRESOURCE mapped));
        try
        {
            *(T*)mapped.pData = value;
        }
        finally
        {
            D3D11Native.Ctx_Unmap(_dev.Context, cb, 0);
        }
    }

    private void EnsureInstanceBuffer(int minCount)
    {
        if (minCount <= _instCap && _instBuf != 0) return;
        D3D11Native.Release(ref _instSrv);
        D3D11Native.Release(ref _instBuf);
        int cap = Math.Max(256, Math.Max(minCount, _instCap * 2));
        uint stride = (uint)sizeof(GpuInstance);
        var desc = new D3D11_BUFFER_DESC
        {
            ByteWidth = (uint)cap * stride,
            Usage = D3D11Native.D3D11_USAGE_DYNAMIC,
            BindFlags = D3D11Native.D3D11_BIND_SHADER_RESOURCE,
            CPUAccessFlags = D3D11Native.D3D11_CPU_ACCESS_WRITE,
            MiscFlags = D3D11Native.D3D11_RESOURCE_MISC_BUFFER_STRUCTURED,
            StructureByteStride = stride,
        };
        D3D11Native.Check("CreateBuffer(insts)", D3D11Native.Device_CreateBuffer(_dev.Device, desc, null, out _instBuf));
        var srvDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = D3D11Native.DXGI_FORMAT_UNKNOWN,
            ViewDimension = D3D11Native.D3D11_SRV_DIMENSION_BUFFEREX,
            BufferEx = new D3D11_BUFFEREX_SRV { FirstElement = 0, NumElements = (uint)cap },
        };
        D3D11Native.Check("CreateSRV(insts)", D3D11Native.Device_CreateShaderResourceView(_dev.Device, _instBuf, &srvDesc, out _instSrv));
        _instCap = cap;
    }

    private void UploadInstances(List<GpuInstance> instances)
    {
        if (instances.Count == 0) return;
        EnsureInstanceBuffer(instances.Count);
        D3D11Native.Check("Map(insts)", D3D11Native.Ctx_Map(_dev.Context, _instBuf, 0, D3D11Native.D3D11_MAP_WRITE_DISCARD, 0, out D3D11_MAPPED_SUBRESOURCE mapped));
        try
        {
            ReadOnlySpan<GpuInstance> src = CollectionsMarshal.AsSpan(instances);
            long bytes = (long)src.Length * sizeof(GpuInstance);
            fixed (GpuInstance* p = src)
            {
                Buffer.MemoryCopy(p, mapped.pData, (long)_instCap * sizeof(GpuInstance), bytes);
            }
        }
        finally
        {
            D3D11Native.Ctx_Unmap(_dev.Context, _instBuf, 0);
        }
    }

    private void EnsureStopsBuffer(int minCount)
    {
        if (minCount <= _stopsCap && _stopsBuf != 0) return;
        D3D11Native.Release(ref _stopsSrv);
        D3D11Native.Release(ref _stopsBuf);
        int cap = Math.Max(64, Math.Max(minCount, _stopsCap * 2));
        uint stride = (uint)sizeof(Vector4);
        var desc = new D3D11_BUFFER_DESC
        {
            ByteWidth = (uint)cap * stride,
            Usage = D3D11Native.D3D11_USAGE_DYNAMIC,
            BindFlags = D3D11Native.D3D11_BIND_SHADER_RESOURCE,
            CPUAccessFlags = D3D11Native.D3D11_CPU_ACCESS_WRITE,
            MiscFlags = D3D11Native.D3D11_RESOURCE_MISC_BUFFER_STRUCTURED,
            StructureByteStride = stride,
        };
        D3D11Native.Check("CreateBuffer(stops)", D3D11Native.Device_CreateBuffer(_dev.Device, desc, null, out _stopsBuf));
        var srvDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = D3D11Native.DXGI_FORMAT_UNKNOWN,
            ViewDimension = D3D11Native.D3D11_SRV_DIMENSION_BUFFEREX,
            BufferEx = new D3D11_BUFFEREX_SRV { FirstElement = 0, NumElements = (uint)cap },
        };
        D3D11Native.Check("CreateSRV(stops)", D3D11Native.Device_CreateShaderResourceView(_dev.Device, _stopsBuf, &srvDesc, out _stopsSrv));
        _stopsCap = cap;
    }

    private void UploadStops(List<Vector4> stops)
    {
        if (stops.Count == 0) return;
        EnsureStopsBuffer(stops.Count);
        D3D11Native.Check("Map(stops)", D3D11Native.Ctx_Map(_dev.Context, _stopsBuf, 0, D3D11Native.D3D11_MAP_WRITE_DISCARD, 0, out D3D11_MAPPED_SUBRESOURCE mapped));
        try
        {
            ReadOnlySpan<Vector4> src = CollectionsMarshal.AsSpan(stops);
            long bytes = (long)src.Length * sizeof(Vector4);
            fixed (Vector4* p = src)
            {
                Buffer.MemoryCopy(p, mapped.pData, (long)_stopsCap * sizeof(Vector4), bytes);
            }
        }
        finally
        {
            D3D11Native.Ctx_Unmap(_dev.Context, _stopsBuf, 0);
        }
    }

    private nint UploadAtlas(
        Atlas? atlas,
        int bpp,
        uint format,
        ref nint tex,
        ref nint srv,
        ref int w,
        ref int h,
        ref ulong gen,
        ref ulong ver,
        nint dummySrv)
    {
        if (atlas is null || atlas.W <= 0 || atlas.H <= 0 || atlas.Pix.Length < atlas.W * atlas.H * bpp)
        {
            return dummySrv;
        }
        bool sizeChanged = tex == 0 || w != atlas.W || h != atlas.H;
        if (!sizeChanged && gen == atlas.Generation() && ver == atlas.Version())
        {
            return srv;
        }

        uint stride = (uint)(atlas.W * bpp);
        if (sizeChanged)
        {
            D3D11Native.Release(ref srv);
            D3D11Native.Release(ref tex);
            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)atlas.W,
                Height = (uint)atlas.H,
                MipLevels = 1,
                ArraySize = 1,
                Format = format,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                Usage = D3D11Native.D3D11_USAGE_DEFAULT,
                BindFlags = D3D11Native.D3D11_BIND_SHADER_RESOURCE,
            };
            fixed (byte* p = atlas.Pix)
            {
                var init = new D3D11_SUBRESOURCE_DATA { pSysMem = p, SysMemPitch = stride };
                D3D11Native.Check("CreateTexture2D(atlas)", D3D11Native.Device_CreateTexture2D(_dev.Device, desc, &init, out tex));
            }
            D3D11Native.Check("CreateSRV(atlas)", D3D11Native.Device_CreateShaderResourceView(_dev.Device, tex, null, out srv));
            w = atlas.W;
            h = atlas.H;
        }
        else
        {
            (List<IntRect>? rects, bool full) = atlas.Changes(gen, ver);
            fixed (byte* p = atlas.Pix)
            {
                if (full || rects is null || rects.Count == 0)
                {
                    D3D11Native.Ctx_UpdateSubresource(_dev.Context, tex, 0, null, p, stride, 0);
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
                        if (x1 <= x0 || y1 <= y0) continue;
                        var box = new D3D11_BOX
                        {
                            Left = (uint)x0,
                            Top = (uint)y0,
                            Front = 0,
                            Right = (uint)x1,
                            Bottom = (uint)y1,
                            Back = 1,
                        };
                        byte* src = p + (y0 * atlas.W + x0) * bpp;
                        D3D11Native.Ctx_UpdateSubresource(_dev.Context, tex, 0, &box, src, stride, 0);
                    }
                }
            }
        }

        gen = atlas.Generation();
        ver = atlas.Version();
        return srv;
    }

    private nint ResolveImage(Image img)
    {
        if (img.W <= 0 || img.H <= 0) return _dev.DummyRgbaSrv;
        ulong id = img.ID();
        ulong ver = img.Version();
        if (_imageCache.TryGetValue(id, out ImageCacheEntry entry) && entry.W == img.W && entry.H == img.H && entry.Ver == ver)
        {
            return entry.Srv;
        }

        byte[]? pix = img.Pixels();
        if (pix is null || pix.Length < img.W * img.H * 4)
        {
            return entry.Srv != 0 ? entry.Srv : _dev.DummyRgbaSrv;
        }

        uint stride = (uint)(img.W * 4);
        if (entry.Tex == 0 || entry.W != img.W || entry.H != img.H)
        {
            D3D11Native.Release(entry.Srv);
            D3D11Native.Release(entry.Tex);
            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)img.W,
                Height = (uint)img.H,
                MipLevels = 1,
                ArraySize = 1,
                Format = D3D11Native.DXGI_FORMAT_R8G8B8A8_UNORM,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                Usage = D3D11Native.D3D11_USAGE_DEFAULT,
                BindFlags = D3D11Native.D3D11_BIND_SHADER_RESOURCE,
            };
            nint tex = 0, srv = 0;
            fixed (byte* p = pix)
            {
                var init = new D3D11_SUBRESOURCE_DATA { pSysMem = p, SysMemPitch = stride };
                D3D11Native.Check("CreateTexture2D(image)", D3D11Native.Device_CreateTexture2D(_dev.Device, desc, &init, out tex));
            }
            try
            {
                D3D11Native.Check("CreateSRV(image)", D3D11Native.Device_CreateShaderResourceView(_dev.Device, tex, null, out srv));
            }
            catch
            {
                D3D11Native.Release(tex);
                throw;
            }
            entry = new ImageCacheEntry { Tex = tex, Srv = srv, W = img.W, H = img.H, Ver = ver };
        }
        else
        {
            fixed (byte* p = pix)
            {
                D3D11Native.Ctx_UpdateSubresource(_dev.Context, entry.Tex, 0, null, p, stride, 0);
            }
            entry.Ver = ver;
        }

        _imageCache[id] = entry;
        img.Uploaded();
        return entry.Srv;
    }

    private void ClearBlurPool()
    {
        foreach (var (a, b) in _blurPool.Values)
        {
            D3D11Native.Release(a.Srv);
            D3D11Native.Release(a.Rtv);
            D3D11Native.Release(a.Tex);
            D3D11Native.Release(b.Srv);
            D3D11Native.Release(b.Rtv);
            D3D11Native.Release(b.Tex);
        }
        _blurPool.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ClearBlurPool();
        foreach (ImageCacheEntry entry in _imageCache.Values)
        {
            D3D11Native.Release(entry.Srv);
            D3D11Native.Release(entry.Tex);
        }
        _imageCache.Clear();

        D3D11Native.Release(ref _colorSrv);
        D3D11Native.Release(ref _colorTex);
        D3D11Native.Release(ref _maskSrv);
        D3D11Native.Release(ref _maskTex);
        D3D11Native.Release(ref _stopsSrv);
        D3D11Native.Release(ref _stopsBuf);
        D3D11Native.Release(ref _instSrv);
        D3D11Native.Release(ref _instBuf);
        D3D11Native.Release(ref _cbClear);
        D3D11Native.Release(ref _cbPass);
        D3D11Native.Release(ref _cbDraw);
    }
}
