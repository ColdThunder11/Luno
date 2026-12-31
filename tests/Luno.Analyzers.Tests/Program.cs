using Luno.Analyzers;
using Luno.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

const string source = """
    using System;
    using Luno.Ui;
    using Luno.Reactive;
    using static Luno.Ui.Views;
    class Page : Component
    {
        public override Element Build()
        {
            var n = State(1);
            var rows = State<int[]>([1]);
            Reactive.NewEffect(() => Label("rebuild"));
            if (n.Get() > 0) return Label($"count {n.Value}");
            return Column(
                Label(n), Label(() => $"{n.Value}"), Label($"{n.Peek()}"),
                Button("ok", () => { if (n.Value == 0) n.Value++; }),
                ForEach(rows, x => Guid.NewGuid(), x => Label(x.ToString())));
        }
    }
    """;

const string ternaryAndFluentSource = """
    using Luno.Ui;
    using Luno.Reactive;
    using static Luno.Ui.Views;
    class ReactivePage : Component
    {
        public override Element Build()
        {
            var flag = State(true);
            var pad = State(8f);
            Element validLambda = Show(flag, () => flag.Get() ? Label("A") : Label("B"));
            Element badTernary = flag.Get() ? Label("Yes") : Label("No");
            return Column(
                validLambda,
                badTernary,
                Box().Padding(pad.Get()),
                Box().Padding(pad),
                Box().Padding(() => pad.Get()));
        }
    }
    """;

const string layoutBadSource = """
    using Luno.Ui;
    using Luno.Reactive;
    using static Luno.Ui.Views;
    class BadLayoutPage : Component
    {
        public override Element Build()
        {
            var text = State("hello");
            var val = State(10);
            return Column(
                // LUNO101: unconstrained ScrollView in Column
                ScrollView(Label("a")),
                // LUNO102: MinWidth > MaxWidth, negative Gap, NoEllipsis + MaxLines
                Row(Label("x")).Gap(-4f).MinWidth(200f).MaxWidth(100f),
                Label("conflict").MaxLines(1).NoEllipsis(),
                // LUNO103: NoEllipsis on TextArea
                TextArea(text).Height(80f).NoEllipsis(),
                // LUNO104: Spacer inside ScrollView and wrapped Row
                ScrollView(Label("top"), Spacer(), Label("bot")).Height(100f),
                Row(Label("a"), Spacer(), Label("b")).Wrap(true),
                // LUNO105: overwriting TextInput / NumberInput built-in KeyDown handler
                TextInput(text).OnKeyDown(_ => { }),
                NumberInput(val).OnFocusChanged(_ => { }),
                // LUNO106: NoWrap + Grow without MaxLines or clipping
                Row(Label("very long dynamic title").NoWrap().Grow(), Button("OK", () => { }))
            );
        }
    }
    """;

const string layoutGoodSource = """
    using Luno.Ui;
    using Luno.Reactive;
    using static Luno.Ui.Views;
    class GoodLayoutPage : Component
    {
        public override Element Build()
        {
            var text = State("hello");
            var input = TextInput(text);
            var prevKey = input.KeyDownHandler;
            input.OnKeyDown(e => prevKey?.Invoke(e));

            return Column(
                Row(
                    Label("标题：").NoWrap(),
                    Label("可省略的长文本标题").NoWrap().MaxLines(1).Grow(),
                    Spacer(),
                    Button("毛玻璃弹窗", () => { }).NoEllipsis()
                ).Gap(8f),
                ScrollView(Label("item 1"), Label("item 2")).Grow(),
                ScrollView(Label("fixed height")).Height(120f),
                Row(Label("tag 1"), Label("tag 2")).Wrap(true).Gap(6f),
                Box().MinWidth(80f).MaxWidth(240f).Padding(8f, 12f),
                input
            );
        }
    }
    """;

using var workspace = new AdhocWorkspace();
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
var project = workspace.AddProject("AnalyzerFixture", LanguageNames.CSharp)
    .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
    .AddMetadataReferences(references);

var doc = project.AddDocument("Page.cs", SourceText.From(source));
var diagnostics = await Analyze(doc, new ViewAnalyzer());

Test.Run("Reports reactive mistakes without flagging handlers, readers, lambdas or Peek", () =>
    Assert.Equal("LUNO001,LUNO002,LUNO003,LUNO004", string.Join(",", diagnostics.Select(d => d.Id).Order())));

var snapshot = diagnostics.Single(d => d.Id == "LUNO001");
var actions = new List<CodeAction>();
await new ReactiveArgumentFix().RegisterCodeFixesAsync(new CodeFixContext(doc, snapshot,
    (action, _) => actions.Add(action), CancellationToken.None));
var changes = (await actions.Single().GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>().Single();
var updated = changes.ChangedSolution.GetDocument(doc.Id)!;
var after = await Analyze(updated, new ViewAnalyzer());
Test.Run("LUNO001 fix compiles and removes the snapshot warning", () =>
    Assert.False(after.Any(d => d.Id == "LUNO001")));

var doc2 = project.AddDocument("ReactivePage.cs", SourceText.From(ternaryAndFluentSource));
var diag2 = await Analyze(doc2, new ViewAnalyzer());
Test.Run("Reports LUNO002 on untracked ternary Element branch and LUNO001 on fluent Padding", () =>
    Assert.Equal("LUNO001,LUNO002", string.Join(",", diag2.Select(d => d.Id).Order())));

var docBad = project.AddDocument("BadLayoutPage.cs", SourceText.From(layoutBadSource));
var diagBad = await Analyze(docBad, new ViewAnalyzer(), new LayoutAnalyzer());
Test.Run("LayoutAnalyzer reports LUNO101-LUNO106 on layout and widget pitfalls", () =>
{
    var ids = diagBad.Select(d => d.Id).Order().ToArray();
    Assert.True(ids.Contains("LUNO101"), $"missing LUNO101 in [{string.Join(", ", ids)}]");
    Assert.True(ids.Count(id => id == "LUNO102") == 3, $"expected 3 LUNO102 in [{string.Join(", ", ids)}]");
    Assert.True(ids.Contains("LUNO103"), $"missing LUNO103 in [{string.Join(", ", ids)}]");
    Assert.True(ids.Count(id => id == "LUNO104") == 2, $"expected 2 LUNO104 in [{string.Join(", ", ids)}]");
    Assert.True(ids.Count(id => id == "LUNO105") == 2, $"expected 2 LUNO105 in [{string.Join(", ", ids)}]");
    Assert.True(ids.Contains("LUNO106"), $"missing LUNO106 in [{string.Join(", ", ids)}]");
});

var docGood = project.AddDocument("GoodLayoutPage.cs", SourceText.From(layoutGoodSource));
var diagGood = await Analyze(docGood, new ViewAnalyzer(), new LayoutAnalyzer());
Test.Run("LayoutAnalyzer produces zero false positives on valid Luno layouts", () =>
    Assert.Equal("", string.Join(",", diagGood.Select(d => $"{d.Id}:{d.GetMessage()}"))));

const string perfBadSource = """
    using System.Collections.Generic;
    using System.Linq;
    using Luno.Ui;
    using Luno.Reactive;
    using static Luno.Ui.Views;
    class MutableTodo { public int Id; public string Name = ""; }
    record GoodTodo(int Id, string Name);
    class PerfPage : Component
    {
        public override Element Build()
        {
            var opacity = State(0.5f);
            var badRows = State<IReadOnlyList<MutableTodo>>([]);
            var goodRows = State<IReadOnlyList<GoodTodo>>([]);
            var src = new[] { 1, 2, 3 };
            return Column(
                // LUNO201: allocations inside OnCustomPaint and Canvas
                Box().OnCustomPaint((sc, el, scale, op) =>
                {
                    var arr = new float[16];
                    var copy = src.ToList();
                    _ = (arr, copy);
                }),
                Canvas((sc, rect, scale) =>
                {
                    var list = new List<int>();
                    _ = list;
                }),
                // LUNO202: single-property BindStyle instead of direct .Opacity(() => ...)
                Box().BindStyle(e => e.Opacity(opacity.Value)),
                // Valid multi-property BindStyle & direct .Opacity(...) -> no diagnostic
                Box().BindStyle(e => e.Opacity(opacity.Value).Width(100f)),
                Box().Opacity(() => opacity.Value),
                // LUNO203: ForEach on reference-equality class
                ForEach(badRows, x => x.Id, x => Label(x.Name)),
                // Valid ForEach on record & ForEachLive on mutable class -> no diagnostic
                ForEach(goodRows, x => x.Id, x => Label(x.Name)),
                ForEachLive(badRows, x => x.Id, (x, _) => Label(() => x.Value.Name))
            );
        }
    }
    """;

var docPerf = project.AddDocument("PerfPage.cs", SourceText.From(perfBadSource));
var diagPerf = await Analyze(docPerf, new PerformanceAnalyzer());
Test.Run("PerformanceAnalyzer reports LUNO201-LUNO203 without false positives", () =>
{
    var ids = diagPerf.Select(d => d.Id).Order().ToArray();
    Assert.Equal("LUNO201,LUNO201,LUNO201,LUNO202,LUNO203", string.Join(",", ids));
});

return Test.Exit();

static async Task<Diagnostic[]> Analyze(Document doc, params DiagnosticAnalyzer[] analyzers)
{
    var compilation = (await doc.Project.GetCompilationAsync())!;
    foreach (var diagnostic in compilation.GetDiagnostics())
        if (diagnostic.Severity == DiagnosticSeverity.Error) throw new Exception(diagnostic.ToString());
    return (await compilation.WithAnalyzers([.. analyzers]).GetAnalyzerDiagnosticsAsync()).ToArray();
}
