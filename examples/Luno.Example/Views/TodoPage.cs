// Tab 0: Chinese IME TextInput, reactive progress bar, and keyed Todo list.

using Luno.Text;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class TodoPage(AppState state) : Component
{
    public override Element Build() => Card(
        Row(
            TextInput(state.Draft, placeholder: "输入新任务（支持中文输入法、选区、Ctrl+C/V、回车添加）...", onSubmit: s => state.AddTodo(s))
                .FlexGrow(1f)
                .WithTag("todo-input"),
            PrimaryButton("+ 添加", () => state.AddTodo())
                .BindDisabled(() => string.IsNullOrWhiteSpace(state.Draft.Get()))
                .WithTag("todo-add")
        ).Gap(10f),

        Row(
            Tabs(state.Filter, "全部", "未完成", "已完成"),
            Spacer(),
            Label(() => $"已完成 {state.DoneCount.Get()} / {state.Todos.Get().Count}")
                .FontSize(13f)
                .FontWeight(FontWeight.Medium)
                .Muted()
        ).Gap(12f),

        ProgressBar(() =>
        {
            int total = state.Todos.Get().Count;
            return total == 0 ? 0f : (float)state.DoneCount.Get() / total;
        }, height: 7f),

        ScrollView(
            ForEach(
                () => state.FilteredTodos.Get(),
                item => item.Id,
                item => Row(
                    Checkbox(item.Done, string.Empty),
                    Label(item.Title)
                        .FontSize(14f)
                        .FlexGrow(1f)
                        .ThemeStyle((el, t) => el.Color(item.Done.Get() ? t.TextMuted : t.Text)),
                    Button("删除", () => state.RemoveTodo(item.Id))
                        .Padding(5f, 10f)
                )
                .Gap(8f)
                .Padding(8f, 12f)
                .Radius(10f)
                .Surface(),
                gap: 8f)
        ).FlexGrow(1f).MinHeight(180f)
    ).FlexGrow(1f);
}
