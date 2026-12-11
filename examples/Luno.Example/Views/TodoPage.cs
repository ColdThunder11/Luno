// Tab 0: Chinese IME TextInput, reactive progress bar, and keyed Todo list.

using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class TodoPage(AppState state) : Component
{
    public override Element Build() => Card(
        Row(
            TextInput(state.Draft, placeholder: "输入新任务（支持中文输入法、选区、Ctrl+C/V、回车添加）...", onSubmit: s => state.AddTodo(s))
                .Grow()
                .WithTag("todo-input"),
            PrimaryButton("+ 添加", () => state.AddTodo())
                .BindDisabled(() => string.IsNullOrWhiteSpace(state.Draft.Value))
                .WithTag("todo-add")
        ).Gap(10),

        Row(
            Tabs(state.Filter, "全部", "未完成", "已完成"),
            Spacer(),
            Label(() => $"已完成 {state.DoneCount.Value} / {state.Todos.Value.Count}")
                .FontSize(13)
                .Medium()
                .Muted()
        ).Gap(12),

        ProgressBar(() =>
        {
            int total = state.Todos.Value.Count;
            return total == 0 ? 0f : (float)state.DoneCount.Value / total;
        }, height: 7),

        ScrollView(
            ForEach(
                state.FilteredTodos,
                item => item.Id,
                item => Row(
                    Checkbox(item.Done, string.Empty),
                    Label(item.Title)
                        .FontSize(14)
                        .Grow()
                        .ThemeStyle((el, t) => el.Color(item.Done.Value ? t.TextMuted : t.Text)),
                    Button("删除", () => state.RemoveTodo(item.Id)).Padding(5, 10)
                )
                .Gap(8)
                .Padding(8, 12)
                .Radius(10)
                .Surface(),
                gap: 8)
        ).Grow().MinHeight(180)
    ).Grow();
}
