// Tab 2: Multiline TextArea (IME + scrolling), SelectableText, and 10,000-row VirtualList.

using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class RichPage(AppState state) : Component
{
    public override Element Build() => Column(
        Card(
            Row(
                Label("多行编辑器 (TextArea · 支持中文 IME 与滚动)").FontSize(14.5f).SemiBold(),
                Spacer(),
                SelectableText("可拖拽选区并 Ctrl+C 复制的只读文本").FontSize(12.5f).Accent()
            ).Gap(10),
            TextArea(state.Notes, placeholder: "输入多行笔记...").Height(104)
        ).Padding(16).Gap(10),

        Card(
            Row(
                Label("10,000 行虚拟列表 (VirtualList)").FontSize(14.5f).SemiBold(),
                Spacer(),
                Badge("仅挂载可见窗口 +2 行")
            ).Gap(10),
            VirtualList(
                state.VirtualRows,
                rowHeight: 34,
                (text, idx) => Row(
                    Badge($"#{idx + 1}"),
                    Label(text).FontSize(13).NoWrap()
                )
                .Gap(10)
                .Padding(4, 10)
                .Radius(8)
                .ThemeStyle((el, t) => el.Background(idx % 2 == 0 ? t.Surface : t.CardBackground)))
                .Grow()
                .MinHeight(180)
        ).Padding(16).Gap(10).Grow()
    ).Gap(12).Grow();
}
