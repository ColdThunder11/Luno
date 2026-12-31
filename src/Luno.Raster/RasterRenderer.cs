// Software CPU renderer drawing a Scene into a premultiplied BGRA RasterImage
// using the same SDF coverage and shading formulas as shader.glsl.

using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.Scene;

namespace Luno.Raster;

/// <summary>Renders a <see cref="Luno.Scene.Scene"/> into a <see cref="RasterImage"/> on the CPU.</summary>
public sealed class RasterRenderer
{
    private const int BandRows = 64;
    private readonly TranslationFolder _folder = new();

    [ThreadStatic]
    private static List<ActiveClip>? s_clipStack;

    private static List<ActiveClip> AcquireClipStack()
    {
        List<ActiveClip> stack = s_clipStack ??= new List<ActiveClip>(8);
        stack.Clear();
        return stack;
    }

    /// <summary>Band execution policy; replace with <see cref="SingleThreadExecutor.Instance"/> for single-threaded platforms (e.g. WebAssembly).</summary>
    public IRasterExecutor Executor { get; set; } = ParallelBandExecutor.Instance;

    /// <summary>Renders <paramref name="scene"/> into <paramref name="target"/> (resized if needed).
    /// When <paramref name="damage"/> is specified and the target already holds the previous frame,
    /// only pixels inside <paramref name="damage"/> are cleared and redrawn.</summary>
    public void Render(RasterImage target, Scene.Scene scene, IntRect? damage = null)
    {
        if (damage is { } dmg)
        {
            ReadOnlySpan<IntRect> single = [dmg];
            Render(target, scene, single);
        }
        else
        {
            Render(target, scene, ReadOnlySpan<IntRect>.Empty);
        }
    }

    /// <summary>
    /// Renders <paramref name="scene"/> into <paramref name="target"/> with multi-rectangle incremental damage.
    /// Each disjoint dirty rectangle is cleared and rasterized independently without touching unchanged pixels.
    /// </summary>
    public void Render(RasterImage target, Scene.Scene scene, ReadOnlySpan<IntRect> damageRects)
    {
        bool resized = target.Width != scene.Width || target.Height != scene.Height;
        if (resized)
        {
            target.Resize(scene.Width, scene.Height);
        }
        if (target.Width <= 0 || target.Height <= 0)
        {
            return;
        }

        int width = target.Width;
        int height = target.Height;
        Span<IntRect> regions = stackalloc IntRect[DamageRects.MaxNormalized];
        int regionCount;
        if (resized || damageRects.IsEmpty)
        {
            regions[0] = new IntRect(new IntPoint(0, 0), new IntPoint(width, height));
            regionCount = 1;
        }
        else
        {
            regionCount = DamageRects.NormalizeDisjoint(damageRects, width, height, regions, out _);
            if (regionCount == 0)
            {
                return;
            }
        }

        // Render nested canvases first so they have up-to-date RGBA pixels.
        scene.EachCanvas(RenderCanvas);

        Scene.Scene active = _folder.Fold(scene);

        // Restore any released image pixels once before parallel bands read them.
        bool hasBackdropEffect = false;
        foreach (Op op in active.Ops)
        {
            if (op.Kind == OpKind.Image && op.Image != null)
            {
                op.Image.Pixels();
            }
            else if (op.Kind == OpKind.Effect)
            {
                hasBackdropEffect = true;
            }
        }

        for (int r = 0; r < regionCount; r++)
        {
            IntRect reg = regions[r];
            RenderRegion(target, active, hasBackdropEffect, reg.Min.X, reg.Min.Y, reg.Max.X, reg.Max.Y);
        }
    }

    private void RenderRegion(RasterImage target, Scene.Scene active, bool hasBackdropEffect, int rx0, int ry0, int rx1, int ry1)
    {
        if (rx0 >= rx1 || ry0 >= ry1) return;

        bool regionHasBackdrop = false;
        if (hasBackdropEffect)
        {
            ReadOnlySpan<Op> checkOps = CollectionsMarshal.AsSpan(active.Ops);
            for (int i = 0; i < checkOps.Length; i++)
            {
                ref readonly Op op = ref checkOps[i];
                if (op.Kind != OpKind.Effect || op.Rect.Empty()) continue;
                Rect eb = op.Transform.Set ? op.Transform.Bounds(op.Rect) : op.Rect;
                int ex0 = (int)MathF.Floor(eb.X) - 1;
                int ey0 = (int)MathF.Floor(eb.Y) - 1;
                int ex1 = (int)MathF.Ceiling(eb.X + eb.W) + 1;
                int ey1 = (int)MathF.Ceiling(eb.Y + eb.H) + 1;
                if (ex1 > rx0 && ex0 < rx1 && ey1 > ry0 && ey0 < ry1)
                {
                    regionHasBackdrop = true;
                    break;
                }
            }
        }

        if (!regionHasBackdrop)
        {
            int regH = ry1 - ry0;
            int bandCount = (regH + BandRows - 1) / BandRows;
            IRasterExecutor exec = (rx1 - rx0) * regH < 64 * 1024 ? SingleThreadExecutor.Instance : Executor;

            exec.RunBands(bandCount, band =>
            {
                int y0 = ry0 + band * BandRows;
                int y1 = Math.Min(ry1, y0 + BandRows);
                RenderBand(target, active, rx0, y0, rx1, y1, 0, active.Ops.Count, clear: true);
            });
            return;
        }

        // Scenes with backdrop effects execute sequentially in segments separated by each backdrop effect,
        // so the blur always reads the complete pixels rendered behind it.
        ClearBand(target, active.Clear, rx0, ry0, rx1, ry1);
        List<ActiveClip> clipStack = AcquireClipStack();
        try
        {
        ReadOnlySpan<Op> ops = CollectionsMarshal.AsSpan(active.Ops);
        for (int i = 0; i < ops.Length; i++)
        {
            ref readonly Op op = ref ops[i];
            switch (op.Kind)
            {
                case OpKind.PushClip:
                    PushClip(active, clipStack, in op, rx0, ry0, rx1, ry1);
                    break;
                case OpKind.PopClip:
                    if (clipStack.Count > 0) clipStack.RemoveAt(clipStack.Count - 1);
                    break;
                case OpKind.Fill:
                    DrawFill(target, active, clipStack, in op, rx0, ry0, rx1, ry1);
                    break;
                case OpKind.Shadow:
                    DrawShadow(target, active, clipStack, in op, rx0, ry0, rx1, ry1);
                    break;
                case OpKind.Glyphs:
                    DrawGlyphs(target, active, clipStack, in op, rx0, ry0, rx1, ry1);
                    break;
                case OpKind.Image:
                    DrawImage(target, clipStack, in op, rx0, ry0, rx1, ry1);
                    break;
                case OpKind.Hole:
                    DrawHole(target, clipStack, in op, rx0, ry0, rx1, ry1);
                    break;
                case OpKind.Effect:
                    DrawBackdropBlur(target, active, clipStack, in op, rx0, ry0, rx1, ry1);
                    break;
            }
        }
        }
        finally
        {
            clipStack.Clear();
        }
    }

    private void RenderCanvas(Image canvas)
    {
        if (canvas.Scene is null || (canvas.Pix != null && canvas.PixVersion == canvas.Version()))
        {
            return;
        }
        var tmp = new RasterImage(canvas.W, canvas.H);
        Render(tmp, canvas.Scene);
        canvas.Pix = tmp.ToPremulRgba();
        canvas.PixVersion = canvas.Version();
    }

    private static void RenderBand(RasterImage target, Scene.Scene scene, int bandX0, int bandY0, int bandX1, int bandY1, int startOp, int endOp, bool clear)
    {
        if (clear)
        {
            ClearBand(target, scene.Clear, bandX0, bandY0, bandX1, bandY1);
        }

        List<ActiveClip> clipStack = AcquireClipStack();
        try
        {
        ReadOnlySpan<Op> ops = CollectionsMarshal.AsSpan(scene.Ops);
        for (int i = startOp; i < endOp; i++)
        {
            ref readonly Op op = ref ops[i];
            switch (op.Kind)
            {
                case OpKind.PushClip:
                    PushClip(scene, clipStack, in op, bandX0, bandY0, bandX1, bandY1);
                    break;
                case OpKind.PopClip:
                    if (clipStack.Count > 0)
                    {
                        clipStack.RemoveAt(clipStack.Count - 1);
                    }
                    break;
                case OpKind.Fill:
                    DrawFill(target, scene, clipStack, in op, bandX0, bandY0, bandX1, bandY1);
                    break;
                case OpKind.Shadow:
                    DrawShadow(target, scene, clipStack, in op, bandX0, bandY0, bandX1, bandY1);
                    break;
                case OpKind.Glyphs:
                    DrawGlyphs(target, scene, clipStack, in op, bandX0, bandY0, bandX1, bandY1);
                    break;
                case OpKind.Image:
                    DrawImage(target, clipStack, in op, bandX0, bandY0, bandX1, bandY1);
                    break;
                case OpKind.Hole:
                    DrawHole(target, clipStack, in op, bandX0, bandY0, bandX1, bandY1);
                    break;
            }
        }
        }
        finally
        {
            clipStack.Clear();
        }
    }

    /// <summary>Executes exact 3-pass (box-downsample + separable Gaussian H/V) backdrop blur matching shader.glsl.</summary>
    private static void DrawBackdropBlur(RasterImage target, Scene.Scene scene, List<ActiveClip> clips, in Op op, int bx0, int by0, int bx1, int by1)
    {
        if (op.Rect.Empty() || op.Start < 0 || op.Start >= scene.Effects.Count) return;
        EffectOp eop = scene.Effects[op.Start];
        if (eop.Effect?.Backdrop != true || eop.Blur <= 0.1f) return;

        int x0 = Math.Max(bx0, (int)MathF.Floor(op.Rect.X) - 1);
        int y0 = Math.Max(by0, (int)MathF.Floor(op.Rect.Y) - 1);
        int x1 = Math.Min(bx1, (int)MathF.Ceiling(op.Rect.X + op.Rect.W) + 1);
        int y1 = Math.Min(by1, (int)MathF.Ceiling(op.Rect.Y + op.Rect.H) + 1);
        if (x0 >= x1 || y0 >= y1) return;

        int frameW = target.Width, frameH = target.Height;
        int down = eop.Blur >= 12f ? 2 : 1;
        float sigma = MathF.Max(0.5f, (eop.Blur * 0.5f) / down);
        int radius = Math.Clamp((int)MathF.Ceiling(3f * sigma), 1, 24);
        int pad = radius * down + down;

        int originX = Math.Clamp((int)MathF.Floor(op.Rect.X) - pad, 0, Math.Max(0, frameW - 1));
        int originY = Math.Clamp((int)MathF.Floor(op.Rect.Y) - pad, 0, Math.Max(0, frameH - 1));
        int endX = Math.Clamp((int)MathF.Ceiling(op.Rect.X + op.Rect.W) + pad, originX + 1, Math.Max(originX + 1, frameW));
        int endY = Math.Clamp((int)MathF.Ceiling(op.Rect.Y + op.Rect.H) + pad, originY + 1, Math.Max(originY + 1, frameH));
        int texW = Math.Max(1, (endX - originX + down - 1) / down);
        int texH = Math.Max(1, (endY - originY + down - 1) / down);

        byte[] srcPix = target.Pixels;
        int srcStride = target.Stride;
        int texCount = texW * texH;

        Vector4[] bufA = ArrayPool<Vector4>.Shared.Rent(texCount);
        Vector4[] bufB = ArrayPool<Vector4>.Shared.Rent(texCount);
        try
        {
        // Pass 1: Box downsample (matching shader.glsl DOWN)
        float invDown2 = 1f / (down * down);
        for (int ty = 0; ty < texH; ty++)
        {
            int sy0 = originY + ty * down;
            for (int tx = 0; tx < texW; tx++)
            {
                int sx0 = originX + tx * down;
                Vector4 sum = Vector4.Zero;
                for (int dy = 0; dy < down; dy++)
                {
                    int py = Math.Min(sy0 + dy, frameH - 1);
                    int row = py * srcStride;
                    for (int dx = 0; dx < down; dx++)
                    {
                        int px = Math.Min(sx0 + dx, frameW - 1);
                        int off = row + px * 4;
                        sum += new Vector4(srcPix[off + 2], srcPix[off + 1], srcPix[off], srcPix[off + 3]) * (1f / 255f);
                    }
                }
                bufA[ty * texW + tx] = sum * invDown2;
            }
        }

        // Precompute exact Gaussian kernel weights (matching shader.glsl BLUR)
        Span<float> weights = stackalloc float[radius * 2 + 1];
        float wSum = 0f;
        float inv2Sig2 = 1f / (2f * sigma * sigma);
        for (int o = -radius; o <= radius; o++)
        {
            float w = MathF.Exp(-(o * o) * inv2Sig2);
            weights[o + radius] = w;
            wSum += w;
        }
        float invWSum = 1f / wSum;
        for (int i = 0; i < weights.Length; i++) weights[i] *= invWSum;

        // Pass 2: Horizontal blur
        for (int ty = 0; ty < texH; ty++)
        {
            int row = ty * texW;
            for (int tx = 0; tx < texW; tx++)
            {
                Vector4 c = Vector4.Zero;
                for (int o = -radius; o <= radius; o++)
                {
                    int qx = Math.Clamp(tx + o, 0, texW - 1);
                    c += bufA[row + qx] * weights[o + radius];
                }
                bufB[row + tx] = c;
            }
        }

        // Pass 3: Vertical blur
        for (int ty = 0; ty < texH; ty++)
        {
            int row = ty * texW;
            for (int tx = 0; tx < texW; tx++)
            {
                Vector4 c = Vector4.Zero;
                for (int o = -radius; o <= radius; o++)
                {
                    int qy = Math.Clamp(ty + o, 0, texH - 1);
                    c += bufB[qy * texW + tx] * weights[o + radius];
                }
                bufA[row + tx] = c;
            }
        }

        // Composite blurred backdrop onto target masked by rounded-rect SDF and clip stack
        Vector4 radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous);
        float opAlpha = op.Opacity == 0f ? 1f : Math.Clamp(op.Opacity, 0f, 1f);
        float invDown = 1f / down;

        Affine identity = default;
        for (int y = y0; y < y1; y++)
        {
            float py = y + 0.5f;
            float v = (py - originY) * invDown - 0.5f;
            int iv0 = (int)MathF.Floor(v);
            float fy = v - iv0;
            int cy0 = Math.Clamp(iv0, 0, texH - 1);
            int cy1 = Math.Clamp(iv0 + 1, 0, texH - 1);
            int rowOff = y * srcStride;

            for (int x = x0; x < x1; x++)
            {
                float px = x + 0.5f;
                float cov = SdfMath.LocalCoverage(px, py, px, py, op.Rect, radii, false, in identity);
                if (cov <= 0f) continue;
                float clipCov = EvalClips(clips, px, py);
                cov *= clipCov * opAlpha;
                if (cov <= 0f) continue;

                float u = (px - originX) * invDown - 0.5f;
                int iu0 = (int)MathF.Floor(u);
                float fx = u - iu0;
                int cx0 = Math.Clamp(iu0, 0, texW - 1);
                int cx1 = Math.Clamp(iu0 + 1, 0, texW - 1);

                Vector4 top = Vector4.Lerp(bufA[cy0 * texW + cx0], bufA[cy0 * texW + cx1], fx);
                Vector4 bot = Vector4.Lerp(bufA[cy1 * texW + cx0], bufA[cy1 * texW + cx1], fx);
                Vector4 sampled = Vector4.Lerp(top, bot, fy);

                BlendOver(srcPix, rowOff + x * 4, sampled * cov);
            }
        }
        }
        finally
        {
            ArrayPool<Vector4>.Shared.Return(bufB);
            ArrayPool<Vector4>.Shared.Return(bufA);
        }
    }

    private static void ClearBand(RasterImage target, Color clear, int x0, int y0, int x1, int y1)
    {
        int spanPixels = x1 - x0;
        if (spanPixels <= 0 || y0 >= y1) return;

        Vector4 pm = clear.Premul(1f);
        byte r = ToByte(pm.X);
        byte g = ToByte(pm.Y);
        byte b = ToByte(pm.Z);
        byte a = ToByte(pm.W);
        byte[] pix = target.Pixels;
        int stride = target.Stride;

        if (BitConverter.IsLittleEndian)
        {
            uint packed = (uint)b | ((uint)g << 8) | ((uint)r << 16) | ((uint)a << 24);
            int spanBytes = spanPixels * 4;
            for (int y = y0; y < y1; y++)
            {
                MemoryMarshal.Cast<byte, uint>(pix.AsSpan(y * stride + x0 * 4, spanBytes)).Fill(packed);
            }
            return;
        }

        for (int y = y0; y < y1; y++)
        {
            int row = y * stride + x0 * 4;
            for (int x = x0; x < x1; x++)
            {
                pix[row] = b;
                pix[row + 1] = g;
                pix[row + 2] = r;
                pix[row + 3] = a;
                row += 4;
            }
        }
    }

    private static void PushClip(Scene.Scene scene, List<ActiveClip> stack, in Op op, int bx0, int by0, int bx1, int by1)
    {
        ClipShape shape = Scene.Scene.ClipShapeOf(in op, scene.Stops);
        Rect worldBounds = shape.Transform.Bounds(shape.Rect);
        int x0 = Math.Max(bx0, (int)MathF.Floor(worldBounds.X));
        int y0 = Math.Max(by0, (int)MathF.Floor(worldBounds.Y));
        int x1 = Math.Min(bx1, (int)MathF.Ceiling(worldBounds.X + worldBounds.W));
        int y1 = Math.Min(by1, (int)MathF.Ceiling(worldBounds.Y + worldBounds.H));
        if (stack.Count > 0)
        {
            ActiveClip parent = stack[^1];
            x0 = Math.Max(x0, parent.X0);
            y0 = Math.Max(y0, parent.Y0);
            x1 = Math.Min(x1, parent.X1);
            y1 = Math.Min(y1, parent.Y1);
        }

        Vector4 radii = Scene.Scene.Corners(shape.Rect, shape.Radii, shape.Continuous);
        Affine inv = default;
        bool valid = true;
        if (shape.Transform.Set)
        {
            (inv, valid) = shape.Transform.Inverse();
        }
        if (!valid)
        {
            x1 = x0;
            y1 = y0;
        }
        stack.Add(new ActiveClip(shape.Rect, radii, shape.Transform, inv, x0, y0, x1, y1));
    }

    private static bool TryComputeBounds(
        List<ActiveClip> clips, Rect localRect, float expand, Affine transform,
        int bx0, int by0, int bx1, int by1,
        out int x0, out int y0, out int x1, out int y1, out Affine inv)
    {
        inv = default;
        if (transform.Set)
        {
            (inv, bool ok) = transform.Inverse();
            if (!ok)
            {
                x0 = y0 = x1 = y1 = 0;
                return false;
            }
        }

        Rect expanded = new(localRect.X - expand, localRect.Y - expand, localRect.W + 2f * expand, localRect.H + 2f * expand);
        Rect world = transform.Bounds(expanded);
        x0 = Math.Max(bx0, (int)MathF.Floor(world.X));
        y0 = Math.Max(by0, (int)MathF.Floor(world.Y));
        x1 = Math.Min(bx1, (int)MathF.Ceiling(world.X + world.W));
        y1 = Math.Min(by1, (int)MathF.Ceiling(world.Y + world.H));

        if (clips.Count > 0)
        {
            ActiveClip c = clips[^1];
            x0 = Math.Max(x0, c.X0);
            y0 = Math.Max(y0, c.Y0);
            x1 = Math.Min(x1, c.X1);
            y1 = Math.Min(y1, c.Y1);
        }
        return x0 < x1 && y0 < y1;
    }

    private static float EvalClips(List<ActiveClip> clips, float fx, float fy)
    {
        float cov = 1f;
        for (int i = 0; i < clips.Count && cov > 0f; i++)
        {
            ActiveClip c = clips[i];
            if (!c.Transform.Set)
            {
                cov *= SdfMath.RectCoverage(fx, fy, c.Rect, c.Radii);
            }
            else
            {
                if (c.Inverse.W(fx, fy) <= 1e-6f)
                {
                    return 0f;
                }
                Affine cInv = c.Inverse;
                (float lx, float ly) = cInv.Point(fx, fy);
                cov *= SdfMath.LocalCoverage(fx, fy, lx, ly, c.Rect, c.Radii, transformed: true, in cInv);
            }
        }
        return cov;
    }

    private static void DrawFill(
        RasterImage target, Scene.Scene scene, List<ActiveClip> clips, in Op op,
        int bx0, int by0, int bx1, int by1)
    {
        if (op.Rect.Empty())
        {
            return;
        }
        if (!TryComputeBounds(clips, op.Rect, 1.5f, op.Transform, bx0, by0, bx1, by1,
                out int x0, out int y0, out int x1, out int y1, out Affine inv))
        {
            return;
        }

        Vector4 radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous);
        Vector4 bw = op.BorderColor.A == 0 ? Vector4.Zero : op.Border;
        bool hasBorder = Scene.Scene.HasBorder(bw);
        Rect innerRect = default;
        Vector4 innerRadii = Vector4.Zero;
        if (hasBorder)
        {
            (innerRect, innerRadii) = Scene.Scene.InnerRadii(op.Rect, radii, bw);
        }

        Vector4 c1 = SdfMath.Straight(op.Color);
        Vector4 c2 = SdfMath.Straight(op.Color2);
        Vector4 bc = SdfMath.Straight(op.BorderColor);
        float opacity = op.Opacity == 0f ? 1f : op.Opacity;
        ReadOnlySpan<Stop> stops = GetStops(scene, in op);
        bool transformed = op.Transform.Set;
        bool hasClips = clips.Count > 0;

        byte[] pix = target.Pixels;
        int stride = target.Stride;

        // Fast path for non-transformed solid fills without borders: compute the strict interior
        // box where both op SDF and all active clips are guaranteed 1.0 coverage, and fill/blend it
        // directly without per-pixel SDF evaluation while keeping border/corner pixels exact.
        if (!transformed && op.Paint == Paint.Solid && !op.BorderPaint && !hasBorder)
        {
            Vector4 solidSrc = SdfMath.Premul(c1) * opacity;
            if (solidSrc.W <= 0f) return;

            bool hasInterior = TryComputeInteriorBox(op.Rect, radii, clips, x0, y0, x1, y1,
                out int inX0, out int inY0, out int inX1, out int inY1);
            bool opaqueFast = BitConverter.IsLittleEndian && solidSrc.W >= 0.9999f;
            uint packedOpaque = opaqueFast
                ? (uint)ToByte(solidSrc.Z) | ((uint)ToByte(solidSrc.Y) << 8) | ((uint)ToByte(solidSrc.X) << 16) | ((uint)ToByte(solidSrc.W) << 24)
                : 0u;

            for (int y = y0; y < y1; y++)
            {
                float fy = y + 0.5f;
                int rowBase = y * stride;
                if (hasInterior && y >= inY0 && y < inY1)
                {
                    int row = rowBase + x0 * 4;
                    for (int x = x0; x < inX0; x++)
                    {
                        float fx = x + 0.5f;
                        float outer = SdfMath.RectCoverage(fx, fy, op.Rect, radii);
                        if (outer > 0f)
                        {
                            float cov = hasClips ? outer * EvalClips(clips, fx, fy) : outer;
                            if (cov > 0f) BlendOver(pix, row, solidSrc * cov);
                        }
                        row += 4;
                    }

                    int interiorPixels = inX1 - inX0;
                    if (opaqueFast)
                    {
                        MemoryMarshal.Cast<byte, uint>(pix.AsSpan(rowBase + inX0 * 4, interiorPixels * 4)).Fill(packedOpaque);
                    }
                    else
                    {
                        row = rowBase + inX0 * 4;
                        for (int x = inX0; x < inX1; x++)
                        {
                            BlendOver(pix, row, solidSrc);
                            row += 4;
                        }
                    }

                    row = rowBase + inX1 * 4;
                    for (int x = inX1; x < x1; x++)
                    {
                        float fx = x + 0.5f;
                        float outer = SdfMath.RectCoverage(fx, fy, op.Rect, radii);
                        if (outer > 0f)
                        {
                            float cov = hasClips ? outer * EvalClips(clips, fx, fy) : outer;
                            if (cov > 0f) BlendOver(pix, row, solidSrc * cov);
                        }
                        row += 4;
                    }
                }
                else
                {
                    int row = rowBase + x0 * 4;
                    for (int x = x0; x < x1; x++)
                    {
                        float fx = x + 0.5f;
                        float outer = SdfMath.RectCoverage(fx, fy, op.Rect, radii);
                        if (outer > 0f)
                        {
                            float cov = hasClips ? outer * EvalClips(clips, fx, fy) : outer;
                            if (cov > 0f) BlendOver(pix, row, solidSrc * cov);
                        }
                        row += 4;
                    }
                }
            }
            return;
        }

        for (int y = y0; y < y1; y++)
        {
            float fy = y + 0.5f;
            int row = y * stride + x0 * 4;
            for (int x = x0; x < x1; x++)
            {
                float fx = x + 0.5f;
                float lx = fx, ly = fy;
                if (transformed)
                {
                    if (inv.W(fx, fy) <= 1e-6f) { row += 4; continue; }
                    (lx, ly) = inv.Point(fx, fy);
                }

                float outer = SdfMath.LocalCoverage(fx, fy, lx, ly, op.Rect, radii, transformed, in inv);
                if (outer <= 0f) { row += 4; continue; }

                Vector4 pc = SdfMath.EvalPaint(lx, ly, op.Paint, op.Rect, c1, c2, op.Gradient, stops);
                Vector4 res = (op.BorderPaint ? SdfMath.Premul(c1) : pc) * outer;

                if (hasBorder)
                {
                    float innerCov = !innerRect.Empty()
                        ? SdfMath.LocalCoverage(fx, fy, lx, ly, innerRect, innerRadii, transformed, in inv)
                        : 0f;
                    float borderCov = SdfMath.Clamp01(outer - innerCov);
                    if (op.Dashed && borderCov > 0f)
                    {
                        borderCov *= SdfMath.Dash(lx, ly, op.Rect, bw);
                    }
                    if (borderCov > 0f)
                    {
                        Vector4 b = (op.BorderPaint
                            ? pc * SdfMath.Premul(bc)
                            : SdfMath.Premul(bc)) * borderCov;
                        res = b + res * (1f - b.W);
                    }
                }

                float mult = opacity;
                if (hasClips)
                {
                    mult *= EvalClips(clips, fx, fy);
                }
                if (mult > 0f)
                {
                    BlendOver(pix, row, res * mult);
                }
                row += 4;
            }
        }
    }

    private static void DrawShadow(
        RasterImage target, Scene.Scene scene, List<ActiveClip> clips, in Op op,
        int bx0, int by0, int bx1, int by1)
    {
        float sigma = op.Blur * 0.5f;
        if (sigma < 0.5f) sigma = 0f;
        float opacity = op.Opacity == 0f ? 1f : op.Opacity;
        Vector4 color = SdfMath.Premul(SdfMath.Straight(op.Color));
        bool transformed = op.Transform.Set;
        bool hasClips = clips.Count > 0;
        byte[] pix = target.Pixels;
        int stride = target.Stride;

        if (op.Inset)
        {
            if (op.Cast.Empty()) return;
            if (!TryComputeBounds(clips, op.Cast, 1.5f, op.Transform, bx0, by0, bx1, by1,
                    out int ix0, out int iy0, out int ix1, out int iy1, out Affine inv))
            {
                return;
            }
            Vector4 castRadii = Scene.Scene.Corners(op.Cast, op.CastRadii, op.Continuous);
            Vector4 holeRadii = !op.Rect.Empty() ? Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous) : Vector4.Zero;

            for (int y = iy0; y < iy1; y++)
            {
                float fy = y + 0.5f;
                int row = y * stride + ix0 * 4;
                for (int x = ix0; x < ix1; x++)
                {
                    float fx = x + 0.5f;
                    float lx = fx, ly = fy;
                    if (transformed)
                    {
                        if (inv.W(fx, fy) <= 1e-6f) { row += 4; continue; }
                        (lx, ly) = inv.Point(fx, fy);
                    }
                    float box = SdfMath.LocalCoverage(fx, fy, lx, ly, op.Cast, castRadii, transformed, in inv);
                    if (box <= 0f) { row += 4; continue; }
                    float hole = 0f;
                    if (!op.Rect.Empty())
                    {
                        hole = sigma > 0f
                            ? SdfMath.BoxShadow(lx, ly, op.Rect, sigma, holeRadii)
                            : SdfMath.LocalCoverage(fx, fy, lx, ly, op.Rect, holeRadii, transformed, in inv);
                    }
                    float cov = box * (1f - hole) * opacity;
                    if (hasClips && cov > 0f) cov *= EvalClips(clips, fx, fy);
                    if (cov > 0f) BlendOver(pix, row, color * cov);
                    row += 4;
                }
            }
            return;
        }

        if (op.Rect.Empty()) return;
        float expand = 3f * sigma + 1.5f;
        if (!TryComputeBounds(clips, op.Rect, expand, op.Transform, bx0, by0, bx1, by1,
                out int x0, out int y0, out int x1, out int y1, out Affine oinv))
        {
            return;
        }
        Vector4 radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous);
        bool hasCast = !op.Cast.Empty();
        Vector4 cRadii = hasCast ? Scene.Scene.Corners(op.Cast, op.CastRadii, op.Continuous) : Vector4.Zero;

        for (int y = y0; y < y1; y++)
        {
            float fy = y + 0.5f;
            int row = y * stride + x0 * 4;
            for (int x = x0; x < x1; x++)
            {
                float fx = x + 0.5f;
                float lx = fx, ly = fy;
                if (transformed)
                {
                    if (oinv.W(fx, fy) <= 1e-6f) { row += 4; continue; }
                    (lx, ly) = oinv.Point(fx, fy);
                }
                float s = sigma > 0f
                    ? SdfMath.BoxShadow(lx, ly, op.Rect, sigma, radii)
                    : SdfMath.LocalCoverage(fx, fy, lx, ly, op.Rect, radii, transformed, in oinv);
                if (s <= 0f) { row += 4; continue; }
                if (hasCast)
                {
                    s *= 1f - SdfMath.LocalCoverage(fx, fy, lx, ly, op.Cast, cRadii, transformed, in oinv);
                }
                float cov = s * opacity;
                if (hasClips && cov > 0f) cov *= EvalClips(clips, fx, fy);
                if (cov > 0f) BlendOver(pix, row, color * cov);
                row += 4;
            }
        }
    }

    private static void DrawGlyphs(
        RasterImage target, Scene.Scene scene, List<ActiveClip> clips, in Op op,
        int bx0, int by0, int bx1, int by1)
    {
        bool hasGrad = op.Paint == Paint.Linear || op.Paint == Paint.Oklab || op.Paint.HasStops();
        Vector4 gc1 = hasGrad ? SdfMath.Straight(op.Color) : default;
        Vector4 gc2 = hasGrad ? SdfMath.Straight(op.Color2) : default;
        ReadOnlySpan<Stop> stops = hasGrad ? GetStops(scene, in op) : ReadOnlySpan<Stop>.Empty;
        float opOpacity = op.Opacity == 0f ? 1f : op.Opacity;

        ReadOnlySpan<Glyph> glyphs = CollectionsMarshal.AsSpan(scene.Glyphs);
        int start = Math.Max(0, op.Start);
        int end = Math.Min(glyphs.Length, op.End);
        byte[] pix = target.Pixels;
        int stride = target.Stride;
        bool hasClips = clips.Count > 0;

        for (int gi = start; gi < end; gi++)
        {
            ref readonly Glyph g = ref glyphs[gi];
            if (g.UW == 0 || g.VH == 0) continue;

            Atlas? atlas = g.Colored || g.Subpixel ? scene.ColorAtlas : scene.MaskAtlas;
            if (atlas is null || atlas.Pix.Length == 0) continue;

            Rect rect = new(MathF.Round(g.X), MathF.Round(g.Y), g.UW, g.VH);
            Affine transform = g.Transform.Set ? op.Transform.Mul(g.Transform) : op.Transform;
            if (!TryComputeBounds(clips, rect, 1f, transform, bx0, by0, bx1, by1,
                    out int x0, out int y0, out int x1, out int y1, out Affine inv))
            {
                continue;
            }

            Vector4 glyphColor = SdfMath.Straight(g.Color);
            float boost = g.Thin ? Scene.Scene.ThinBoost : 0f;
            float contrast = g.Subpixel ? scene.Text.SubpixelContrast : scene.Text.Contrast;
            Vector4 gamma = scene.Text.GammaRatios;
            bool transformed = transform.Set;

            for (int y = y0; y < y1; y++)
            {
                float fy = y + 0.5f;
                int row = y * stride + x0 * 4;
                for (int x = x0; x < x1; x++)
                {
                    float fx = x + 0.5f;
                    float lx = fx, ly = fy;
                    if (transformed)
                    {
                        if (inv.W(fx, fy) <= 1e-6f) { row += 4; continue; }
                        (lx, ly) = inv.Point(fx, fy);
                    }
                    int ax = (int)MathF.Floor(lx - rect.X);
                    int ay = (int)MathF.Floor(ly - rect.Y);
                    if (ax < 0 || ay < 0 || ax >= g.UW || ay >= g.VH) { row += 4; continue; }

                    int tx = g.U + ax;
                    int ty = g.V + ay;
                    if (tx < 0 || ty < 0 || tx >= atlas.W || ty >= atlas.H) { row += 4; continue; }

                    float clipCov = hasClips ? EvalClips(clips, fx, fy) : 1f;
                    if (clipCov <= 0f) { row += 4; continue; }

                    if (g.Colored)
                    {
                        int off = (ty * atlas.W + tx) * 4;
                        Vector4 sample = new(
                            atlas.Pix[off] / 255f,
                            atlas.Pix[off + 1] / 255f,
                            atlas.Pix[off + 2] / 255f,
                            atlas.Pix[off + 3] / 255f);
                        BlendOver(pix, row, sample * (glyphColor.W * opOpacity * clipCov));
                    }
                    else if (g.Subpixel)
                    {
                        int off = (ty * atlas.W + tx) * 4;
                        Vector3 raw = new(atlas.Pix[off] / 255f, atlas.Pix[off + 1] / 255f, atlas.Pix[off + 2] / 255f);
                        Vector4 c = hasGrad
                            ? SdfMath.EvalPaint(lx, ly, op.Paint, rect, gc1, gc2, op.Gradient, stops) * opOpacity
                            : SdfMath.Premul(glyphColor) * opOpacity;
                        Vector3 straight = c.W > 0f ? new Vector3(c.X, c.Y, c.Z) / c.W : Vector3.Zero;
                        Vector3 sc = Scene.Scene.SubpixelCoverage(raw, straight, contrast, boost, gamma);
                        Vector3 w = sc * (c.W * clipCov);
                        float wa = (w.X + w.Y + w.Z) / 3f;
                        BlendDual(pix, row, new Vector4(straight * w, wa), new Vector4(w, wa));
                    }
                    else
                    {
                        float raw = atlas.Pix[ty * atlas.W + tx] / 255f;
                        if (raw <= 0f) { row += 4; continue; }
                        Vector4 c = hasGrad
                            ? SdfMath.EvalPaint(lx, ly, op.Paint, rect, gc1, gc2, op.Gradient, stops) * opOpacity
                            : SdfMath.Premul(glyphColor) * opOpacity;
                        Vector3 straight = c.W > 0f ? new Vector3(c.X, c.Y, c.Z) / c.W : Vector3.Zero;
                        float cov = Scene.Scene.TextCoverage(raw, straight, contrast, boost, gamma) * clipCov;
                        BlendOver(pix, row, c * cov);
                    }
                    row += 4;
                }
            }
        }
    }

    private static void DrawImage(
        RasterImage target, List<ActiveClip> clips, in Op op,
        int bx0, int by0, int bx1, int by1)
    {
        Image? img = op.Image;
        if (img is null || img.Pix is null || img.W <= 0 || img.H <= 0 || op.Rect.Empty())
        {
            return;
        }
        if (!TryComputeBounds(clips, op.Rect, 1.5f, op.Transform, bx0, by0, bx1, by1,
                out int x0, out int y0, out int x1, out int y1, out Affine inv))
        {
            return;
        }

        Rect src = op.Src;
        if (src.W == 0 && src.H == 0)
        {
            src = new Rect(0, 0, img.W, img.H);
        }
        Vector4 radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous);
        Vector4 tint = op.Color == default ? Vector4.One : SdfMath.Straight(op.Color);
        float opacity = op.Opacity == 0f ? 1f : op.Opacity;
        bool transformed = op.Transform.Set;
        bool hasClips = clips.Count > 0;
        byte[] pix = target.Pixels;
        int stride = target.Stride;

        for (int y = y0; y < y1; y++)
        {
            float fy = y + 0.5f;
            int row = y * stride + x0 * 4;
            for (int x = x0; x < x1; x++)
            {
                float fx = x + 0.5f;
                float lx = fx, ly = fy;
                if (transformed)
                {
                    if (inv.W(fx, fy) <= 1e-6f) { row += 4; continue; }
                    (lx, ly) = inv.Point(fx, fy);
                }

                float shapeCov = SdfMath.LocalCoverage(fx, fy, lx, ly, op.Rect, radii, transformed, in inv);
                if (shapeCov <= 0f) { row += 4; continue; }

                float u = (lx - op.Rect.X) / op.Rect.W;
                float v = (ly - op.Rect.Y) / op.Rect.H;
                float sx = src.X + u * src.W;
                float sy = src.Y + v * src.H;

                Vector4 sample = SampleRgba(img, sx, sy, op.Pixelated);
                if (op.Grayscale)
                {
                    float lum = 0.2126f * sample.X + 0.7152f * sample.Y + 0.0722f * sample.Z;
                    sample = new Vector4(lum, lum, lum, sample.W);
                }

                // Tint premultiplied sample by straight tint color (matching shader.glsl tint()).
                Vector4 tinted = new(
                    sample.X * tint.X * tint.W,
                    sample.Y * tint.Y * tint.W,
                    sample.Z * tint.Z * tint.W,
                    sample.W * tint.W);

                float cov = shapeCov * opacity;
                if (hasClips) cov *= EvalClips(clips, fx, fy);
                if (cov > 0f)
                {
                    BlendOver(pix, row, tinted * cov);
                }
                row += 4;
            }
        }
    }

    private static void DrawHole(
        RasterImage target, List<ActiveClip> clips, in Op op,
        int bx0, int by0, int bx1, int by1)
    {
        if (op.Rect.Empty()) return;
        if (!TryComputeBounds(clips, op.Rect, 1.5f, op.Transform, bx0, by0, bx1, by1,
                out int x0, out int y0, out int x1, out int y1, out Affine inv))
        {
            return;
        }

        Vector4 radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous);
        float opacity = op.Opacity == 0f ? 1f : op.Opacity;
        bool transformed = op.Transform.Set;
        bool hasClips = clips.Count > 0;
        byte[] pix = target.Pixels;
        int stride = target.Stride;

        for (int y = y0; y < y1; y++)
        {
            float fy = y + 0.5f;
            int row = y * stride + x0 * 4;
            for (int x = x0; x < x1; x++)
            {
                float fx = x + 0.5f;
                float lx = fx, ly = fy;
                if (transformed)
                {
                    if (inv.W(fx, fy) <= 1e-6f) { row += 4; continue; }
                    (lx, ly) = inv.Point(fx, fy);
                }
                float cov = SdfMath.LocalCoverage(fx, fy, lx, ly, op.Rect, radii, transformed, in inv) * opacity;
                if (hasClips && cov > 0f) cov *= EvalClips(clips, fx, fy);
                if (cov > 0f)
                {
                    float keep = 1f - SdfMath.Clamp01(cov);
                    pix[row] = ToByte(pix[row] / 255f * keep);
                    pix[row + 1] = ToByte(pix[row + 1] / 255f * keep);
                    pix[row + 2] = ToByte(pix[row + 2] / 255f * keep);
                    pix[row + 3] = ToByte(pix[row + 3] / 255f * keep);
                }
                row += 4;
            }
        }
    }

    private static Vector4 SampleRgba(Image img, float x, float y, bool nearest)
    {
        byte[] pix = img.Pix!;
        int w = img.W, h = img.H;
        if (nearest)
        {
            int ix = Math.Clamp((int)MathF.Floor(x), 0, w - 1);
            int iy = Math.Clamp((int)MathF.Floor(y), 0, h - 1);
            return ReadPixel(pix, w, ix, iy);
        }

        float fx = x - 0.5f;
        float fy = y - 0.5f;
        int x0 = (int)MathF.Floor(fx);
        int y0 = (int)MathF.Floor(fy);
        float tx = fx - x0;
        float ty = fy - y0;

        int cx0 = Math.Clamp(x0, 0, w - 1);
        int cx1 = Math.Clamp(x0 + 1, 0, w - 1);
        int cy0 = Math.Clamp(y0, 0, h - 1);
        int cy1 = Math.Clamp(y0 + 1, 0, h - 1);

        Vector4 c00 = ReadPixel(pix, w, cx0, cy0);
        Vector4 c10 = ReadPixel(pix, w, cx1, cy0);
        Vector4 c01 = ReadPixel(pix, w, cx0, cy1);
        Vector4 c11 = ReadPixel(pix, w, cx1, cy1);

        return Vector4.Lerp(Vector4.Lerp(c00, c10, tx), Vector4.Lerp(c01, c11, tx), ty);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 ReadPixel(byte[] pix, int width, int x, int y)
    {
        int i = (y * width + x) * 4;
        return new Vector4(pix[i] / 255f, pix[i + 1] / 255f, pix[i + 2] / 255f, pix[i + 3] / 255f);
    }

    private static ReadOnlySpan<Stop> GetStops(Scene.Scene scene, in Op op)
    {
        if (!op.Paint.HasStops())
        {
            return ReadOnlySpan<Stop>.Empty;
        }
        int a = op.Stops.X, b = op.Stops.Y;
        if (a < 0 || b > scene.Stops.Count || a >= b)
        {
            return ReadOnlySpan<Stop>.Empty;
        }
        return CollectionsMarshal.AsSpan(scene.Stops).Slice(a, Math.Min(b - a, Scene.Scene.MaxStops));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void BlendOver(byte[] pix, int row, Vector4 src)
    {
        float invA = 1f - SdfMath.Clamp01(src.W);
        float db = pix[row] / 255f;
        float dg = pix[row + 1] / 255f;
        float dr = pix[row + 2] / 255f;
        float da = pix[row + 3] / 255f;

        pix[row] = ToByte(src.Z + db * invA);
        pix[row + 1] = ToByte(src.Y + dg * invA);
        pix[row + 2] = ToByte(src.X + dr * invA);
        pix[row + 3] = ToByte(src.W + da * invA);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void BlendDual(byte[] pix, int row, Vector4 src, Vector4 alpha)
    {
        float db = pix[row] / 255f;
        float dg = pix[row + 1] / 255f;
        float dr = pix[row + 2] / 255f;
        float da = pix[row + 3] / 255f;

        pix[row] = ToByte(src.Z + db * (1f - SdfMath.Clamp01(alpha.Z)));
        pix[row + 1] = ToByte(src.Y + dg * (1f - SdfMath.Clamp01(alpha.Y)));
        pix[row + 2] = ToByte(src.X + dr * (1f - SdfMath.Clamp01(alpha.X)));
        pix[row + 3] = ToByte(src.W + da * (1f - SdfMath.Clamp01(alpha.W)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryComputeInteriorBox(
        Rect rect, Vector4 radii, List<ActiveClip> clips,
        int x0, int y0, int x1, int y1,
        out int inX0, out int inY0, out int inX1, out int inY1)
    {
        float maxR = MathF.Max(MathF.Max(MathF.Abs(radii.X), MathF.Abs(radii.Y)),
                               MathF.Max(MathF.Abs(radii.Z), MathF.Abs(radii.W)));
        // Continuous corners curve slightly further inward (~1.53x nominal radius); add conservative margin.
        float inset = maxR > 0f ? (maxR * 1.6f + 1.5f) : 1.0f;
        inX0 = Math.Max(x0, (int)MathF.Ceiling(rect.X + inset));
        inY0 = Math.Max(y0, (int)MathF.Ceiling(rect.Y + inset));
        inX1 = Math.Min(x1, (int)MathF.Floor(rect.X + rect.W - inset));
        inY1 = Math.Min(y1, (int)MathF.Floor(rect.Y + rect.H - inset));

        for (int i = 0; i < clips.Count && inX0 < inX1 && inY0 < inY1; i++)
        {
            ActiveClip c = clips[i];
            if (c.Transform.Set)
            {
                inX0 = inX1 = inY0 = inY1 = 0;
                return false;
            }
            float cr = MathF.Max(MathF.Max(MathF.Abs(c.Radii.X), MathF.Abs(c.Radii.Y)),
                                 MathF.Max(MathF.Abs(c.Radii.Z), MathF.Abs(c.Radii.W)));
            float cInset = cr > 0f ? (cr * 1.6f + 1.5f) : 1.0f;
            inX0 = Math.Max(inX0, (int)MathF.Ceiling(c.Rect.X + cInset));
            inY0 = Math.Max(inY0, (int)MathF.Ceiling(c.Rect.Y + cInset));
            inX1 = Math.Min(inX1, (int)MathF.Floor(c.Rect.X + c.Rect.W - cInset));
            inY1 = Math.Min(inY1, (int)MathF.Floor(c.Rect.Y + c.Rect.H - cInset));
        }

        return inX0 < inX1 && inY0 < inY1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

    private readonly record struct ActiveClip(Rect Rect, Vector4 Radii, Affine Transform, Affine Inverse, int X0, int Y0, int X1, int Y1);
}
