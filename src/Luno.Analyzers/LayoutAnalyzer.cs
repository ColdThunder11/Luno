using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Luno.Analyzers;

/// <summary>
/// Compile-time layout and widget-usage guardrails for Luno.Ui.
/// Catches common layout pitfalls (unconstrained ScrollView/VirtualList, contradictory bounds,
/// NoEllipsis on large containers, ineffective Spacer, overwritten built-in widget handlers,
/// and overflowing NoWrap+Grow text) at build time with zero runtime overhead.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LayoutAnalyzer : DiagnosticAnalyzer
{
    private static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, "Luno.Ui.Layout", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnconstrainedScroll = Rule(
        "LUNO101",
        "Unconstrained scrollable container in Column",
        "'{0}' inside Column has no height constraint; add .Grow(), .Height(...), or .MaxHeight(...) so it scrolls instead of pushing siblings off-screen");

    private static readonly DiagnosticDescriptor ContradictoryConstraint = Rule(
        "LUNO102",
        "Contradictory or invalid layout constraint",
        "{0}");

    private static readonly DiagnosticDescriptor NoEllipsisOnLargeContainer = Rule(
        "LUNO103",
        "NoEllipsis on scrollable or multi-line container",
        "Calling NoEllipsis() on '{0}' can force the window minimum size to expand to its full content; apply NoEllipsis() only to compact controls");

    private static readonly DiagnosticDescriptor IneffectiveSpacer = Rule(
        "LUNO104",
        "Spacer has no effect in scrollable or wrapped container",
        "Spacer() has no effect inside '{0}' because remaining main-axis space is not distributed");

    private static readonly DiagnosticDescriptor OverwrittenBuiltinHandler = Rule(
        "LUNO105",
        "Overwriting built-in control handler",
        "Calling '{0}' directly on '{1}' overwrites its built-in controller handler; save and chain the existing handler instead");

    private static readonly DiagnosticDescriptor OverflowingNoWrapGrow = Rule(
        "LUNO106",
        "NoWrap combined with Grow without ellipsis or clipping",
        "'{0}' combines NoWrap() and Grow() without MaxLines(...) or Overflow.Hidden, which can paint text across adjacent siblings; add .MaxLines(1) or remove .NoWrap()");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
        UnconstrainedScroll,
        ContradictoryConstraint,
        NoEllipsisOnLargeContainer,
        IneffectiveSpacer,
        OverwrittenBuiltinHandler,
        OverflowingNoWrapGrow);

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        if (!IsElementReturningLunoCall(call)) return;

        // Only analyze once at the outermost call of a fluent Element chain.
        if (IsPartOfOuterFluentChain(call)) return;

        UnwrapChain(call, out IInvocationOperation? rootFactory, out List<IInvocationOperation> modifiers);

        CheckContradictoryConstraints(context, modifiers);
        CheckNoEllipsisOnLargeContainer(context, rootFactory, modifiers);
        CheckOverwrittenBuiltinHandlers(context, rootFactory, modifiers);
        CheckOverflowingNoWrapGrow(context, rootFactory, modifiers);
        CheckUnconstrainedScrollInColumn(context, call, rootFactory, modifiers);
        CheckIneffectiveSpacer(context, call, rootFactory);
    }

    private static bool IsElementType(ITypeSymbol? type) =>
        type?.ToDisplayString() == "Luno.Ui.Element";

    private static bool IsLunoUiType(INamedTypeSymbol? type) =>
        type?.ToDisplayString() is "Luno.Ui.Views" or "Luno.Ui.Element" or "Luno.Ui.ElementExtensions" or "Luno.Ui.Overlays";

    private static bool IsElementReturningLunoCall(IInvocationOperation call) =>
        IsElementType(call.Type) && IsLunoUiType(call.TargetMethod.ContainingType);

    private static IOperation? GetFluentReceiver(IInvocationOperation call)
    {
        if (call.Instance is not null && IsElementType(call.Instance.Type))
            return UnwrapConversion(call.Instance);
        if (call.TargetMethod.IsExtensionMethod && call.Arguments.Length > 0 && IsElementType(call.Arguments[0].Value.Type))
            return UnwrapConversion(call.Arguments[0].Value);
        return null;
    }

    private static bool IsPartOfOuterFluentChain(IInvocationOperation call)
    {
        IOperation? parent = call.Parent;
        while (parent is IConversionOperation) parent = parent.Parent;
        if (parent is IArgumentOperation arg && arg.Parent is IInvocationOperation extCall
            && extCall.TargetMethod.IsExtensionMethod
            && arg.Parameter?.Ordinal == 0
            && IsElementReturningLunoCall(extCall))
        {
            return true;
        }
        if (parent is IInvocationOperation outerCall
            && ReferenceEquals(UnwrapConversion(outerCall.Instance), call)
            && IsElementReturningLunoCall(outerCall))
        {
            return true;
        }
        return false;
    }

    private static IOperation? UnwrapConversion(IOperation? op)
    {
        while (op is IConversionOperation conv) op = conv.Operand;
        return op;
    }

    private static void UnwrapChain(
        IInvocationOperation outermost,
        out IInvocationOperation? rootFactory,
        out List<IInvocationOperation> modifiers)
    {
        modifiers = new List<IInvocationOperation>();
        IInvocationOperation? cur = outermost;
        rootFactory = null;
        while (cur is not null)
        {
            IOperation? recv = GetFluentReceiver(cur);
            if (recv is null)
            {
                if (cur.TargetMethod.ContainingType.ToDisplayString() == "Luno.Ui.Views")
                    rootFactory = cur;
                break;
            }
            modifiers.Add(cur);
            cur = recv as IInvocationOperation;
            if (cur is not null && !IsElementReturningLunoCall(cur))
            {
                cur = null;
            }
        }
        modifiers.Reverse();
    }

    private static IInvocationOperation? FindParentContainerCall(IOperation outermostExpr)
    {
        IOperation? p = outermostExpr.Parent;
        while (p is not null && p is not IArgumentOperation &&
               (p is IConversionOperation
                or IArrayInitializerOperation
                or IArrayCreationOperation
                || string.Equals(p.Kind.ToString(), "CollectionExpression", StringComparison.Ordinal)))
        {
            p = p.Parent;
        }
        if (p is IArgumentOperation arg && arg.Parent is IInvocationOperation parentCall)
            return parentCall;
        return null;
    }

    private static IInvocationOperation FindOutermostOf(IInvocationOperation call)
    {
        IInvocationOperation cur = call;
        while (true)
        {
            IOperation? p = cur.Parent;
            while (p is IConversionOperation) p = p.Parent;
            if (p is IArgumentOperation arg && arg.Parent is IInvocationOperation extCall
                && extCall.TargetMethod.IsExtensionMethod && arg.Parameter?.Ordinal == 0
                && IsElementReturningLunoCall(extCall))
            {
                cur = extCall;
                continue;
            }
            if (p is IInvocationOperation outer && ReferenceEquals(UnwrapConversion(outer.Instance), cur)
                && IsElementReturningLunoCall(outer))
            {
                cur = outer;
                continue;
            }
            return cur;
        }
    }

    private static IArgumentOperation? GetLogicalArg(IInvocationOperation call, int logicalIndex)
    {
        int targetOrdinal = call.TargetMethod.IsExtensionMethod ? logicalIndex + 1 : logicalIndex;
        return call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == targetOrdinal);
    }

    private static bool TryGetConstantDouble(IArgumentOperation? arg, out double value)
    {
        value = 0;
        if (arg is null) return false;
        Optional<object?> cv = arg.Value.ConstantValue;
        if (!cv.HasValue || cv.Value is null) return false;
        switch (cv.Value)
        {
            case float f: value = f; return true;
            case double d: value = d; return true;
            case int i: value = i; return true;
            case long l: value = l; return true;
            default: return false;
        }
    }

    private static bool TryGetConstantBool(IArgumentOperation? arg, out bool value)
    {
        value = false;
        if (arg is null) return false;
        Optional<object?> cv = arg.Value.ConstantValue;
        if (cv.HasValue && cv.Value is bool b)
        {
            value = b;
            return true;
        }
        return false;
    }

    private static bool IsScrollableModifier(IInvocationOperation mod)
    {
        if (mod.TargetMethod.Name == "Scrollable") return true;
        if (mod.TargetMethod.Name == "Overflow")
        {
            IArgumentOperation? arg = GetLogicalArg(mod, 0);
            if (arg?.Value.ConstantValue is { HasValue: true, Value: byte b } && b == 2) return true; // Overflow.Scroll = 2
            if (arg?.Value is IFieldReferenceOperation f && f.Field.Name == "Scroll") return true;
        }
        return false;
    }

    private static bool IsWrapEnabledModifier(IInvocationOperation mod)
    {
        if (mod.TargetMethod.Name != "Wrap") return false;
        IArgumentOperation? arg = GetLogicalArg(mod, 0);
        if (arg is null || arg.IsImplicit) return true; // Wrap() defaults to true
        return TryGetConstantBool(arg, out bool b) && b;
    }

    private static bool IsNoEllipsisEnabled(IInvocationOperation mod)
    {
        if (mod.TargetMethod.Name != "NoEllipsis") return false;
        IArgumentOperation? arg = GetLogicalArg(mod, 0);
        if (arg is null || arg.IsImplicit) return true;
        return TryGetConstantBool(arg, out bool b) && b;
    }

    private static bool IsNoWrapEnabled(IInvocationOperation mod)
    {
        if (mod.TargetMethod.Name != "NoWrap") return false;
        IArgumentOperation? arg = GetLogicalArg(mod, 0);
        if (arg is null || arg.IsImplicit) return true;
        return TryGetConstantBool(arg, out bool b) && b;
    }

    private static void CheckUnconstrainedScrollInColumn(
        OperationAnalysisContext context,
        IInvocationOperation outermost,
        IInvocationOperation? rootFactory,
        List<IInvocationOperation> modifiers)
    {
        string? scrollKind = rootFactory?.TargetMethod.Name is "ScrollView" or "VirtualList"
            ? rootFactory.TargetMethod.Name
            : (modifiers.Any(IsScrollableModifier) ? "Scrollable element" : null);
        if (scrollKind is null) return;

        // Must be directly passed as a child of Views.Column(...)
        IInvocationOperation? parentCall = FindParentContainerCall(outermost);
        if (parentCall is null
            || parentCall.TargetMethod.ContainingType.ToDisplayString() != "Luno.Ui.Views"
            || parentCall.TargetMethod.Name != "Column")
        {
            return;
        }

        // Check if height is constrained or flex-grown or absolutely positioned.
        foreach (IInvocationOperation mod in modifiers)
        {
            string name = mod.TargetMethod.Name;
            if (name is "Grow" or "FlexGrow" or "Height" or "MaxHeight" or "Size" or "Absolute")
            {
                return;
            }
        }

        // Skip if the ScrollView itself is horizontal (Row direction inside ScrollView).
        if (modifiers.Any(m => m.TargetMethod.Name == "Direction"
            && GetLogicalArg(m, 0)?.Value is IFieldReferenceOperation f && f.Field.Name == "Row"))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            UnconstrainedScroll,
            (rootFactory ?? outermost).Syntax.GetLocation(),
            scrollKind));
    }

    private static void CheckContradictoryConstraints(
        OperationAnalysisContext context,
        List<IInvocationOperation> modifiers)
    {
        double? minW = null, maxW = null, minH = null, maxH = null;
        IInvocationOperation? minWCall = null, maxWCall = null, minHCall = null, maxHCall = null;
        IInvocationOperation? noEllipsisCall = null;
        IInvocationOperation? ellipsisCall = null;
        IInvocationOperation? shrinkCall = null;

        foreach (IInvocationOperation mod in modifiers)
        {
            string name = mod.TargetMethod.Name;
            IArgumentOperation? arg0 = GetLogicalArg(mod, 0);
            IArgumentOperation? arg1 = GetLogicalArg(mod, 1);

            if (name is "Width" or "Height" or "MinWidth" or "MaxWidth" or "MinHeight" or "MaxHeight"
                or "Gap" or "Padding" or "Radius" or "FlexGrow" or "FlexShrink" or "Grow" or "Shrink")
            {
                if (TryGetConstantDouble(arg0, out double v0) && (double.IsNaN(v0) || double.IsInfinity(v0) || v0 < 0))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        ContradictoryConstraint,
                        mod.Syntax.GetLocation(),
                        $"'{name}({v0})' must be a finite non-negative number"));
                }
                if (name is "Padding" && TryGetConstantDouble(arg1, out double v1) && (double.IsNaN(v1) || double.IsInfinity(v1) || v1 < 0))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        ContradictoryConstraint,
                        mod.Syntax.GetLocation(),
                        $"'{name}' arguments must be finite non-negative numbers"));
                }
            }
            else if (name == "Size")
            {
                if ((TryGetConstantDouble(arg0, out double sw) && (double.IsNaN(sw) || double.IsInfinity(sw) || sw < 0))
                    || (TryGetConstantDouble(arg1, out double sh) && (double.IsNaN(sh) || double.IsInfinity(sh) || sh < 0)))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        ContradictoryConstraint,
                        mod.Syntax.GetLocation(),
                        "'Size(...)' dimensions must be finite non-negative numbers"));
                }
            }
            else if (name == "FontSize")
            {
                if (TryGetConstantDouble(arg0, out double fs) && (double.IsNaN(fs) || double.IsInfinity(fs) || fs <= 0))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        ContradictoryConstraint,
                        mod.Syntax.GetLocation(),
                        $"'FontSize({fs})' must be positive"));
                }
            }
            else if (name == "Border")
            {
                if (TryGetConstantDouble(arg0, out double bw) && (double.IsNaN(bw) || double.IsInfinity(bw) || bw < 0))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        ContradictoryConstraint,
                        mod.Syntax.GetLocation(),
                        $"'Border({bw}, ...)' width must be non-negative"));
                }
            }

            if (name == "MinWidth" && TryGetConstantDouble(arg0, out double mw) && mw >= 0) { minW = mw; minWCall = mod; }
            else if (name == "MaxWidth" && TryGetConstantDouble(arg0, out double xw) && xw >= 0) { maxW = xw; maxWCall = mod; }
            else if (name == "MinHeight" && TryGetConstantDouble(arg0, out double mh) && mh >= 0) { minH = mh; minHCall = mod; }
            else if (name == "MaxHeight" && TryGetConstantDouble(arg0, out double xh) && xh >= 0) { maxH = xh; maxHCall = mod; }
            else if (IsNoEllipsisEnabled(mod)) { noEllipsisCall = mod; }
            else if (name == "NoEllipsis" && TryGetConstantBool(arg0, out bool ne) && !ne) { noEllipsisCall = null; }
            else if (name == "MaxLines")
            {
                // MaxLines(n, ellipsis = true)
                bool ell = arg1 is null || arg1.IsImplicit || (TryGetConstantBool(arg1, out bool eb) && eb);
                if (ell) ellipsisCall = mod;
            }
            else if (name is "FlexShrink" or "Shrink")
            {
                if (TryGetConstantDouble(arg0, out double sv) && sv > 0) shrinkCall = mod;
                else shrinkCall = null;
            }
        }

        if (minW.HasValue && maxW.HasValue && minW.Value > maxW.Value)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ContradictoryConstraint,
                (maxWCall ?? minWCall)!.Syntax.GetLocation(),
                $"MinWidth({minW.Value}) exceeds MaxWidth({maxW.Value}) on the same element"));
        }
        if (minH.HasValue && maxH.HasValue && minH.Value > maxH.Value)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ContradictoryConstraint,
                (maxHCall ?? minHCall)!.Syntax.GetLocation(),
                $"MinHeight({minH.Value}) exceeds MaxHeight({maxH.Value}) on the same element"));
        }
        if (noEllipsisCall is not null && ellipsisCall is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ContradictoryConstraint,
                noEllipsisCall.Syntax.GetLocation(),
                "NoEllipsis() contradicts MaxLines(..., ellipsis: true) on the same element"));
        }
        if (noEllipsisCall is not null && shrinkCall is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ContradictoryConstraint,
                noEllipsisCall.Syntax.GetLocation(),
                "NoEllipsis() contradicts positive FlexShrink(...) on the same element"));
        }
    }

    private static void CheckNoEllipsisOnLargeContainer(
        OperationAnalysisContext context,
        IInvocationOperation? rootFactory,
        List<IInvocationOperation> modifiers)
    {
        IInvocationOperation? noEllipsis = modifiers.LastOrDefault(IsNoEllipsisEnabled);
        if (noEllipsis is null) return;
        // Ignore if disabled later in the chain
        int neIdx = modifiers.IndexOf(noEllipsis);
        for (int i = neIdx + 1; i < modifiers.Count; i++)
        {
            if (modifiers[i].TargetMethod.Name == "NoEllipsis"
                && TryGetConstantBool(GetLogicalArg(modifiers[i], 0), out bool b) && !b)
                return;
        }

        string? badTarget = rootFactory?.TargetMethod.Name is "ScrollView" or "VirtualList" or "TextArea" or "SelectableText"
            ? rootFactory.TargetMethod.Name
            : (modifiers.Any(IsScrollableModifier)
                ? "Scrollable container"
                : (modifiers.Any(IsWrapEnabledModifier) ? "Wrap container" : null));

        if (badTarget is not null)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                NoEllipsisOnLargeContainer,
                noEllipsis.Syntax.GetLocation(),
                badTarget));
        }
    }

    private static void CheckIneffectiveSpacer(
        OperationAnalysisContext context,
        IInvocationOperation outermost,
        IInvocationOperation? rootFactory)
    {
        if (rootFactory?.TargetMethod.Name != "Spacer") return;
        IInvocationOperation? parentCall = FindParentContainerCall(outermost);
        if (parentCall is null || parentCall.TargetMethod.ContainingType.ToDisplayString() != "Luno.Ui.Views") return;

        string parentName = parentCall.TargetMethod.Name;
        if (parentName == "ScrollView")
        {
            context.ReportDiagnostic(Diagnostic.Create(IneffectiveSpacer, rootFactory.Syntax.GetLocation(), "ScrollView"));
            return;
        }

        if (parentName is "Row" or "Column" or "Box")
        {
            IInvocationOperation parentOutermost = FindOutermostOf(parentCall);
            UnwrapChain(parentOutermost, out _, out List<IInvocationOperation> parentMods);
            if (parentMods.Any(IsScrollableModifier))
            {
                context.ReportDiagnostic(Diagnostic.Create(IneffectiveSpacer, rootFactory.Syntax.GetLocation(), $"scrollable {parentName}"));
            }
            else if (parentName == "Row" && parentMods.Any(IsWrapEnabledModifier))
            {
                context.ReportDiagnostic(Diagnostic.Create(IneffectiveSpacer, rootFactory.Syntax.GetLocation(), "wrapped Row"));
            }
        }
    }

    private static void CheckOverwrittenBuiltinHandlers(
        OperationAnalysisContext context,
        IInvocationOperation? rootFactory,
        List<IInvocationOperation> modifiers)
    {
        if (rootFactory is null) return;
        string widget = rootFactory.TargetMethod.Name;

        foreach (IInvocationOperation mod in modifiers)
        {
            string handler = mod.TargetMethod.Name;
            bool overwrites = widget switch
            {
                "TextInput" or "TextArea" or "NumberInput" =>
                    handler is "OnKeyDown" or "OnFocusChanged" or "OnPointerDown" or "OnPointerMove"
                        or "OnTextInput" or "OnTextComposition" or "OnCustomPaint",
                "Slider" =>
                    handler is "OnPointerDown" or "OnPointerMove" or "OnKeyDown" or "OnCustomPaint",
                "SelectableText" =>
                    handler is "OnPointerDown" or "OnPointerMove" or "OnKeyDown" or "OnCustomPaint",
                "Switch" or "ProgressBar" =>
                    handler is "OnCustomPaint",
                "Select" or "MultiSelect" =>
                    handler is "OnClick" or "OnKeyDown",
                _ => false,
            };

            if (overwrites)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    OverwrittenBuiltinHandler,
                    mod.Syntax.GetLocation(),
                    handler,
                    widget));
            }
        }
    }

    private static void CheckOverflowingNoWrapGrow(
        OperationAnalysisContext context,
        IInvocationOperation? rootFactory,
        List<IInvocationOperation> modifiers)
    {
        if (rootFactory?.TargetMethod.Name is not ("Label" or "Text")) return;

        bool hasNoWrap = false;
        bool hasGrow = false;
        bool hasMaxLines = false;
        bool hasHiddenOverflow = false;
        bool hasNoEllipsis = false;
        IInvocationOperation? noWrapCall = null;

        foreach (IInvocationOperation mod in modifiers)
        {
            string name = mod.TargetMethod.Name;
            if (IsNoWrapEnabled(mod)) { hasNoWrap = true; noWrapCall = mod; }
            else if (name == "NoWrap" && TryGetConstantBool(GetLogicalArg(mod, 0), out bool nw) && !nw) { hasNoWrap = false; }
            else if (name is "Grow" or "FlexGrow")
            {
                IArgumentOperation? a0 = GetLogicalArg(mod, 0);
                if (a0 is null || a0.IsImplicit || !TryGetConstantDouble(a0, out double g) || g > 0)
                    hasGrow = true;
            }
            else if (name == "MaxLines") { hasMaxLines = true; }
            else if (IsNoEllipsisEnabled(mod)) { hasNoEllipsis = true; }
            else if (name == "Overflow" && GetLogicalArg(mod, 0)?.Value is IFieldReferenceOperation f && f.Field.Name != "Visible")
            {
                hasHiddenOverflow = true;
            }
        }

        if (hasNoWrap && hasGrow && !hasMaxLines && !hasHiddenOverflow && !hasNoEllipsis)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                OverflowingNoWrapGrow,
                (noWrapCall ?? rootFactory).Syntax.GetLocation(),
                rootFactory.TargetMethod.Name));
        }
    }
}
