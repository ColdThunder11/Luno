using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Luno.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ViewAnalyzer : DiagnosticAnalyzer
{
    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, "Luno.Ui", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor Snapshot = Rule("LUNO001", "Untracked view argument",
        "Use a lambda for a reactive argument to '{0}', or Peek() for an intentional snapshot");
    private static readonly DiagnosticDescriptor Branch = Rule("LUNO002", "Untracked view condition",
        "Use Show or Match for a reactive branch, or Peek() for an intentional snapshot");
    private static readonly DiagnosticDescriptor Rebuild = Rule("LUNO003", "View construction in an effect",
        "Creating '{0}' inside NewEffect can rebuild the view on every update");
    private static readonly DiagnosticDescriptor Unstable = Rule("LUNO004", "Unstable row identity",
        "Use a stable item key instead of generating a new key on each update");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Snapshot, Branch, Rebuild, Unstable);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterOperationAction(AnalyzeCall, OperationKind.Invocation);
        context.RegisterSyntaxNodeAction(AnalyzeIf, SyntaxKind.IfStatement);
        context.RegisterSyntaxNodeAction(AnalyzeConditional, SyntaxKind.ConditionalExpression);
    }

    private static bool IsViewBuilder(ISymbol? symbol) =>
        symbol is IMethodSymbol method && method.ReturnType.ToDisplayString() == "Luno.Ui.Element";

    private static bool ReadsSignal(SyntaxNode expression, SemanticModel model, CancellationToken token)
    {
        foreach (var member in expression.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax)
                     .OfType<MemberAccessExpressionSyntax>())
        {
            if (member.Name.Identifier.ValueText is not ("Value" or "Get")) continue;
            var type = model.GetSymbolInfo(member, token).Symbol?.ContainingType;
            if (type?.OriginalDefinition.ToDisplayString() is "Luno.Reactive.Signal<T>" or "Luno.Reactive.Memo<T>"
                or "Luno.Reactive.IReader<T>") return true;
        }
        return false;
    }

    private static void AnalyzeIf(SyntaxNodeAnalysisContext context)
    {
        var condition = ((IfStatementSyntax)context.Node).Condition;
        if (IsViewBuilder(context.SemanticModel.GetEnclosingSymbol(condition.SpanStart, context.CancellationToken))
            && ReadsSignal(condition, context.SemanticModel, context.CancellationToken))
            context.ReportDiagnostic(Diagnostic.Create(Branch, condition.GetLocation()));
    }

    private static void AnalyzeConditional(SyntaxNodeAnalysisContext context)
    {
        var ternary = (ConditionalExpressionSyntax)context.Node;
        var model = context.SemanticModel;
        var token = context.CancellationToken;
        if (model.GetTypeInfo(ternary, token).Type?.ToDisplayString() != "Luno.Ui.Element") return;
        var enclosing = model.GetEnclosingSymbol(ternary.SpanStart, token);
        if (enclosing is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction }) return;
        if (IsViewBuilder(enclosing) && ReadsSignal(ternary.Condition, model, token))
            context.ReportDiagnostic(Diagnostic.Create(Branch, ternary.Condition.GetLocation()));
    }

    private static void AnalyzeCall(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        string owner = method.ContainingType.ToDisplayString();
        if (owner is not ("Luno.Ui.Views" or "Luno.Ui.Element" or "Luno.Ui.ElementExtensions")) return;

        if (owner == "Luno.Ui.Views" && method.Name is "ForEach" or "ForEachLive")
        {
            var key = call.Arguments.FirstOrDefault(a => a.Parameter?.Name is "key" or "keySelector");
            if (key != null && key.Value.DescendantsAndSelf().OfType<IInvocationOperation>().Any(i =>
                i.TargetMethod.ToDisplayString() == "System.Guid.NewGuid()" ||
                (i.TargetMethod.ContainingType.ToDisplayString() == "System.Random" && i.TargetMethod.Name.StartsWith("Next", StringComparison.Ordinal))))
                context.ReportDiagnostic(Diagnostic.Create(Unstable, key.Syntax.GetLocation()));
        }

        if (owner == "Luno.Ui.Views" && IsViewBuilder(method))
        {
            for (var parent = call.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is not IAnonymousFunctionOperation lambda) continue;
                if (lambda.Parent?.Parent?.Parent is IInvocationOperation effect &&
                    effect.TargetMethod.Name == "NewEffect" && effect.TargetMethod.ContainingType.ToDisplayString() == "Luno.Reactive.Reactive")
                    context.ReportDiagnostic(Diagnostic.Create(Rebuild, call.Syntax.GetLocation(), method.Name));
                break;
            }
        }

        if (method.Name is not ("Text" or "Label" or "Badge" or "Button" or "PrimaryButton"
            or "Width" or "Height" or "MinWidth" or "MaxWidth" or "MinHeight" or "MaxHeight"
            or "Size" or "Padding" or "Margin" or "Radius" or "Gap" or "Grow"
            or "FontSize" or "LineHeight" or "Color" or "Background" or "Visible" or "Disabled"
            or "Opacity" or "Scale" or "Muted" or "Strikethrough" or "NoWrap" or "NoEllipsis" or "Italic" or "Wrap")) return;
        if (method.Name is "Size" or "Padding" or "Margin")
        {
            int explicitArgs = call.Arguments.Count(a => !a.IsImplicit && (!method.IsExtensionMethod || a.Parameter?.Ordinal > 0));
            if (explicitArgs != 1) return;
        }
        int targetOrdinal = method.IsExtensionMethod ? 1 : 0;
        var arg = call.Arguments.FirstOrDefault(a => !a.IsImplicit && a.Parameter?.Ordinal == targetOrdinal);
        if (arg?.Syntax is not ArgumentSyntax { NameColon: null } syntax || arg.Parameter?.Type.TypeKind == TypeKind.Delegate
            || arg.Parameter?.Type is INamedTypeSymbol { IsGenericType: true }) return;
        var model = call.SemanticModel!;
        if (IsViewBuilder(model.GetEnclosingSymbol(syntax.SpanStart, context.CancellationToken))
            && ReadsSignal(syntax.Expression, model, context.CancellationToken))
            context.ReportDiagnostic(Diagnostic.Create(Snapshot, syntax.Expression.GetLocation(), method.Name));
    }
}
