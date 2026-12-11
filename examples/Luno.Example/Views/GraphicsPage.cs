// Tab 3: Oklab gradient, procedural PNG Image, Spring physics animation, custom Canvas, and counter.

using System.Numerics;
using Luno.Core;
using Luno.Scene;
using Luno.Text;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class GraphicsPage(AppState state) : Component
{
    public override Element Build() => Column(
        Row(
            Column(
                Label("Oklab 感知均匀渐变 · 连续曲率圆角 · 零依赖 PNG 解码")
                    .FontSize(17f)
                    .FontWeight(FontWeight.Bold)
                    .Color(new Color(255, 255, 255, 255)),
                Label("Vulkan 1.3 GPU 与 CPU 软光栅逐像素一致，支持脏矩形增量重绘与 ClearType 双源混合。")
                    .FontSize(13f)
                    .Color(new Color(235, 242, 255, 235))
            ).Gap(6f).FlexGrow(1f),

            Image(state.BadgeImage).Size(64f, 64f).Radius(14f).FlexShrink(0f)
        )
        .Padding(20f)
        .Gap(16f)
        .Radius(18f)
        .Gradient(new Color(38, 86, 208, 255), new Color(156, 56, 152, 255), 130f)
        .Shadow(0f, 12f, 30f, new Color(0, 0, 0, 120))
        .Enter(e => { e.Opacity = 0f; e.TranslateY = 10f; })
        .Transition(AnimationSpec.Smooth),

        Card(
            Row(
                Column(
                    Label("阻尼弹簧动画（Spring.Bouncy）与自定义 Canvas").FontSize(15f).FontWeight(FontWeight.SemiBold),
                    Label("支持中途打断并保留动量；右侧为 Views.Canvas 直接绘制的场景条形图").FontSize(12.5f).Muted()
                ).Gap(2f).FlexGrow(1f),
                PrimaryButton("切换弹簧位置", () => state.SpringRight.Update(v => !v)).WithTag("spring-btn")
            ).Gap(12f),

            Row(
                Row(
                    Row(Label("Spring").FontSize(13f).FontWeight(FontWeight.Bold).Color(new Color(255, 255, 255, 255)).NoWrap())
                        .Size(88f, 34f)
                        .Radius(17f)
                        .Justify(Justify.Center)
                        .Transition(AnimationSpec.Bouncy)
                        .ThemeStyle((el, t) =>
                        {
                            bool right = state.SpringRight.Get();
                            el.Background(right ? t.Success : t.Accent)
                              .Translate(right ? 210f : 0f, 0f);
                        })
                )
                .FlexGrow(1f)
                .Padding(6f)
                .Radius(22f)
                .Surface(),

                Canvas(DrawBarChart).Size(180f, 48f).Radius(10f).Surface(border: false)
            ).Gap(14f),

            Divider(),

            Row(
                Column(
                    Label("响应式微型计数器").FontSize(14.5f).FontWeight(FontWeight.SemiBold),
                    Label("视图函数仅运行一次，点击仅通过脏矩形重绘数字区域").FontSize(12f).Muted()
                ).Gap(2f),
                Spacer(),
                Label(() => state.Counter.Get().ToString()).FontSize(32f).FontWeight(FontWeight.Bold).NoWrap().Accent(),
                Button("−", () => state.Counter.Update(c => c - 1)).MinWidth(44f),
                PrimaryButton("+", () => state.Counter.Update(c => c + 1)).MinWidth(44f)
            ).Gap(12f)
        )
    ).Gap(14f).FlexGrow(1f);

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
