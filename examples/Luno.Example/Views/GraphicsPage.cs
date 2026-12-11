// Tab 3: Oklab gradient, procedural PNG Image, Spring physics animation, custom Canvas, and counter.

using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class GraphicsPage(AppState state) : Component
{
    public override Element Build() => Column(
        Row(
            Column(
                Label("Oklab 感知均匀渐变 · 连续曲率圆角 · 零依赖 PNG 解码")
                    .FontSize(17)
                    .Bold()
                    .Color(Color.White),
                Label("Vulkan 1.3 GPU 与 CPU 软光栅逐像素一致，支持脏矩形增量重绘与 ClearType 双源混合。")
                    .FontSize(13)
                    .Color(Color.Hex(0xEBF2FF, 235))
            ).Gap(6).Grow(),

            Image(state.BadgeImage).Size(64, 64).Radius(14).NoShrink()
        )
        .Padding(20)
        .Gap(16)
        .Radius(18)
        .Gradient(Color.Hex(0x2656D0), Color.Hex(0x9C3898), 130)
        .Shadow(0, 12, 30, Color.Black.WithAlpha(0.47f))
        .Enter(e => { e.Opacity = 0; e.TranslateY = 10; })
        .Transition(AnimationSpec.Smooth),

        Card(
            Row(
                Column(
                    Label("阻尼弹簧动画（Spring.Bouncy）与自定义 Canvas").FontSize(15).SemiBold(),
                    Label("支持中途打断并保留动量；右侧为 Views.Canvas 直接绘制的场景条形图").FontSize(12.5f).Muted()
                ).Gap(2).Grow(),
                PrimaryButton("切换弹簧位置", () => state.SpringRight.Value = !state.SpringRight.Value).WithTag("spring-btn")
            ).Gap(12),

            Row(
                Row(
                    Row(Label("Spring").FontSize(13).Bold().Color(Color.White).NoWrap())
                        .Size(88, 34)
                        .Radius(17)
                        .Justify(Justify.Center)
                        .Transition(AnimationSpec.Bouncy)
                        .ThemeStyle((el, t) =>
                        {
                            bool right = state.SpringRight.Value;
                            el.Background(right ? t.Success : t.Accent)
                              .Translate(right ? 210 : 0, 0);
                        })
                )
                .Grow()
                .Padding(6)
                .Radius(22)
                .Surface(),

                Canvas(DrawBarChart).Size(180, 48).Radius(10).Surface(border: false)
            ).Gap(14),

            Divider(),

            Row(
                Column(
                    Label("响应式微型计数器").FontSize(14.5f).SemiBold(),
                    Label("视图函数仅运行一次，点击仅通过脏矩形重绘数字区域").FontSize(12).Muted()
                ).Gap(2),
                Spacer(),
                Label(state.Counter).FontSize(32).Bold().NoWrap().Accent(),
                Button("−", () => state.Counter.Value--).MinWidth(44),
                PrimaryButton("+", () => state.Counter.Value++).MinWidth(44)
            ).Gap(12)
        )
    ).Gap(14).Grow();

    private static void DrawBarChart(Scene.Scene scene, Rect rect, float scale)
    {
        float[] bars = [0.45f, 0.82f, 0.60f, 0.95f, 0.72f];
        float bw = (rect.W - 24f) / bars.Length;
        for (int i = 0; i < bars.Length; i++)
        {
            float h = (rect.H - 12f) * bars[i];
            scene.Ops.Add(new Op
            {
                Kind = OpKind.Fill,
                Rect = new Rect((rect.X + 4f + i * (bw + 4f)) * scale, (rect.Y + rect.H - 6f - h) * scale, bw * scale, h * scale),
                Radii = new Vector4(4f * scale),
                Color = new Color((byte)(64 + i * 24), (byte)(145 + i * 16), 250, 230),
            });
        }
    }
}
