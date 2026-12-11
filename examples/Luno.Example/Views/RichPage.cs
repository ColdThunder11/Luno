// Tab 2: Multiline TextArea (IME + scrolling), SelectableText, and 10,000-row VirtualList.

using Luno.Text;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class RichPage(AppState state) : Component
{
    public override Element Build() => Column(
        Card(
            Row(
                Label("多行编辑器 (TextArea · 支持中文 IME 与滚动)").FontSize(14.5f).FontWeight(FontWeight.SemiBold),
                Spacer(),
                SelectableText("可拖拽选区并 Ctrl+C 复制的只读文本").FontSize(12.5f).Accent()
            ).Gap(10f),
            TextArea(state.Notes, placeholder: "输入多行笔记...").Height(104f)
        ).Padding(16f).Gap(10f),

        Card(
            Row(
                Label("10,000 行虚拟列表 (VirtualList)").FontSize(14.5f).FontWeight(FontWeight.SemiBold),
                Spacer(),
                Badge("仅挂载可见窗口 +2 行")
            ).Gap(10f),
            VirtualList(
                () => state.VirtualRows.Get(),
                rowHeight: 34f,
                (text, idx) => Row(
                    Badge($"#{idx + 1}"),
                    Label(text).FontSize(13f).NoWrap()
                )
                .Gap(10f)
                .Padding(4f, 10f)
                .Radius(8f)
                .ThemeStyle((el, t) => el.Background(idx % 2 == 0 ? t.Surface : t.CardBackground)))
                .FlexGrow(1f)
                .MinHeight(180f)
        ).Padding(16f).Gap(10f).FlexGrow(1f)
    ).Gap(12f).FlexGrow(1f);
}
