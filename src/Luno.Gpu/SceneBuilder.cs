// Turns a retained Scene into GPU instances, gradient stops, and draw batches,
// reusing its buffers from frame to frame.

using System.Numerics;
using System.Runtime.InteropServices;
using Luno.Core;
using Luno.Scene;

namespace Luno.Gpu;

/// <summary>Converts a <see cref="Luno.Scene.Scene"/> into instanced quads, stops, and batches.</summary>
public sealed class SceneBuilder
{
    private static readonly Rect UnboundedClip = new(-1e6f, -1e6f, 2e6f, 2e6f);

    private readonly TranslationFolder _folder = new();
    private readonly List<ClipEntry> _clipStack = [];
    private readonly List<Scissor> _damageScissors = [];
    private Scissor _damageUnion;
    private bool _hasDamageFilter;

    public List<GpuInstance> Instances { get; } = [];
    public List<Batch> Batches { get; } = [];

    /// <summary>Gradient stops packed as two Vector4s per stop: straight RGBA, then (At, Oklab.L, Oklab.a, Oklab.b).</summary>
    public List<Vector4> Stops { get; } = [];

    /// <summary>When true, disables TranslationFolder optimization (useful for tests).</summary>
    public bool DisableTranslationFolding { get; set; }

    /// <summary>Builds instances and batches from <paramref name="scene"/>.
    /// <paramref name="resolveImage"/> maps a <see cref="Image"/> to a backend texture handle (0 to skip).</summary>
    public Scene.Scene Build(Scene.Scene scene, Func<Image, nint>? resolveImage = null) =>
        Build(scene, resolveImage, ReadOnlySpan<IntRect>.Empty);

    /// <summary>
    /// Builds instances and batches from <paramref name="scene"/>, culling primitives and glyphs that do not
    /// intersect <paramref name="damageRects"/> when non-empty (reducing instance packing, GPU upload, and vertex shading).
    /// </summary>
    public Scene.Scene Build(Scene.Scene scene, Func<Image, nint>? resolveImage, ReadOnlySpan<IntRect> damageRects)
    {
        Scene.Scene active = DisableTranslationFolding ? scene : _folder.Fold(scene);

        Instances.Clear();
        Batches.Clear();
        Stops.Clear();
        _clipStack.Clear();
        _damageScissors.Clear();
        _hasDamageFilter = false;
        _damageUnion = default;

        var frameBounds = new Rect(0, 0, active.Width, active.Height);
        var frameScissor = new Scissor(0, 0, active.Width, active.Height);
        _clipStack.Add(new ClipEntry(UnboundedClip, Vector4.Zero, frameBounds, frameScissor, HasRoundedOrTransformed: false, OwnTransformed: false, MaxCornerReach: 0f));

        if (!damageRects.IsEmpty && active.Width > 0 && active.Height > 0)
        {
            Span<IntRect> norm = stackalloc IntRect[DamageRects.MaxNormalized];
            int count = DamageRects.NormalizeDisjoint(damageRects, active.Width, active.Height, norm, out bool coversFull);
            if (!coversFull)
            {
                if (count == 0)
                {
                    return active; // All damage outside viewport: emit 0 instances and 0 batches
                }
                int uMinX = int.MaxValue, uMinY = int.MaxValue, uMaxX = int.MinValue, uMaxY = int.MinValue;
                for (int i = 0; i < count; i++)
                {
                    IntRect r = norm[i];
                    _damageScissors.Add(new Scissor(r.Min.X, r.Min.Y, r.Max.X, r.Max.Y));
                    if (r.Min.X < uMinX) uMinX = r.Min.X;
                    if (r.Min.Y < uMinY) uMinY = r.Min.Y;
                    if (r.Max.X > uMaxX) uMaxX = r.Max.X;
                    if (r.Max.Y > uMaxY) uMaxY = r.Max.Y;
                }
                _damageUnion = new Scissor(uMinX, uMinY, uMaxX, uMaxY);
                _hasDamageFilter = true;
            }
        }

        ReadOnlySpan<Op> ops = CollectionsMarshal.AsSpan(active.Ops);
        int culledClipDepth = 0;
        for (int i = 0; i < ops.Length; i++)
        {
            ref readonly Op op = ref ops[i];
            if (culledClipDepth > 0)
            {
                if (op.Kind == OpKind.PushClip) culledClipDepth++;
                else if (op.Kind == OpKind.PopClip) culledClipDepth--;
                continue;
            }
            switch (op.Kind)
            {
                case OpKind.PushClip:
                    if (!PushClip(active, in op))
                    {
                        culledClipDepth = 1;
                    }
                    break;
                case OpKind.PopClip:
                    if (_clipStack.Count > 1)
                    {
                        _clipStack.RemoveAt(_clipStack.Count - 1);
                    }
                    break;
                case OpKind.Fill:
                    AddFill(active, in op);
                    break;
                case OpKind.Shadow:
                    AddShadow(active, in op);
                    break;
                case OpKind.Glyphs:
                    AddGlyphs(active, in op);
                    break;
                case OpKind.Image:
                    AddImage(in op, resolveImage);
                    break;
                case OpKind.Hole:
                    AddHole(in op);
                    break;
                case OpKind.Effect:
                    AddEffect(active, in op);
                    break;
            }
        }

        return active;
    }

    private bool PushClip(Scene.Scene scene, in Op op)
    {
        ClipEntry top = _clipStack[^1];
        ClipShape shape = Scene.Scene.ClipShapeOf(in op, scene.Stops);
        Rect bounds = top.Bounds.Intersect(shape.Transform.Bounds(shape.Rect));
        Scissor scissor = bounds.W > 0 && bounds.H > 0
            ? new Scissor(
                (int)MathF.Floor(bounds.X),
                (int)MathF.Floor(bounds.Y),
                (int)MathF.Ceiling(bounds.X + bounds.W),
                (int)MathF.Ceiling(bounds.Y + bounds.H)).Intersect(top.Scissor)
            : default;

        if (scissor.IsEmpty || (_hasDamageFilter && !IntersectsDamage(scissor)))
        {
            return false;
        }

        Vector4 radii = Scene.Scene.Corners(shape.Rect, shape.Radii, shape.Continuous);
        bool hasRoundedOrTransformed = top.HasRoundedOrTransformed || radii != Vector4.Zero || shape.Transform.Set;
        float maxR = MathF.Max(MathF.Max(MathF.Abs(radii.X), MathF.Abs(radii.Y)), MathF.Max(MathF.Abs(radii.Z), MathF.Abs(radii.W)));
        if (maxR > 0f && HasNegative(radii))
        {
            // Continuous (squircle) corners extend beyond r by contExtent (~1.53 * r).
            maxR *= 1.6f;
        }
        _clipStack.Add(new ClipEntry(shape.Rect, radii, bounds, scissor, hasRoundedOrTransformed, shape.Transform.Set, maxR));
        return true;
    }

    private void AddFill(Scene.Scene scene, in Op op)
    {
        if (op.Rect.Empty())
        {
            return;
        }
        if (_hasDamageFilter && !IntersectsInstanceDamage(op.Rect, pad: 2f, in op.Transform, _clipStack[^1].Scissor))
        {
            return;
        }
        Vector4 borderWidths = op.BorderColor.A == 0 ? Vector4.Zero : op.Border;
        Vector4 radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous);
        Vector4 innerRadii = Vector4.Zero;
        if (Scene.Scene.HasBorder(borderWidths))
        {
            (_, innerRadii) = Scene.Scene.InnerRadii(op.Rect, radii, borderWidths);
        }

        float flags = 0f;
        if (op.Dashed) flags += 1f;
        if (op.BorderPaint) flags += 2f;

        Vector4 color = ResolveColor(scene, op.Wide, WideSet.Color, op.Color);
        Vector4 color2 = op.Paint.HasStops()
            ? PackStops(scene, in op)
            : ResolveColor(scene, op.Wide, WideSet.Color2, op.Color2);
        Vector4 borderColor = ResolveColor(scene, op.Wide, WideSet.Border, op.BorderColor);

        var inst = new GpuInstance
        {
            Rect = ToVec4(op.Rect),
            Radii = radii,
            Inner = innerRadii,
            Color = color,
            Color2 = color2,
            Border = borderColor,
            Grad = op.Gradient,
            Uv = borderWidths,
            Params = new Vector4(0f, flags, (float)op.Paint, EffectiveOpacity(op.Opacity)),
        };
        AppendInstance(inst, imageHandle: 0, hole: false, op.Transform, damageChecked: true);
    }

    private void AddShadow(Scene.Scene scene, in Op op)
    {
        float sigma = op.Blur * 0.5f;
        if (sigma < 0.5f)
        {
            sigma = 0f;
        }
        if (_hasDamageFilter)
        {
            Rect shadowRect = op.Inset ? op.Cast : op.Rect;
            float shadowPad = op.Inset ? 2f : (3f * sigma + 3f);
            if (!shadowRect.Empty() && !IntersectsInstanceDamage(shadowRect, shadowPad, in op.Transform, _clipStack[^1].Scissor))
            {
                return;
            }
        }
        Vector4 color = ResolveColor(scene, op.Wide, WideSet.Color, op.Color);
        float alpha = EffectiveOpacity(op.Opacity);

        if (op.Inset)
        {
            if (op.Cast.Empty())
            {
                return;
            }
            var inst = new GpuInstance
            {
                Rect = ToVec4(op.Cast),
                Radii = Scene.Scene.Corners(op.Cast, op.CastRadii, op.Continuous),
                Color = color,
                Params = new Vector4(1f, 1f, sigma, alpha),
            };
            if (!op.Rect.Empty())
            {
                inst.Uv = ToVec4(op.Rect);
                inst.Inner = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous);
            }
            AppendInstance(inst, imageHandle: 0, hole: false, op.Transform, damageChecked: true);
            return;
        }

        if (op.Rect.Empty())
        {
            return;
        }
        var outer = new GpuInstance
        {
            Rect = ToVec4(op.Rect),
            Radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous),
            Color = color,
            Params = new Vector4(1f, 0f, sigma, alpha),
        };
        if (!op.Cast.Empty())
        {
            outer.Uv = ToVec4(op.Cast);
            outer.Inner = Scene.Scene.Corners(op.Cast, op.CastRadii, op.Continuous);
        }
        AppendInstance(outer, imageHandle: 0, hole: false, op.Transform, damageChecked: true);
    }

    private void AddGlyphs(Scene.Scene scene, in Op op)
    {
        ReadOnlySpan<Glyph> glyphs = CollectionsMarshal.AsSpan(scene.Glyphs);
        int start = Math.Max(0, op.Start);
        int end = Math.Min(glyphs.Length, op.End);
        if (start >= end)
        {
            return;
        }

        Atlas? maskAtlas = scene.MaskAtlas;
        Atlas? colorAtlas = scene.ColorAtlas;
        bool hasMaskAtlas = maskAtlas is not null && maskAtlas.W > 0 && maskAtlas.H > 0;
        bool hasColorAtlas = colorAtlas is not null && colorAtlas.W > 0 && colorAtlas.H > 0;
        if (!hasMaskAtlas && !hasColorAtlas)
        {
            return;
        }

        float invMaskW = hasMaskAtlas ? 1f / maskAtlas!.W : 0f;
        float invMaskH = hasMaskAtlas ? 1f / maskAtlas!.H : 0f;
        float invColorW = hasColorAtlas ? 1f / colorAtlas!.W : 0f;
        float invColorH = hasColorAtlas ? 1f / colorAtlas!.H : 0f;

        bool hasGrad = op.Paint == Paint.Linear || op.Paint == Paint.Oklab || op.Paint.HasStops();
        Vector4 c1 = default, c2 = default;
        if (hasGrad)
        {
            c1 = ResolveColor(scene, op.Wide, WideSet.Color, op.Color);
            c2 = op.Paint.HasStops()
                ? PackStops(scene, in op)
                : ResolveColor(scene, op.Wide, WideSet.Color2, op.Color2);
        }

        Vector4 gammaRatios = scene.Text.GammaRatios;
        float maskContrast = scene.Text.Contrast;
        float subpixelContrast = scene.Text.SubpixelContrast;
        float opOpacity = EffectiveOpacity(op.Opacity);
        Scissor clipSc = _clipStack[^1].Scissor;
        bool opHasTransform = op.Transform.Set;

        for (int gi = start; gi < end; gi++)
        {
            ref readonly Glyph g = ref glyphs[gi];
            if (g.UW == 0 || g.VH == 0)
            {
                continue;
            }
            float gx = MathF.Round(g.X);
            float gy = MathF.Round(g.Y);
            bool dmgChecked = false;
            if (_hasDamageFilter && !opHasTransform && !g.Transform.Set)
            {
                int x0 = (int)gx - 2;
                int y0 = (int)gy - 2;
                int x1 = (int)(gx + g.UW) + 2;
                int y1 = (int)(gy + g.VH) + 2;
                var gSc = new Scissor(x0, y0, x1, y1).Intersect(clipSc);
                if (!IntersectsDamage(gSc))
                {
                    continue;
                }
                dmgChecked = true;
            }

            float kind, contrast, invW, invH;
            if (g.Colored)
            {
                if (!hasColorAtlas) continue;
                kind = 3f;
                contrast = maskContrast;
                invW = invColorW;
                invH = invColorH;
            }
            else if (g.Subpixel)
            {
                if (!hasColorAtlas) continue;
                kind = 5f;
                contrast = subpixelContrast;
                invW = invColorW;
                invH = invColorH;
            }
            else
            {
                if (!hasMaskAtlas) continue;
                kind = 2f;
                contrast = maskContrast;
                invW = invMaskW;
                invH = invMaskH;
            }

            float boost = g.Thin ? Scene.Scene.ThinBoost : 0f;
            Vector4 color = hasGrad && !g.Colored ? c1 : ResolveColor(scene, g.Wide, WideSet.Color, g.Color);

            var inst = new GpuInstance
            {
                Rect = new Vector4(gx, gy, g.UW, g.VH),
                Radii = gammaRatios,
                Inner = new Vector4(contrast, boost, 0f, 0f),
                Uv = new Vector4(g.U * invW, g.V * invH, (g.U + g.UW) * invW, (g.V + g.VH) * invH),
                Color = color,
                Params = new Vector4(kind, 0f, 0f, 1f),
            };
            if (hasGrad && !g.Colored)
            {
                inst.Color2 = c2;
                inst.Grad = op.Gradient;
                inst.Params.Z = (float)op.Paint;
                inst.Params.W = opOpacity;
            }

            Affine transform = g.Transform.Set ? op.Transform.Mul(g.Transform) : op.Transform;
            AppendInstance(inst, imageHandle: 0, hole: false, transform, damageChecked: dmgChecked);
        }
    }

    private void AddImage(in Op op, Func<Image, nint>? resolveImage)
    {
        Image? img = op.Image;
        if (img is null || op.Rect.Empty() || img.W <= 0 || img.H <= 0 || resolveImage is null)
        {
            return;
        }
        if (_hasDamageFilter && !IntersectsInstanceDamage(op.Rect, pad: 2f, in op.Transform, _clipStack[^1].Scissor))
        {
            return;
        }
        nint tex = resolveImage(img);
        if (tex == 0)
        {
            return;
        }

        Rect src = op.Src;
        if (src.W == 0 && src.H == 0)
        {
            src = new Rect(0, 0, img.W, img.H);
        }
        float iw = img.W, ih = img.H;
        Vector4 tint = op.Color == default ? Vector4.One : GpuInstance.ToStraight(op.Color);
        var inst = new GpuInstance
        {
            Rect = ToVec4(op.Rect),
            Radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous),
            Color = tint,
            Uv = new Vector4(src.X / iw, src.Y / ih, (src.X + src.W) / iw, (src.Y + src.H) / ih),
            Params = new Vector4(4f, op.Grayscale ? 1f : 0f, op.Pixelated ? 1f : 0f, EffectiveOpacity(op.Opacity)),
        };
        AppendInstance(inst, imageHandle: tex, hole: false, op.Transform, damageChecked: true);
    }

    private void AddHole(in Op op)
    {
        if (op.Rect.Empty())
        {
            return;
        }
        if (_hasDamageFilter && !IntersectsInstanceDamage(op.Rect, pad: 2f, in op.Transform, _clipStack[^1].Scissor))
        {
            return;
        }
        var inst = new GpuInstance
        {
            Rect = ToVec4(op.Rect),
            Radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous),
            Color = Vector4.One,
            Params = new Vector4(0f, 0f, 0f, EffectiveOpacity(op.Opacity)),
        };
        AppendInstance(inst, imageHandle: 0, hole: true, op.Transform, damageChecked: true);
    }

    private void AddEffect(Scene.Scene scene, in Op op)
    {
        if (op.Rect.Empty() || op.Start < 0 || op.Start >= scene.Effects.Count)
        {
            return;
        }
        EffectOp eop = scene.Effects[op.Start];
        if (eop.Effect?.Backdrop != true || eop.Blur <= 0.1f || scene.Width <= 0 || scene.Height <= 0)
        {
            return;
        }

        ClipEntry clip = _clipStack[^1];
        if (clip.Scissor.IsEmpty) return;
        int ex0 = (int)MathF.Floor(op.Rect.X - 2f);
        int ey0 = (int)MathF.Floor(op.Rect.Y - 2f);
        int ex1 = (int)MathF.Ceiling(op.Rect.X + op.Rect.W + 2f);
        int ey1 = (int)MathF.Ceiling(op.Rect.Y + op.Rect.H + 2f);
        if (new Scissor(ex0, ey0, ex1, ey1).Intersect(clip.Scissor).IsEmpty)
        {
            return;
        }
        if (_hasDamageFilter && !IntersectsInstanceDamage(op.Rect, pad: 2f, in op.Transform, clip.Scissor))
        {
            return;
        }

        BackdropSpec spec = BackdropSpec.Compute(op.Rect, eop.Blur, scene.Width, scene.Height);
        float bw = spec.TexWidth * spec.Down;
        float bh = spec.TexHeight * spec.Down;
        float u0 = (op.Rect.X - spec.OriginX) / bw;
        float v0 = (op.Rect.Y - spec.OriginY) / bh;
        float u1 = (op.Rect.X + op.Rect.W - spec.OriginX) / bw;
        float v1 = (op.Rect.Y + op.Rect.H - spec.OriginY) / bh;

        var inst = new GpuInstance
        {
            Rect = ToVec4(op.Rect),
            Radii = Scene.Scene.Corners(op.Rect, op.Radii, op.Continuous),
            Color = Vector4.One,
            Uv = new Vector4(u0, v0, u1, v1),
            Params = new Vector4(4f, 0f, 0f, EffectiveOpacity(op.Opacity)),
            Transform0 = new Vector4(1f, 0f, 0f, 0f),
            Transform1 = new Vector4(0f, 1f, 0f, 0f),
            Transform2 = Vector4.Zero,
            Clip = ToVec4(clip.Rect),
            ClipRadii = clip.Radii,
        };

        int index = Instances.Count;
        Instances.Add(inst);
        Batches.Add(new Batch
        {
            Start = index,
            Count = 1,
            Scissor = clip.Scissor,
            Class = BatchClass.BackdropBlur,
            Continuous = op.Continuous,
            Backdrop = spec,
        });
    }

    private Vector4 PackStops(Scene.Scene scene, in Op op)
    {
        int start = op.Stops.X;
        int end = op.Stops.Y;
        if (start < 0 || end > scene.Stops.Count || start >= end)
        {
            return Vector4.Zero;
        }
        end = Math.Min(end, start + Scene.Scene.MaxStops);
        int first = Stops.Count / 2;
        for (int i = start; i < end; i++)
        {
            Stop st = scene.Stops[i];
            Vector3 lab = Scene.Scene.Oklab(st.Color);
            Stops.Add(GpuInstance.ToStraight(st.Color));
            Stops.Add(new Vector4(st.At, lab.X, lab.Y, lab.Z));
        }
        return new Vector4(first, end - start, 0f, 0f);
    }

    private void AppendInstance(GpuInstance inst, nint imageHandle, bool hole, Affine transform, bool damageChecked = false)
    {
        ClipEntry clip = _clipStack[^1];
        if (clip.Scissor.IsEmpty || inst.Rect.Z <= 0 || inst.Rect.W <= 0)
        {
            return;
        }
        if (_hasDamageFilter && !damageChecked)
        {
            float pad = inst.Params.X == 1f && inst.Params.Y == 0f ? (3f * inst.Params.Z + 3f) : 2f;
            var rawRect = new Rect(inst.Rect.X, inst.Rect.Y, inst.Rect.Z, inst.Rect.W);
            if (!IntersectsInstanceDamage(rawRect, pad, in transform, clip.Scissor))
            {
                return;
            }
        }
        if (transform.Set)
        {
            (_, bool invertible) = transform.Inverse();
            if (!invertible)
            {
                return;
            }
            inst.Transform0 = new Vector4(transform.A, transform.C, transform.X, 1f);
            inst.Transform1 = new Vector4(transform.B, transform.D, transform.Y, 0f);
            inst.Transform2 = new Vector4(transform.G, transform.H, transform.Behind ? 1f : 0f, 0f);
        }
        else
        {
            inst.Transform0 = new Vector4(1f, 0f, 0f, 0f);
            inst.Transform1 = new Vector4(0f, 1f, 0f, 0f);
            inst.Transform2 = Vector4.Zero;

            // Relax redundant enclosing clips when this untransformed instance lies strictly inside
            // the clip's interior (never touching its edges or corner curves). Because each pushed
            // clip intersects its parent, relaxing up to the highest enclosing clip produces identical
            // pixels while allowing non-overflowing table/grid cells to coalesce into far fewer batches.
            if (!hole && _clipStack.Count > 1)
            {
                float pad = inst.Params.X == 1f && inst.Params.Y == 0f
                    ? (3f * inst.Params.Z + 2f)
                    : (inst.Params.X < 0.5f ? 2f : 1f);
                float x0 = inst.Rect.X - pad;
                float y0 = inst.Rect.Y - pad;
                float x1 = inst.Rect.X + inst.Rect.Z + pad;
                float y1 = inst.Rect.Y + inst.Rect.W + pad;
                bool hasLast = Batches.Count > 0;
                Scissor lastScissor = hasLast ? CollectionsMarshal.AsSpan(Batches)[Batches.Count - 1].Scissor : default;
                int depth = _clipStack.Count - 1;
                while (depth > 0 && IsStrictlyInsideClip(_clipStack[depth], x0, y0, x1, y1))
                {
                    if (hasLast && _clipStack[depth].Scissor == lastScissor)
                    {
                        break;
                    }
                    depth--;
                }
                clip = _clipStack[depth];
            }
        }

        inst.Clip = ToVec4(clip.Rect);
        inst.ClipRadii = clip.Radii;

        // Skip shader clip calculation only when an unclipped plain axis-aligned fill lies
        // fully inside the intersected bounds of all square, non-transformed clips.
        if (!transform.Set && inst.Params.X == 0f && !clip.HasRoundedOrTransformed)
        {
            const float room = 3f;
            if (clip.Bounds.X <= inst.Rect.X - room && clip.Bounds.Y <= inst.Rect.Y - room &&
                clip.Bounds.X + clip.Bounds.W >= inst.Rect.X + inst.Rect.Z + room &&
                clip.Bounds.Y + clip.Bounds.H >= inst.Rect.Y + inst.Rect.W + room)
            {
                inst.Transform1.W = 3f;
            }
        }

        (BatchClass cls, bool continuous) = Classify(in inst);
        int index = Instances.Count;
        Instances.Add(inst);

        if (Batches.Count > 0)
        {
            ref Batch last = ref CollectionsMarshal.AsSpan(Batches)[Batches.Count - 1];
            bool canMerge = last.Scissor == clip.Scissor
                && last.Hole == hole
                && !hole
                && last.ClipMask == 0
                && last.Class != BatchClass.BackdropBlur
                && cls != BatchClass.BackdropBlur
                && (last.Class == BatchClass.Subpixel) == (cls == BatchClass.Subpixel)
                && !(imageHandle != 0 && last.Image != 0 && last.Image != imageHandle);
            if (canMerge)
            {
                last.Count++;
                last.Continuous |= continuous;
                if (last.Class != cls)
                {
                    last.Class = BatchClass.General;
                }
                if (imageHandle != 0)
                {
                    last.Image = imageHandle;
                }
                return;
            }
        }

        Batches.Add(new Batch
        {
            Start = index,
            Count = 1,
            Scissor = clip.Scissor,
            Image = imageHandle,
            Hole = hole,
            Class = cls,
            Continuous = continuous,
        });
    }

    private static (BatchClass Class, bool Continuous) Classify(in GpuInstance inst)
    {
        if (inst.Transform0.W > 0.5f)
        {
            return (BatchClass.General, false);
        }
        bool continuous = inst.Transform1.W == 0f && HasNegative(inst.ClipRadii);
        return (int)inst.Params.X switch
        {
            0 => (inst.Params.Z < 0.5f && inst.Params.W == 1f && inst.Uv == Vector4.Zero
                    ? BatchClass.Plain
                    : BatchClass.Fill,
                  continuous || HasNegative(inst.Radii) || HasNegative(inst.Inner)),
            1 => (BatchClass.Shadow, continuous || HasNegative(inst.Radii) || HasNegative(inst.Inner)),
            2 => (BatchClass.Glyph, continuous),
            3 or 4 => (BatchClass.Image, continuous || HasNegative(inst.Radii)),
            5 => (BatchClass.Subpixel, continuous),
            _ => (BatchClass.General, false),
        };
    }

    private bool IntersectsDamage(Scissor s)
    {
        if (s.IsEmpty) return false;
        if (_damageUnion.Intersect(s).IsEmpty) return false;
        for (int i = 0; i < _damageScissors.Count; i++)
        {
            if (!_damageScissors[i].Intersect(s).IsEmpty)
                return true;
        }
        return false;
    }

    private bool IntersectsInstanceDamage(Rect rect, float pad, in Affine transform, Scissor clipScissor)
    {
        if (!IntersectsDamage(clipScissor)) return false;
        Rect bounds = rect;
        if (transform.Set)
        {
            // Keep perspective-transformed primitives conservative (bounded by clipScissor)
            if (transform.G != 0f || transform.H != 0f) return true;
            bounds = transform.Bounds(rect);
            pad += 3f;
        }
        int x0 = (int)MathF.Floor(bounds.X - pad);
        int y0 = (int)MathF.Floor(bounds.Y - pad);
        int x1 = (int)MathF.Ceiling(bounds.X + bounds.W + pad);
        int y1 = (int)MathF.Ceiling(bounds.Y + bounds.H + pad);
        return IntersectsDamage(new Scissor(x0, y0, x1, y1).Intersect(clipScissor));
    }

    private static bool HasNegative(Vector4 v) => v.X < 0 || v.Y < 0 || v.Z < 0 || v.W < 0;
    private static Vector4 ToVec4(Rect r) => new(r.X, r.Y, r.W, r.H);
    private static float EffectiveOpacity(float op) => op == 0f ? 1f : op;

    private static Vector4 ResolveColor(Scene.Scene scene, ushort wideIndex, WideSet flag, Color fallback)
    {
        if (wideIndex > 0 && wideIndex - 1 < scene.Wide.Count)
        {
            WideColors wide = scene.Wide[wideIndex - 1];
            if ((wide.Set & flag) != 0)
            {
                return flag switch
                {
                    WideSet.Color => wide.Color,
                    WideSet.Color2 => wide.Color2,
                    WideSet.Border => wide.Border,
                    _ => GpuInstance.ToStraight(fallback),
                };
            }
        }
        return GpuInstance.ToStraight(fallback);
    }

    private static bool IsStrictlyInsideClip(in ClipEntry entry, float x0, float y0, float x1, float y1)
    {
        if (entry.OwnTransformed) return false;
        if (x0 < entry.Scissor.Left || y0 < entry.Scissor.Top || x1 > entry.Scissor.Right || y1 > entry.Scissor.Bottom)
        {
            return false;
        }
        float cx0 = entry.Rect.X;
        float cy0 = entry.Rect.Y;
        float cx1 = cx0 + entry.Rect.W;
        float cy1 = cy0 + entry.Rect.H;
        if (x0 < cx0 || y0 < cy0 || x1 > cx1 || y1 > cy1)
        {
            return false;
        }
        float r = entry.MaxCornerReach;
        if (r > 0f)
        {
            bool insideVerticalBand = x0 >= cx0 + r && x1 <= cx1 - r;
            bool insideHorizontalBand = y0 >= cy0 + r && y1 <= cy1 - r;
            if (!insideVerticalBand && !insideHorizontalBand)
            {
                return false;
            }
        }
        return true;
    }

    private readonly record struct ClipEntry(
        Rect Rect,
        Vector4 Radii,
        Rect Bounds,
        Scissor Scissor,
        bool HasRoundedOrTransformed,
        bool OwnTransformed,
        float MaxCornerReach);
}
