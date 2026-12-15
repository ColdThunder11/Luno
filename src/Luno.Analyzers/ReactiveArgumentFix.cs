using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Luno.Analyzers;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(ReactiveArgumentFix)), Shared]
public sealed class ReactiveArgumentFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("LUNO001");
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root?.FindNode(context.Span, getInnermostNodeForTie: true) is not ExpressionSyntax expression) return;
        var lambda = SyntaxFactory.ParenthesizedLambdaExpression(expression.WithoutTrivia())
            .WithTriviaFrom(expression);
        context.RegisterCodeFix(CodeAction.Create("Bind with a reactive lambda",
            _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(expression, lambda))),
            nameof(ReactiveArgumentFix)), context.Diagnostics);
    }
}
