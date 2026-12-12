// Top-level application shell: header bar, tab navigation, Match page router, and modal dialog.

using Luno.Core;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class MainView(LunoWindow window, AppState state) : Component
{
    public override Element Build() => Column(
        // Top header bar
        Row(
            Row(Label("L").FontSize(18).Bold().Color(Color.White).NoWrap())
                .Size(36, 36)
                .Radius(10)
                .Justify(Justify.Center)
                .NoShrink()
                .Gradient(Color.Hex(0x4084FF), Color.Hex(0xA84CE0), 135),

            Column(
                Label("Luno Example").FontSize(18).Bold(),
                Label(OperatingSystem.IsMacOS()
                    ? "纯 C# .NET 10 · CoreText · Metal / CPU"
                    : "纯 C# .NET 10 NativeAOT · DirectWrite · Vulkan 1.3 / CPU").FontSize(12).NoWrap().Muted()
            ).Gap(1),

            Spacer(),

            Badge(state.RendererName),

            Button("毛玻璃弹窗", () => state.DialogOpen.Value = true)
                .WithTooltip("打开带有实时 BackdropBlur 的模态弹窗"),

            Button(() => window.Theme.Value.IsDark ? "☀ 浅色" : "☾ 深色", window.ToggleTheme)
                .WithTooltip("一键切换深色 / 浅色主题")
                .WithTag("theme-toggle")
        ).Gap(10),

        // Navigation tabs
        Row(
            Tabs(state.ActiveTab, "任务清单 (IME)", "控件与桌面集成", "多行编辑与万行列表", "图形与弹簧动画").WithTag("main-tabs"),
            Spacer(),
            Label("右键弹出菜单").FontSize(12).NoWrap().Muted()
        ).Gap(12),

        // Multi-branch reactive page switcher
        Match(state.ActiveTab, tab => tab switch
        {
            0 => new TodoPage(state),
            1 => new ControlsPage(window, state),
            2 => new RichPage(state),
            _ => new GraphicsPage(state),
        }).Grow(),

        // Frosted-glass modal dialog on OverlayRoot
        Dialog(
            state.DialogOpen,
            "毛玻璃模态弹窗 (BackdropBlur)",
            body: () => Column(
                Label("此弹窗渲染在独立的 OverlayRoot 图层，背景实时执行 3-pass 高斯模糊（Vulkan GPU 与 CPU 软光栅逐像素一致）。")
                    .FontSize(14),
                Label("支持点击遮罩或按 Esc 键关闭，并伴随进/离场动画。")
                    .FontSize(13)
                    .Muted()
            ).Gap(8),
            footer: () => Row(
                Spacer(),
                Button("关闭", () => state.DialogOpen.Value = false),
                PrimaryButton("确认并提示", () =>
                {
                    state.DialogOpen.Value = false;
                    window.Toast("弹窗操作已确认！", ToastKind.Success);
                })
            ).Gap(10))
    ).Padding(22).Gap(14);
}
