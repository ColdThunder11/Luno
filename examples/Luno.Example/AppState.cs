// Cohesive reactive application state for Luno.Example.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Luno.Platform;
using Luno.Reactive;
using static Luno.Ui.Views;

namespace Luno.Example;

internal sealed record TodoItem(int Id, string Title, Signal<bool> Done);

internal sealed class AppState
{
    private int _nextTodoId = 4;
    private int _badgeNum;
    private ITrayIcon? _tray;

    // Navigation & global overlays
    public Signal<int> ActiveTab { get; } = State(0);
    public Signal<string> RendererName { get; }
    public Signal<bool> DialogOpen { get; } = State(false);
    public Signal<bool> TaskbarProgressOn { get; } = State(false);
    public Signal<bool> TrayVisible { get; } = State(false);
    public LunoWindow? MainWindow { get; set; }

    // Tab 0: Todo list
    public Signal<List<TodoItem>> Todos { get; } = State(new List<TodoItem>
    {
        new(1, "M1–M5：Vulkan 渲染管线、DirectWrite 中英文混排、保留式 UI 与中文 IME", State(true)),
        new(2, "M6–M7：毛玻璃弹窗、万行虚拟列表、增量脏矩形重绘与 ClearType 双源混合", State(true)),
        new(3, "M8：原生文件对话框、文件拖拽、无边框标题栏与系统托盘图标", State(false)),
    });
    public Signal<string> Draft { get; } = State("");
    public Signal<int> Filter { get; } = State(0);
    public Memo<int> DoneCount { get; }
    public Memo<IReadOnlyList<TodoItem>> FilteredTodos { get; }

    // Tab 1: Controls & desktop integration
    public Signal<bool> AutoSave { get; } = State(true);
    public Signal<bool> Notifications { get; } = State(true);
    public Signal<float> Volume { get; } = State(72f);
    public Signal<int> RenderPreset { get; } = State(0);
    public Signal<string> FileStatus { get; } = State("可将文件拖拽到窗口，或点击“打开文件...”测试原生对话框");
    public Signal<string> ClipStatus { get; } = State("右键窗口任意处可弹出 ContextMenu，悬停按钮查看 Tooltip");

    // Tab 2: Multiline TextArea & 10,000-row VirtualList
    public Signal<string> Notes { get; } = State(
        "欢迎体验 Luno TextArea 多行编辑器！\n支持中文输入法、自动换行、方向键上下跨行保持列位置、滚轮滚动与 剪贴板复制粘贴。");
    public Signal<IReadOnlyList<string>> VirtualRows { get; }

    // Tab 3: Graphics, Spring & micro-counter
    public Signal<int> Counter { get; } = State(3);
    public Signal<bool> SpringRight { get; } = State(false);
    public Scene.Image BadgeImage { get; } = BuildProceduralBadgeImage();
    public Signal<Scene.Image?> PreviewImage { get; }

    public AppState(bool forceCpu)
    {
        PreviewImage = State<Scene.Image?>(BadgeImage);
        RendererName = State(forceCpu ? "CPU (Luno.Raster)" : OperatingSystem.IsMacOS() ? "Metal" : "Vulkan");

        DoneCount = Computed(() =>
        {
            int n = 0;
            foreach (TodoItem item in Todos.Value)
            {
                if (item.Done.Value) n++;
            }
            return n;
        });

        FilteredTodos = Computed<IReadOnlyList<TodoItem>>(() =>
        {
            int f = Filter.Value;
            List<TodoItem> all = Todos.Value;
            if (f == 0) return all;
            var res = new List<TodoItem>(all.Count);
            foreach (TodoItem item in all)
            {
                bool done = item.Done.Value;
                if ((f == 1 && !done) || (f == 2 && done)) res.Add(item);
            }
            return res;
        });

        var rows = new string[10_000];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = $"虚拟列表条目 #{i + 1:D5} · O(可见行数) 恒定节点挂载，10,000 行丝滑滚动";
        }
        VirtualRows = State<IReadOnlyList<string>>(rows);
    }

    public void AddTodo(string? raw = null)
    {
        string text = (raw ?? Draft.Peek()).Trim();
        if (text.Length == 0) return;
        Todos.Value = [.. Todos.Peek(), new(_nextTodoId++, text, State(false))];
        Draft.Value = string.Empty;
    }

    public void RemoveTodo(int id) =>
        Todos.Value = Todos.Peek().Where(t => t.Id != id).ToList();

    public void HandleDroppedFiles(LunoWindow window, string[] paths)
    {
        string summary = paths.Length == 1
            ? $"已拖入文件：{Path.GetFileName(paths[0])}"
            : $"已拖入 {paths.Length} 个文件：{Path.GetFileName(paths[0])} 等";
        if (paths.Length > 0 && TryLoadPreviewImage(paths[0]))
        {
            summary += "（已用系统原生解码预览至“图形”页）";
        }
        FileStatus.Value = summary;
        window.Toast(summary, Ui.ToastKind.Success);
    }

    public bool TryLoadPreviewImage(string path)
    {
        if (Ui.ImageLoader.TryFromFile(path) is { W: > 0, H: > 0 } img)
        {
            PreviewImage.Value = img;
            return true;
        }
        return false;
    }

    public void CycleAppBadge()
    {
        _badgeNum = (_badgeNum + 1) % 5;
        string label = _badgeNum == 0 ? string.Empty : _badgeNum == 4 ? "99+" : _badgeNum.ToString();
        _tray?.SetBadge(label);
        App.Icon.SetBadge(label);
        ClipStatus.Value = label.Length == 0 ? "已清除托盘/状态栏角标" : $"已设置托盘/状态栏角标：{label}";
    }

    public void ToggleTrayVisible()
    {
        if (_tray is { } existing)
        {
            existing.Dispose();
            _tray = null;
            TrayVisible.Value = false;
            ClipStatus.Value = "已移除托盘/状态栏图标（关闭窗口将直接退出）";
            return;
        }

        ITrayIcon tray = App.CreateTrayIcon(
            "Luno Example · 托盘/状态栏图标",
            onClick: () =>
            {
                MainWindow?.Native.Show();
                MainWindow?.Toast("已通过托盘/状态栏图标唤起主窗口", Ui.ToastKind.Info);
            });
        if (BadgeImage.Pix is { Length: > 0 } pix)
        {
            tray.SetIcon(pix, BadgeImage.W, BadgeImage.H);
        }
        tray.SetMenu(
            new TrayMenuItem("显示主窗口", () => MainWindow?.Native.Show()),
            new TrayMenuItem("切换深色 / 浅色主题", () => MainWindow?.ToggleTheme()),
            new TrayMenuItem("发送原生系统通知", () => App.Notify("Luno 托盘通知", "来自 Windows 托盘 / macOS 顶部状态栏菜单！")),
            TrayMenuItem.Separator,
            new TrayMenuItem("退出 Luno Example", App.Quit));
        _tray = tray;
        TrayVisible.Value = true;
        ClipStatus.Value = "已手动注册 Windows 托盘 / macOS 顶部状态栏图标";
    }

    public void ToggleTaskbarProgress()
    {
        TaskbarProgressOn.Value = !TaskbarProgressOn.Peek();
        if (TaskbarProgressOn.Peek())
        {
            double frac = Volume.Peek() / 100.0;
            App.Icon.SetProgress(AppIconProgressState.Normal, frac);
            ClipStatus.Value = $"任务栏/Dock 进度条已开启：{Math.Round(frac * 100)}%";
        }
        else
        {
            App.Icon.SetProgress(AppIconProgressState.None);
            ClipStatus.Value = "已清除任务栏/Dock 进度条";
        }
    }

    private static Scene.Image BuildProceduralBadgeImage()
    {
        const int w = 64, h = 64;
        byte[] rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float nx = (x - 31.5f) / 28f;
                float ny = (y - 31.5f) / 28f;
                float d = MathF.Sqrt(nx * nx + ny * ny);
                int off = (y * w + x) * 4;
                rgba[off] = (byte)Math.Clamp((int)(70 + x * 2.5f), 0, 255);
                rgba[off + 1] = (byte)Math.Clamp((int)(120 + (64 - y) * 1.8f), 0, 255);
                rgba[off + 2] = 250;
                rgba[off + 3] = 255;
                if (d < 0.72f && d > 0.44f)
                {
                    rgba[off] = rgba[off + 1] = rgba[off + 2] = 255;
                }
            }
        }
        return new Scene.Image { W = w, H = h, Pix = rgba };
    }
}
