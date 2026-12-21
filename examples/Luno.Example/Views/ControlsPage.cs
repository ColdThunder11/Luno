// Tab 1: Controls, overlays, native OS notifications, taskbar/Dock icon, file dialog, and clipboard.

using System;
using System.IO;
using Luno.Platform;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class ControlsPage(LunoWindow window, AppState state) : Component
{
    public override Element Build()
    {
        // Live Vue-style Watch: dragging the volume slider automatically updates Taskbar/Dock progress when enabled.
        Watch(state.Volume, (vol, _) =>
        {
            if (state.TaskbarProgressOn.Peek())
            {
                App.Icon.SetProgress(AppIconProgressState.Normal, vol / 100.0);
            }
        });

        return Card(
            Label("交互控件、浮层与桌面系统集成").Heading().NoShrink(),

            ScrollView(
                Column(
                    Wrap(
                        Switch(state.AutoSave, "自动保存工作区"),
                        Switch(state.Notifications, "Toast 通知提示"),
                        Row(
                            Label("预设：").FontSize(13).NoWrap().NoShrink().Muted(),
                            Select(state.RenderPreset, ["高性能 Vulkan", "省电局部重绘", "纯 CPU 软光栅"]).Width(175)
                        ).Gap(8).AlignItems(Align.Center).NoShrink()
                    ).Gap(12),

                    Divider(),

                    Column(
                        Row(
                            Label("滑块与进度条（支持鼠标拖拽与 ← → 方向键）").FontSize(13.5f).Grow(),
                            Badge(state.Volume, v => $"{MathF.Round(v):0}%").NoShrink()
                        ).Gap(8),
                        Slider(state.Volume, 0, 100),
                        ProgressBar(state.Volume, max: 100, height: 8)
                    ).Gap(8),

                    Divider(),

                    Column(
                        Wrap(
                            PrimaryButton("打开毛玻璃弹窗", () => state.DialogOpen.Value = true),
                            Button("应用内 Toast", () => window.Toast("这是一条应用内自动消失的 Toast 通知")),
                            Button("系统原生通知", SendNativeNotification)
                                .WithTooltip("通过当前桌面的通知中心发送消息"),
                            Button("托盘/状态栏角标", state.CycleAppBadge)
                                .WithTooltip("循环设置 Windows 右下角托盘图标 / macOS 顶部状态栏角标"),
                            Button(() => state.TrayVisible.Value ? "移除托盘图标" : "注册托盘图标", state.ToggleTrayVisible)
                                .WithTooltip("默认不注册托盘；点击可手动注册或移除 Windows 托盘 / macOS 顶部状态栏图标"),
                            Button("任务栏/Dock 进度", state.ToggleTaskbarProgress)
                                .WithTooltip("按当前滑块百分比切换 Windows 任务栏 / macOS Dock 进度条"),
                            Button("打开文件...", PickFile)
                                .WithTooltip("调用操作系统原生文件对话框"),
                            Button("复制剪贴板", CopySampleText)
                        ).Gap(10),

                        Label(state.FileStatus).FontSize(12.5f).Accent(),
                        Label(state.ClipStatus).FontSize(12.5f).Muted()
                    ).Gap(8)
                ).Gap(14)
            ).Grow()
        ).Grow();
    }

    private void SendNativeNotification()
    {
        if (!App.Capabilities.Notifications)
        {
            window.Toast("当前桌面未提供系统通知，已改用应用内提示");
            return;
        }
        bool ok = App.Notify(
            "Luno 原生系统通知",
            "这条消息由当前桌面的通知中心发送。",
            NotificationIcon.Info,
            id: "luno-demo-notify");
        state.ClipStatus.Value = ok ? "已发送原生系统通知（请查看屏幕右下角/通知中心）" : "当前环境未接受系统通知";
    }

    private void PickFile()
    {
        if (!App.Capabilities.FileDialogs)
        {
            window.Toast("当前桌面没有可用的文件选择器");
            return;
        }
        string? picked = window.OpenFile("选择图片或文件", "图片文件 (*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|所有文件 (*.*)|*.*");
        if (picked is null) return;
        bool loadedImg = state.TryLoadPreviewImage(picked);
        state.FileStatus.Value = loadedImg
            ? $"已通过原生 WIC/ImageIO 解码图片：{Path.GetFileName(picked)}（前往“图形”页查看）"
            : "已选择文件：" + picked;
        window.Toast("已选择：" + Path.GetFileName(picked), ToastKind.Success);
    }

    private void CopySampleText()
    {
        const string sample = "来自 Luno.Example 的中文剪贴板内容 · 2026";
        App.Clipboard.WriteText(sample);
        state.ClipStatus.Value = "已写入剪贴板：" + sample;
        window.Toast("已写入系统剪贴板", ToastKind.Success);
    }
}
