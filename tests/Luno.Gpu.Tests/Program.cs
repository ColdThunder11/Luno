// Unit tests for Luno.Gpu: GpuInstance layout, SceneBuilder batching, clips,
// multi-stop gradients, shadows, images, glyphs, and transforms.

using System.Numerics;
using System.Runtime.CompilerServices;
using Luno.Core;
using Luno.Gpu;
using Luno.Scene;
using Luno.Testing;

namespace Luno.Gpu.Tests;

internal static class Program
{
    private static int Main()
    {
        Test.Run("GpuInstance size is 224 bytes", () =>
        {
            Assert.Equal(GpuInstance.ByteSize, Unsafe.SizeOf<GpuInstance>(), "GpuInstance byte size ");
            Assert.Equal(224, Unsafe.SizeOf<GpuInstance>(), "14 * vec4 ");
        });

        Test.Run("Fill batching and clip scissor intersection", () =>
        {
            var scene = new Scene.Scene { Width = 200, Height = 100 };
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(10, 10, 50, 40),
                Radii = new Vector4(8),
                Color = new Color(255, 0, 0, 255),
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(70, 10, 50, 40),
                Color = new Color(0, 255, 0, 255),
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.PushClip,
                Rect = new Rect(20, 20, 80, 60),
                Radii = new Vector4(6),
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(25, 25, 30, 30),
                Color = new Color(0, 0, 255, 255),
            });
            scene.Ops.Add(new Op { Kind = OpKind.PopClip });

            var builder = new SceneBuilder();
            builder.Build(scene);

            Assert.Equal(3, builder.Instances.Count, "instance count ");
            Assert.Equal(2, builder.Batches.Count, "batch count (unclipped + clipped) ");
            Assert.Equal(new Scissor(0, 0, 200, 100), builder.Batches[0].Scissor, "batch 0 scissor ");
            Assert.Equal(2, builder.Batches[0].Count, "batch 0 count ");
            Assert.Equal(new Scissor(20, 20, 100, 80), builder.Batches[1].Scissor, "batch 1 scissor ");
            Assert.Equal(1, builder.Batches[1].Count, "batch 1 count ");
            Assert.Equal(new Vector4(6), builder.Instances[2].ClipRadii, "innermost clip radii ");
        });

        Test.Run("Multi-stop gradient packs Oklab stops", () =>
        {
            var scene = new Scene.Scene { Width = 100, Height = 100 };
            scene.Stops.Add(new Stop(new Color(255, 0, 0, 255), 0f));
            scene.Stops.Add(new Stop(new Color(0, 255, 0, 255), 0.5f));
            scene.Stops.Add(new Stop(new Color(0, 0, 255, 255), 1f));
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect(0, 0, 100, 100),
                Paint = Paint.LinearStopsOklab,
                Gradient = new Vector4(0, 0, 100, 0),
                Stops = new IntPoint(0, 3),
            });

            var builder = new SceneBuilder();
            builder.Build(scene);

            Assert.Equal(1, builder.Instances.Count, "instance count ");
            Assert.Equal(6, builder.Stops.Count, "3 stops * 2 vec4s ");
            Assert.Equal(0f, builder.Instances[0].Color2.X, "first stop index ");
            Assert.Equal(3f, builder.Instances[0].Color2.Y, "stop count ");
            Assert.Near(0.5f, builder.Stops[3].X, 1e-6f, "middle stop position ");
        });

        Test.Run("Outer and inset shadows encode cast and sigma", () =>
        {
            var scene = new Scene.Scene { Width = 200, Height = 200 };
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Shadow,
                Rect = new Rect(20, 24, 100, 60),
                Radii = new Vector4(12),
                Blur = 16f,
                Color = new Color(0, 0, 0, 128),
                Cast = new Rect(20, 20, 100, 60),
                CastRadii = new Vector4(12),
            });
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Shadow,
                Inset = true,
                Cast = new Rect(20, 20, 100, 60),
                CastRadii = new Vector4(10),
                Rect = new Rect(24, 24, 92, 52),
                Radii = new Vector4(8),
                Blur = 8f,
                Color = new Color(0, 0, 0, 90),
            });

            var builder = new SceneBuilder();
            builder.Build(scene);

            Assert.Equal(2, builder.Instances.Count, "shadow count ");
            Assert.Equal(1f, builder.Instances[0].Params.X, "outer kind ");
            Assert.Equal(0f, builder.Instances[0].Params.Y, "outer flag ");
            Assert.Equal(8f, builder.Instances[0].Params.Z, "outer sigma = blur/2 ");
            Assert.Equal(1f, builder.Instances[1].Params.Y, "inset flag ");
            Assert.Equal(4f, builder.Instances[1].Params.Z, "inset sigma = blur/2 ");
        });

        Test.Run("Images split batches by texture handle and encode UVs", () =>
        {
            Image imgA = Scene.Scene.NewImageRGBA(40, 20, new byte[40 * 20 * 4]);
            Image imgB = Scene.Scene.NewImageRGBA(10, 10, new byte[10 * 10 * 4]);
            var scene = new Scene.Scene { Width = 100, Height = 100 };
            scene.Ops.Add(new Op { Kind = OpKind.Image, Rect = new Rect(0, 0, 40, 20), Image = imgA, Src = new Rect(10, 5, 20, 10) });
            scene.Ops.Add(new Op { Kind = OpKind.Image, Rect = new Rect(50, 0, 10, 10), Image = imgB, Grayscale = true, Pixelated = true });

            var builder = new SceneBuilder();
            builder.Build(scene, img => ReferenceEquals(img, imgA) ? 101 : 202);

            Assert.Equal(2, builder.Batches.Count, "distinct textures split batches ");
            Assert.Equal((nint)101, builder.Batches[0].Image, "batch 0 texture ");
            Assert.Equal((nint)202, builder.Batches[1].Image, "batch 1 texture ");
            Assert.Equal(new Vector4(0.25f, 0.25f, 0.75f, 0.75f), builder.Instances[0].Uv, "sub-rect UV ");
            Assert.Equal(1f, builder.Instances[1].Params.Y, "grayscale flag ");
            Assert.Equal(1f, builder.Instances[1].Params.Z, "pixelated flag ");
        });

        Test.Run("Glyphs encode mask and color atlas coordinates", () =>
        {
            var mask = new Atlas(1, 64, 64);
            var color = new Atlas(4, 64, 64);
            var scene = new Scene.Scene { Width = 100, Height = 100, MaskAtlas = mask, ColorAtlas = color };
            scene.Glyphs.Add(new Glyph { X = 10.2f, Y = 12.8f, U = 8, V = 16, UW = 8, VH = 12, Color = new Color(255, 255, 255, 255) });
            scene.Glyphs.Add(new Glyph { X = 22f, Y = 12f, U = 16, V = 16, UW = 16, VH = 16, Colored = true, Color = new Color(255, 255, 255, 255) });
            scene.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = 0, End = 2 });

            var builder = new SceneBuilder();
            builder.Build(scene);

            Assert.Equal(2, builder.Instances.Count, "glyph count ");
            Assert.Equal(2f, builder.Instances[0].Params.X, "mask glyph kind ");
            Assert.Equal(new Vector4(10, 13, 8, 12), builder.Instances[0].Rect, "rounded glyph position ");
            Assert.Equal(3f, builder.Instances[1].Params.X, "color glyph kind ");
        });

        Test.Run("Hole gets its own batch", () =>
        {
            var scene = new Scene.Scene { Width = 100, Height = 100 };
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(0, 0, 100, 100), Color = new Color(200, 200, 200, 255) });
            scene.Ops.Add(new Op { Kind = OpKind.Hole, Rect = new Rect(20, 20, 40, 40), Radii = new Vector4(8) });

            var builder = new SceneBuilder();
            builder.Build(scene);

            Assert.Equal(2, builder.Batches.Count, "hole must not merge into fill batch ");
            Assert.False(builder.Batches[0].Hole, "batch 0 not hole ");
            Assert.True(builder.Batches[1].Hole, "batch 1 is hole ");
        });

        Test.Run("Damage-rect culling skips untouched fills/glyphs/images and keeps intersecting shadow halos", () =>
        {
            var scene = new Scene.Scene
            {
                Width = 400,
                Height = 300,
                MaskAtlas = new Atlas(1, 128, 128),
            };
            // 0: Top-left fill (inside damage 1)
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 40, 20), Color = new Color(255, 0, 0, 255) });
            // 1: Center fill (completely outside both damage rects -> must be culled!)
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(160, 120, 60, 40), Color = new Color(0, 255, 0, 255) });
            // 2: Outer shadow whose rect is near bottom-right and blur halo reaches into damage 2 -> must be KEPT!
            scene.Ops.Add(new Op { Kind = OpKind.Shadow, Rect = new Rect(300, 240, 30, 20), Blur = 24f, Color = new Color(0, 0, 0, 180) });
            // 3: Glyphs: 1 inside damage 1, 1 in center (culled), 1 inside damage 2
            scene.Glyphs.Add(new Glyph { X = 15, Y = 12, U = 0, V = 0, UW = 10, VH = 12, Color = Color.White });
            scene.Glyphs.Add(new Glyph { X = 190, Y = 140, U = 10, V = 0, UW = 10, VH = 12, Color = Color.White });
            scene.Glyphs.Add(new Glyph { X = 355, Y = 260, U = 20, V = 0, UW = 10, VH = 12, Color = Color.White });
            scene.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = 0, End = 3, Color = Color.White });

            var builder = new SceneBuilder();
            builder.Build(scene);
            Assert.Equal(6, builder.Instances.Count, "unfiltered builds all 6 instances ");

            IntRect[] damage = [new IntRect(new IntPoint(8, 8), new IntPoint(56, 36)), new IntRect(new IntPoint(340, 248), new IntPoint(390, 290))];
            builder.Build(scene, resolveImage: null, damage);
            // Kept: fill 0, shadow 2 (blur sigma=12 -> 3*12+3=39px reaches x=369 into damage[1]), glyph 0, glyph 2 => 4 instances (center fill + center glyph culled!)
            Assert.Equal(4, builder.Instances.Count, "damage filter keeps 4 intersecting instances and culls 2 ");

            // Overlapping damage rects normalize cleanly into disjoint rects
            Span<IntRect> norm = stackalloc IntRect[DamageRects.MaxNormalized];
            int count = DamageRects.NormalizeDisjoint([new IntRect(new IntPoint(10, 10), new IntPoint(60, 60)), new IntRect(new IntPoint(40, 40), new IntPoint(90, 90))], 400, 300, norm, out bool full);
            Assert.Equal(1, count, "overlapping rects merge to 1 disjoint rect ");
            Assert.False(full, "not full frame ");
            Assert.Equal(new IntRect(new IntPoint(10, 10), new IntPoint(90, 90)), norm[0], "merged bounds ");
        });

        Test.Run("Damage-rect culling skips untouched BackdropBlur effects and keeps intersecting ones", () =>
        {
            var scene = new Scene.Scene { Width = 400, Height = 300 };
            scene.Effects.Add(new EffectOp { Effect = Effect.BackdropBlur, Blur = 12f });
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(0, 0, 400, 300), Color = new Color(30, 40, 60, 255) });
            scene.Ops.Add(new Op { Kind = OpKind.Effect, Rect = new Rect(40, 40, 120, 90), Radii = new Vector4(12), Start = 0, Opacity = 1f });
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(340, 250, 40, 30), Color = new Color(255, 80, 90, 255) });

            var builder = new SceneBuilder();
            // Damage strictly in bottom-right corner: BackdropBlur batch must NOT be emitted!
            builder.Build(scene, resolveImage: null, [new IntRect(new IntPoint(335, 245), new IntPoint(385, 285))]);
            int blurBatchesOff = 0;
            foreach (Batch b in builder.Batches) if (b.Class == BatchClass.BackdropBlur) blurBatchesOff++;
            Assert.Equal(0, blurBatchesOff, "off-damage BackdropBlur must be culled ");

            // Damage overlapping the glass card: BackdropBlur batch MUST be emitted!
            builder.Build(scene, resolveImage: null, [new IntRect(new IntPoint(20, 20), new IntPoint(180, 150))]);
            int blurBatchesOn = 0;
            foreach (Batch b in builder.Batches) if (b.Class == BatchClass.BackdropBlur) blurBatchesOn++;
            Assert.Equal(1, blurBatchesOn, "intersecting BackdropBlur must be emitted ");
        });

        Test.Run("Culled nested clips fast-skip descendants and steady-state SceneBuilder allocates 0 bytes", () =>
        {
            var scene = new Scene.Scene
            {
                Width = 400,
                Height = 300,
                MaskAtlas = new Atlas(1, 128, 128),
            };
            // Off-damage nested clipped container with many descendants
            scene.Ops.Add(new Op { Kind = OpKind.PushClip, Rect = new Rect(200, 150, 180, 120) });
            scene.Ops.Add(new Op { Kind = OpKind.PushClip, Rect = new Rect(210, 160, 100, 80) });
            for (int i = 0; i < 20; i++)
            {
                scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(215 + i, 165, 20, 20), Color = Color.White });
            }
            scene.Ops.Add(new Op { Kind = OpKind.PopClip });
            scene.Ops.Add(new Op { Kind = OpKind.PopClip });

            // On-damage fill + glyph after the culled container (verifies clip stack balance!)
            scene.Ops.Add(new Op { Kind = OpKind.Fill, Rect = new Rect(10, 10, 40, 20), Color = new Color(255, 0, 0, 255) });
            scene.Glyphs.Add(new Glyph { X = 12, Y = 12, U = 0, V = 0, UW = 8, VH = 10, Color = Color.White });
            scene.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = 0, End = 1, Color = Color.White });

            var builder = new SceneBuilder();
            ReadOnlySpan<IntRect> dmg = [new IntRect(new IntPoint(0, 0), new IntPoint(60, 40))];
            builder.Build(scene, resolveImage: null, dmg);
            Assert.Equal(2, builder.Instances.Count, "only the 2 on-damage instances emitted after culled nested clips ");

            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 50; i++)
            {
                builder.Build(scene, resolveImage: null, dmg);
            }
            long b1 = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(0L, b1 - b0, $"steady-state SceneBuilder.Build allocated {b1 - b0} bytes ");
        });

        Test.Run("Non-overflowing grid cells coalesce batches while overflowing cells keep exact scissor", () =>
        {
            var scene = new Scene.Scene
            {
                Width = 500,
                Height = 200,
                MaskAtlas = new Atlas(1, 128, 128),
            };
            // Rounded table -> rounded row -> 6 clipped column cells (5 contained, 1 overflowing right edge)
            scene.Ops.Add(new Op { Kind = OpKind.PushClip, Rect = new Rect(10, 10, 480, 180), Radii = new Vector4(8) });
            scene.Ops.Add(new Op { Kind = OpKind.PushClip, Rect = new Rect(20, 30, 460, 34), Radii = new Vector4(4) });
            for (int col = 0; col < 5; col++)
            {
                float cx = 30 + col * 80;
                scene.Ops.Add(new Op { Kind = OpKind.PushClip, Rect = new Rect(cx, 30, 76, 34) });
                int gStart = scene.Glyphs.Count;
                scene.Glyphs.Add(new Glyph { X = cx + 10, Y = 40, U = 0, V = 0, UW = 10, VH = 12, Color = Color.White });
                scene.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = gStart, End = gStart + 1, Color = Color.White });
                scene.Ops.Add(new Op { Kind = OpKind.PopClip });
            }
            // 6th cell overflows its clip rect -> MUST keep its own cell scissor!
            scene.Ops.Add(new Op { Kind = OpKind.PushClip, Rect = new Rect(430, 30, 30, 34) });
            int ovStart = scene.Glyphs.Count;
            scene.Glyphs.Add(new Glyph { X = 445, Y = 40, U = 0, V = 0, UW = 24, VH = 12, Color = Color.White });
            scene.Ops.Add(new Op { Kind = OpKind.Glyphs, Start = ovStart, End = ovStart + 1, Color = Color.White });
            scene.Ops.Add(new Op { Kind = OpKind.PopClip });
            scene.Ops.Add(new Op { Kind = OpKind.PopClip });
            scene.Ops.Add(new Op { Kind = OpKind.PopClip });

            var builder = new SceneBuilder();
            builder.Build(scene);

            Assert.Equal(6, builder.Instances.Count, "all 6 cell glyphs emitted ");
            Assert.Equal(2, builder.Batches.Count, "5 contained cells merge into 1 batch + 1 overflowing cell batch ");
            Assert.Equal(5, builder.Batches[0].Count, "first 5 contained cells merged ");
            Assert.Equal(new Scissor(430, 30, 460, 64), builder.Batches[1].Scissor, "overflowing cell retains exact scissor ");
        });

        return Test.Exit();
    }
}
