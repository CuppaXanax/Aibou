using System.Collections.Immutable;
using System.Composition;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(BooleanArgumentCodeFixProvider)), Shared]
public sealed class BooleanArgumentCodeFixProvider : CodeFixProvider
{
    private static readonly ImmutableArray<string> FixableIds = ImmutableArray.Create(
        ExpressionClarityAnalyzer.InvocationBooleanSoupId,
        ExpressionClarityAnalyzer.ManyBooleanArgumentsId,
        ExpressionClarityAnalyzer.CreationBooleanSoupId,
        ExpressionClarityAnalyzer.DelegateBooleanSoupId,
        ExpressionClarityAnalyzer.ConstructorInitializerBooleanSoupId);

    public override ImmutableArray<string> FixableDiagnosticIds => FixableIds;

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        Diagnostic diagnostic = context.Diagnostics[0];
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        SyntaxNode? call = root.FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<SyntaxNode>(node =>
            node is InvocationExpressionSyntax
                || node is ObjectCreationExpressionSyntax
                || node is ImplicitObjectCreationExpressionSyntax
                || node is ConstructorInitializerSyntax);
        if (call is null)
        {
            return;
        }

        context.RegisterCodeFix(
            CodeAction.Create(
                "Name Boolean arguments",
                cancellationToken => NameBooleanArgumentsAsync(context.Document, call, cancellationToken),
                equivalenceKey: "NameBooleanArguments"),
            diagnostic);
    }

    private static async Task<Document> NameBooleanArgumentsAsync(
        Document document,
        SyntaxNode call,
        CancellationToken cancellationToken)
    {
        SyntaxNode? currentRoot = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        SemanticModel? semanticModel = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (currentRoot is null || semanticModel is null)
        {
            return document;
        }

        SeparatedSyntaxList<ArgumentSyntax> arguments = GetArguments(call);
        if (arguments.Count == 0)
        {
            return document;
        }

        var rewritten = new ArgumentSyntax[arguments.Count];
        for (int i = 0; i < arguments.Count; i++)
        {
            ArgumentSyntax argument = arguments[i];
            IArgumentOperation? operation = semanticModel.GetOperation(argument, cancellationToken) as IArgumentOperation;
            bool isBooleanLiteral = argument.Expression is LiteralExpressionSyntax literal
                && (literal.IsKind(SyntaxKind.TrueLiteralExpression) || literal.IsKind(SyntaxKind.FalseLiteralExpression));
            if (isBooleanLiteral && argument.NameColon is null
                && operation?.Parameter?.Type.SpecialType == SpecialType.System_Boolean)
            {
                string name = operation.Parameter.Name;
                if (SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None)
                {
                    name = "@" + name;
                }
                argument = argument.WithoutLeadingTrivia().WithNameColon(
                    SyntaxFactory.NameColon(SyntaxFactory.IdentifierName(name))
                        .WithLeadingTrivia(argument.GetLeadingTrivia())
                        .WithTrailingTrivia(SyntaxFactory.Space));
            }

            rewritten[i] = argument;
        }

        ArgumentListSyntax? argumentList = call switch
        {
            InvocationExpressionSyntax invocation => invocation.ArgumentList,
            ObjectCreationExpressionSyntax creation => creation.ArgumentList,
            ImplicitObjectCreationExpressionSyntax creation => creation.ArgumentList,
            ConstructorInitializerSyntax initializer => initializer.ArgumentList,
            _ => null
        };
        if (argumentList is null)
        {
            return document;
        }

        var replacedList = argumentList.WithArguments(SyntaxFactory.SeparatedList(rewritten, arguments.GetSeparators()));
        SyntaxNode replacement = call switch
        {
            InvocationExpressionSyntax invocation => invocation.WithArgumentList(replacedList),
            ObjectCreationExpressionSyntax creation => creation.WithArgumentList(replacedList),
            ImplicitObjectCreationExpressionSyntax creation => creation.WithArgumentList(replacedList),
            ConstructorInitializerSyntax initializer => initializer.WithArgumentList(replacedList),
            _ => call
        };

        return document.WithSyntaxRoot(currentRoot.ReplaceNode(call, replacement));
    }

    private static SeparatedSyntaxList<ArgumentSyntax> GetArguments(SyntaxNode call) => call switch
    {
        InvocationExpressionSyntax invocation => invocation.ArgumentList.Arguments,
        ObjectCreationExpressionSyntax creation => creation.ArgumentList?.Arguments ?? default,
        ImplicitObjectCreationExpressionSyntax creation => creation.ArgumentList.Arguments,
        ConstructorInitializerSyntax initializer => initializer.ArgumentList.Arguments,
        _ => default
    };
}
