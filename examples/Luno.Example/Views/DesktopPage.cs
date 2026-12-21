using Luno.Platform;
using Luno.Reactive;
using Luno.Ui;
using static Luno.Ui.Views;

namespace Luno.Example.Views;

/// <summary>In-memory desktop controls demo. It never performs filesystem operations.</summary>
internal sealed class DesktopPage : Component
{
    private sealed record Entry(int Id, string Name, string Kind, int Size);
    private readonly SelectionModel<int> _selection = new();
    private readonly SelectionModel<string> _folders = new(false);
    private readonly Signal<string> _folder = State("设计稿");
    private readonly Signal<int> _mode = State(0);
    private readonly Signal<string> _status = State("拖到左侧目录试试 · 双击名称可编辑");
    private readonly Signal<IReadOnlyList<string>> _tabs = State<IReadOnlyList<string>>(["设计稿", "资料库"]);
    private readonly string[] _locations = ["设计稿", "资料库", "归档"];
    private readonly Dictionary<string, IReadOnlyList<Entry>> _data = new();
    private readonly Signal<int> _revision = State(0);

    private IReadOnlyList<Entry> Items()
    {
        _ = _revision.Get();
        return _data.GetValueOrDefault(_folder.Get()) ?? [];
    }

    private void Open(string folder)
    {
        if (!_tabs.Peek().Contains(folder)) _tabs.Set([.. _tabs.Peek(), folder]);
        _folder.Set(folder);
    }

    public override Element Build()
    {
        string[] names = ["工作区布局", "交互说明", "项目计划", "视觉规范", "调研记录", "发布清单"];
        string[] types = ["fig", "md", "csv"];
        foreach (var folder in _locations)
        {
            int count = folder == "设计稿" ? 10_000 : folder == "资料库" ? 32 : 0;
            _data[folder] = Enumerable.Range(0, count).Select(i =>
                new Entry(i, $"{names[i % names.Length]} {i + 1:0000}.{types[i % 3]}",
                    types[i % 3].ToUpperInvariant(), (i * 73 + 42) % 2048)).ToArray();
        }
        Watch(_folder, (next, _) => { _selection.Clear(); _folders.Select(next); });
        var treeState = new TreeViewState<string>();
        treeState.Restore(["工作区"]);
        _folders.Select(_folder.Peek());
        var sidebar = TreeView<string,string>(() => ["工作区"], f => f,
            _ => _locations, f => f == "工作区",
            f => Label(f).MaxLines(1).Padding(5).DropTarget(e =>
            {
                _status.Set($"已接收 {e.Data.Files?.Count ?? _selection.Selected.Count} 项 → {f}（仅演示）");
            }, e => e.Data.Files != null || e.Data.Value is Entry ? DropOperation.Copy : DropOperation.None),
            _folders, treeState, f => { if (f != "工作区") Open(f); }, rowHeight: 34);
        Watch(() => _folders.Selected, (set, _) =>
        {
            if (set.Count == 1 && _locations.Contains(set.First())) Open(set.First());
        });

        var toggle = new Command("切换视图", () => _mode.Set(1 - _mode.Peek()));
        var toolbar = Row(
            Breadcrumb<string,string>(() => ["工作区", _folder.Get()], f => f, f => f,
                f => Open(f == "工作区" ? "设计稿" : f)),
            Spacer(), Tabs(_mode, "列表", "网格").WithTag("desktop-modes")).Gap(8).NoShrink();
        var tabs = TabView(_tabs, f => f, f => f, _folder, _ =>
            Match(_mode, mode => mode == 0 ? Table() : Tiles()).Grow(),
            add: () => Open(_locations.FirstOrDefault(f => !_tabs.Peek().Contains(f)) ?? "设计稿"),
            canClose: _ => _tabs.Get().Count > 1);
        return Column(toolbar,
            SplitView(Column(Label("位置").Caption().Muted().Padding(6), sidebar.Grow()).Padding(6).Surface(),
                tabs, new SplitViewState(154), min: 105, max: 250, otherMin: 320).Grow(),
            Row(Label(() => $"{Items().Count:N0} 项 · 已选 {_selection.Selected.Count} 项").Caption(),
                Spacer(), Label(_status).Caption().Muted()).Height(24).NoShrink())
            .Gap(8).Grow().BindCommand(Shortcut.Primary(Key.D1), toggle);
    }

    private Element Name(Entry item)
    {
        var text = State(item.Name);
        return EditableLabel(text, s => !string.IsNullOrWhiteSpace(s), name =>
        {
            string folder = _folder.Peek();
            _data[folder] = Items().Select(e => e.Id == item.Id ? e with { Name = name } : e).ToArray();
            _revision.Update(n => n + 1);
        }, selectStem: true).Draggable(() => new(item));
    }

    private Element Table()
    {
        var state = new DataGridState<Entry>(
            new("名称", 300, Name, (a,b) => string.CompareOrdinal(a.Name, b.Name)),
            new("类型", 98, e => Badge(e.Kind), (a,b) => string.CompareOrdinal(a.Kind, b.Kind)),
            new("大小", 130, e => Label($"{e.Size:N0} KB").Muted(), (a,b) => a.Size.CompareTo(b.Size)));
        return DataGrid(Items, e => e.Id, _selection, state, e => _status.Set(e.Name), 36).Grow();
    }

    private Element Tiles() => VirtualGrid(Items, e => e.Id, _selection,
        e => Column(Badge(e.Kind).Width(62).Height(38).Center(), Label(e.Name).FontSize(12).MaxLines(2))
            .AlignItems(Align.Center).Justify(Justify.Center).Gap(8).Padding(6).Draggable(() => new(e)),
        130, 104, e => _status.Set(e.Name)).Grow();
}
