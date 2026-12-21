// Tab 2: Multiline TextArea (IME + scrolling), SelectableText, and 10,000-row VirtualList.

using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class RichPage(AppState state) : Component
{
    public override Element Build() => Column(
        Card(
            Row(
                Label("多行编辑器 (TextArea · 支持中文 IME 与滚动)").FontSize(14.5f).SemiBold().Grow(),
                SelectableText("可拖拽选区并复制的只读文本").FontSize(12.5f).Accent().NoShrink()
            ).Gap(10),
            TextArea(state.Notes, placeholder: "输入多行笔记...").Height(84)
        ).Padding(14).Gap(8).NoShrink(),

        Card(
            Row(
                Label("10,000 行虚拟列表 (VirtualList)").FontSize(14.5f).SemiBold().Grow(),
                Badge("仅挂载可见窗口 +2 行").NoShrink()
            ).Gap(10),
            VirtualList(
                state.VirtualRows,
                rowHeight: 34,
                (text, idx) => Row(
                    Badge($"#{idx + 1}").NoShrink(),
                    Label(text).FontSize(13).NoWrap().MaxLines(1).Grow()
                )
                .Gap(10)
                .Padding(4, 10)
                .Radius(8)
                .ThemeStyle((el, t) => el.Background(idx % 2 == 0 ? t.Surface : t.CardBackground)))
                .Grow()
                .MinHeight(68)
        ).Padding(14).Gap(8).Grow()
    ).Gap(10).Grow();
}
