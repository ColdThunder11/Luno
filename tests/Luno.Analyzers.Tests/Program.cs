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
using var workspace = new AdhocWorkspace();
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
var project = workspace.AddProject("AnalyzerFixture", LanguageNames.CSharp)
    .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
    .AddMetadataReferences(references);
var doc = project.AddDocument("Page.cs", SourceText.From(source));
var diagnostics = await Analyze(doc);

Test.Run("Reports reactive mistakes without flagging handlers, readers, lambdas or Peek", () =>
    Assert.Equal("LUNO001,LUNO002,LUNO003,LUNO004", string.Join(",", diagnostics.Select(d => d.Id).Order())));

var snapshot = diagnostics.Single(d => d.Id == "LUNO001");
var actions = new List<CodeAction>();
await new ReactiveArgumentFix().RegisterCodeFixesAsync(new CodeFixContext(doc, snapshot,
    (action, _) => actions.Add(action), CancellationToken.None));
var changes = (await actions.Single().GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>().Single();
var updated = changes.ChangedSolution.GetDocument(doc.Id)!;
var after = await Analyze(updated);
Test.Run("LUNO001 fix compiles and removes the snapshot warning", () =>
    Assert.False(after.Any(d => d.Id == "LUNO001")));
return Test.Exit();

static async Task<Diagnostic[]> Analyze(Document doc)
{
    var compilation = (await doc.Project.GetCompilationAsync())!;
    foreach (var diagnostic in compilation.GetDiagnostics())
        if (diagnostic.Severity == DiagnosticSeverity.Error) throw new Exception(diagnostic.ToString());
    return (await compilation.WithAnalyzers([new ViewAnalyzer()]).GetAnalyzerDiagnosticsAsync()).ToArray();
}
