using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

internal sealed class TodoPage(AppState state) : Component
{
    private static readonly Modifier RowStyle = Modifier.Create().Gap(8).Padding(8, 12).Radius(10).Surface();

    public override Element Build() => Card(
        InputBar(),
        FilterBar(),
        ProgressBar(Progress, height: 7),
        ScrollView(
            ForEach(state.FilteredTodos, key: item => item.Id, render: TodoRow,
                empty: () => EmptyState("没有符合当前筛选条件的任务"), gap: 8)
        ).Grow().MinHeight(180)
    ).Grow();

    private Element InputBar() => Row(
        TextInput(state.Draft)
            .Placeholder("输入新任务（支持中文输入法、选区、复制粘贴、回车添加）...")
            .OnSubmit(state.AddTodo)
            .Grow()
            .WithTag("todo-input"),
        PrimaryButton("+ 添加", () => state.AddTodo())
            .Disabled(() => string.IsNullOrWhiteSpace(state.Draft.Value))
            .WithTag("todo-add")
    ).Gap(10);

    private Element FilterBar() => Row(
        Tabs(state.Filter, "全部", "未完成", "已完成"),
        Spacer(),
        Label(() => $"已完成 {state.DoneCount.Value} / {state.Todos.Value.Count}")
            .FontSize(13).Medium().Muted()
    ).Gap(12);

    private float Progress()
    {
        int total = state.Todos.Value.Count;
        return total == 0 ? 0 : (float)state.DoneCount.Value / total;
    }

    private Element TodoRow(TodoItem item) => Row(
        Checkbox(item.Done),
        Label(item.Title).Body().Grow().Muted(item.Done).Strikethrough(item.Done),
        Button("删除", () => state.RemoveTodo(item.Id)).Danger().Padding(5, 10)
    ).Apply(RowStyle);
}
