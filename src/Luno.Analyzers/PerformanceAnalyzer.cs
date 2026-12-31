using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Luno.Analyzers;

/// <summary>
/// Compile-time performance guardrails for Luno.Ui.
/// Surfaces per-frame allocations in custom paint callbacks, single-property BindStyle calls
/// that can use value-short-circuiting fluent bindings, and ForEach snapshots lacking value equality.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PerformanceAnalyzer : DiagnosticAnalyzer
{
    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, "Luno.Ui.Performance", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor PaintAllocation = Rule(
        "LUNO201",
        "Heap allocation inside per-frame paint callback",
        "Avoid allocating '{0}' inside '{1}'; hoist or reuse a buffer outside the paint callback to keep render frames allocation-free");

    private static readonly DiagnosticDescriptor SinglePropBindStyle = Rule(
        "LUNO202",
        "Single-property BindStyle can use direct reactive binding",
        "Replace single-property BindStyle calling '{0}' with the direct reactive '.{0}(() => ...)' overload so equal values short-circuit via Reactive.Bind");

    private static readonly DiagnosticDescriptor ReferenceEqualityForEach = Rule(
        "LUNO203",
        "ForEach item type uses reference equality",
        "ForEach item type '{0}' does not override Equals; replacing snapshots will rebuild every row — use a record/value type or switch to ForEachLive");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        PaintAllocation,
        SinglePropBindStyle,
        ReferenceEqualityForEach);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        IMethodSymbol method = call.TargetMethod;
        string owner = method.ContainingType.ToDisplayString();

        if ((owner == "Luno.Ui.Element" && method.Name == "OnCustomPaint")
            || (owner == "Luno.Ui.Views" && method.Name == "Canvas"))
        {
            CheckPaintCallbackAllocations(context, call, method.Name);
            return;
        }

        if (owner == "Luno.Ui.Element" && method.Name == "BindStyle")
        {
            CheckSinglePropertyBindStyle(context, call);
            return;
        }

        if (owner == "Luno.Ui.Views" && method.Name == "ForEach")
        {
            CheckForEachValueEquality(context, call);
        }
    }

    private static void CheckPaintCallbackAllocations(
        OperationAnalysisContext context,
        IInvocationOperation call,
        string callbackHost)
    {
        IAnonymousFunctionOperation? lambda = FindFirstLambdaArg(call);
        if (lambda is null) return;

        foreach (IOperation op in lambda.Body.DescendantsAndSelf())
        {
            // Skip nested lambdas (e.g. deferred callbacks)
            if (IsInsideNestedLambda(op, lambda)) continue;

            if (op is IArrayCreationOperation arr)
            {
                string elemName = (arr.Type as IArrayTypeSymbol)?.ElementType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? "array";
                context.ReportDiagnostic(Diagnostic.Create(
                    PaintAllocation,
                    arr.Syntax.GetLocation(),
                    $"{elemName}[]",
                    callbackHost));
            }
            else if (op is IObjectCreationOperation obj && obj.Type is INamedTypeSymbol nt)
            {
                string def = nt.OriginalDefinition.ToDisplayString();
                if (def is "System.Collections.Generic.List<T>"
                    or "System.Collections.Generic.Dictionary<TKey, TValue>"
                    or "System.Collections.Generic.HashSet<T>"
                    or "System.Text.StringBuilder")
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        PaintAllocation,
                        obj.Syntax.GetLocation(),
                        nt.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                        callbackHost));
                }
            }
            else if (op is IInvocationOperation inv
                && inv.TargetMethod.ContainingType.ToDisplayString() == "System.Linq.Enumerable"
                && inv.TargetMethod.Name is "ToArray" or "ToList" or "ToHashSet" or "ToDictionary")
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    PaintAllocation,
                    inv.Syntax.GetLocation(),
                    $"Enumerable.{inv.TargetMethod.Name}()",
                    callbackHost));
            }
        }
    }

    private static void CheckSinglePropertyBindStyle(OperationAnalysisContext context, IInvocationOperation call)
    {
        IAnonymousFunctionOperation? lambda = FindFirstLambdaArg(call);
        if (lambda is null || lambda.Symbol.Parameters.Length != 1) return;
        IParameterSymbol elParam = lambda.Symbol.Parameters[0];

        // Extract the single statement/expression inside the lambda body
        // (expression-bodied Action<T> lambdas synthesize an implicit ExpressionStatement + void Return).
        IOperation? singleExpr = null;
        int stmtCount = 0;
        foreach (IOperation bodyOp in lambda.Body.Operations)
        {
            if (bodyOp is IReturnOperation { ReturnedValue: null }) continue;
            stmtCount++;
            if (stmtCount > 1) return;
            if (bodyOp is IExpressionStatementOperation exprStmt)
            {
                singleExpr = exprStmt.Operation;
            }
            else if (bodyOp is IReturnOperation ret)
            {
                singleExpr = ret.ReturnedValue;
            }
        }

        if (singleExpr is not IInvocationOperation inner) return;
        IMethodSymbol innerMethod = inner.TargetMethod;
        string innerOwner = innerMethod.ContainingType.ToDisplayString();
        if (innerOwner is not ("Luno.Ui.Element" or "Luno.Ui.ElementExtensions")) return;

        // Must be one of the single-argument fluent properties with a Reactive.Bind overload.
        if (innerMethod.Name is not (
            "Width" or "Height" or "MinWidth" or "MaxWidth" or "MinHeight" or "MaxHeight"
            or "Padding" or "Margin" or "Radius" or "Gap" or "Grow"
            or "Opacity" or "Scale" or "FontSize" or "LineHeight"
            or "Color" or "Background" or "Visible" or "Disabled"
            or "Strikethrough" or "NoWrap" or "NoEllipsis" or "Italic" or "Wrap"))
        {
            return;
        }

        // Verify only 1 logical argument (e.g. Padding(float), not Padding(float, float)).
        int explicitArgs = inner.Arguments.Count(a => !a.IsImplicit && (!innerMethod.IsExtensionMethod || a.Parameter?.Ordinal > 0));
        if (explicitArgs != 1) return;

        // Verify the call receiver is directly the lambda's `el` parameter (not a chained call).
        IOperation? recv = innerMethod.IsExtensionMethod
            ? (inner.Arguments.Length > 0 ? inner.Arguments[0].Value : null)
            : inner.Instance;
        while (recv is IConversionOperation conv) recv = conv.Operand;
        if (recv is not IParameterReferenceOperation paramRef || !SymbolEqualityComparer.Default.Equals(paramRef.Parameter, elParam))
        {
            return;
        }

        // Ensure the argument itself does not reference `el` (e.g., `el.Tree?.Theme.Get()`).
        int valOrdinal = innerMethod.IsExtensionMethod ? 1 : 0;
        IArgumentOperation? valArg = inner.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == valOrdinal);
        if (valArg is null) return;
        if (valArg.Value.DescendantsAndSelf().OfType<IParameterReferenceOperation>()
            .Any(p => SymbolEqualityComparer.Default.Equals(p.Parameter, elParam)))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            SinglePropBindStyle,
            call.Syntax.GetLocation(),
            innerMethod.Name));
    }

    private static void CheckForEachValueEquality(OperationAnalysisContext context, IInvocationOperation call)
    {
        IMethodSymbol method = call.TargetMethod;
        if (method.TypeArguments.Length < 1) return;
        ITypeSymbol itemType = method.TypeArguments[0];

        if (itemType.TypeKind != TypeKind.Class) return;
        if (itemType.SpecialType == SpecialType.System_String) return;
        if (itemType.IsRecord) return;
        if (itemType is not INamedTypeSymbol named) return;

        if (!OverridesEquals(named))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ReferenceEqualityForEach,
                call.Syntax.GetLocation(),
                named.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }
    }

    private static bool OverridesEquals(INamedTypeSymbol type)
    {
        INamedTypeSymbol? cur = type;
        while (cur is not null && cur.SpecialType != SpecialType.System_Object)
        {
            if (cur.IsRecord) return true;
            foreach (ISymbol member in cur.GetMembers("Equals"))
            {
                if (member is IMethodSymbol m && m.IsOverride && m.Parameters.Length == 1
                    && m.Parameters[0].Type.SpecialType == SpecialType.System_Object)
                {
                    return true;
                }
            }
            cur = cur.BaseType;
        }
        return false;
    }

    private static IAnonymousFunctionOperation? FindFirstLambdaArg(IInvocationOperation call)
    {
        foreach (IArgumentOperation arg in call.Arguments)
        {
            IOperation v = arg.Value;
            while (v is IConversionOperation c) v = c.Operand;
            if (v is IDelegateCreationOperation dc && dc.Target is IAnonymousFunctionOperation anon)
            {
                return anon;
            }
            if (v is IAnonymousFunctionOperation direct)
            {
                return direct;
            }
        }
        return null;
    }

    private static bool IsInsideNestedLambda(IOperation op, IAnonymousFunctionOperation outer)
    {
        IOperation? p = op.Parent;
        while (p is not null && !ReferenceEquals(p, outer))
        {
            if (p is IAnonymousFunctionOperation) return true;
            p = p.Parent;
        }
        return false;
    }
}
