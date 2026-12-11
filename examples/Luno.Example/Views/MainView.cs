// Top-level application shell: header bar, tab navigation, page router, and modal dialog.

using Luno.Core;
using Luno.Text;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class MainView(LunoWindow window, AppState state) : Component
{
    public override Element Build() => Column(
        // Top header bar
        Row(
            Row(Label("L").FontSize(18f).FontWeight(FontWeight.Bold).Color(new Color(255, 255, 255, 255)).NoWrap())
                .Size(36f, 36f)
                .Radius(10f)
                .Justify(Justify.Center)
                .FlexShrink(0f)
                .Gradient(new Color(64, 132, 255, 255), new Color(168, 76, 224, 255), 135f),

            Column(
                Label("Luno Example").FontSize(18f).FontWeight(FontWeight.Bold),
                Label("纯 C# .NET 10 NativeAOT · DirectWrite · Vulkan 1.3 / CPU").FontSize(12f).NoWrap().Muted()
            ).Gap(1f),

            Spacer(),

            Badge(() => state.RendererName.Get()),

            Button("毛玻璃弹窗", () => state.DialogOpen.Set(true))
                .WithTooltip("打开带有实时 BackdropBlur 的模态弹窗"),

            Button(() => window.Theme.Get().IsDark ? "☀ 浅色" : "☾ 深色", window.ToggleTheme)
                .WithTooltip("一键切换深色 / 浅色主题")
                .WithTag("theme-toggle")
        ).Gap(10f),

        // Navigation tabs
        Row(
            Tabs(state.ActiveTab, "任务清单 (IME)", "控件与桌面集成", "多行编辑与万行列表", "图形与弹簧动画").WithTag("main-tabs"),
            Spacer(),
            Label("右键弹出菜单").FontSize(12f).NoWrap().Muted()
        ).Gap(12f),

        // Active page container
        Box(
            Show(() => state.ActiveTab.Get() == 0, () => new TodoPage(state)).FlexGrow(1f),
            Show(() => state.ActiveTab.Get() == 1, () => new ControlsPage(window, state)).FlexGrow(1f),
            Show(() => state.ActiveTab.Get() == 2, () => new RichPage(state)).FlexGrow(1f),
            Show(() => state.ActiveTab.Get() == 3, () => new GraphicsPage(state)).FlexGrow(1f)
        ).FlexGrow(1f),

        // Frosted-glass modal dialog on OverlayRoot
        Dialog(
            state.DialogOpen,
            "毛玻璃模态弹窗 (BackdropBlur)",
            body: () => Column(
                Label("此弹窗渲染在独立的 OverlayRoot 图层，背景实时执行 3-pass 高斯模糊（Vulkan GPU 与 CPU 软光栅逐像素一致）。")
                    .FontSize(14f),
                Label("支持点击遮罩或按 Esc 键关闭，并伴随进/离场动画。")
                    .FontSize(13f)
                    .Muted()
            ).Gap(8f),
            footer: () => Row(
                Spacer(),
                Button("关闭", () => state.DialogOpen.Set(false)),
                PrimaryButton("确认并提示", () =>
                {
                    state.DialogOpen.Set(false);
                    window.Toast("弹窗操作已确认！", ToastKind.Success);
                })
            ).Gap(10f))
    ).Padding(22f).Gap(14f);
}
