using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RiskyNullForgivenessAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AIBOU071";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Null-forgiven collection element",
        "Collection element '{0}' may be null; validate it instead of suppressing the warning",
        "Aibou.Correctness",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeNullForgiveness, SyntaxKind.SuppressNullableWarningExpression);
    }

    private static void AnalyzeNullForgiveness(SyntaxNodeAnalysisContext context)
    {
        string path = context.Node.SyntaxTree.FilePath;
        if (path.EndsWith(".g.cs", System.StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".g.i.cs", System.StringComparison.OrdinalIgnoreCase)
            || path.Replace('\\', '/').IndexOf("/obj/", System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return;
        }

        var expression = (PostfixUnaryExpressionSyntax)context.Node;
        if (expression.Operand is not ElementAccessExpressionSyntax elementAccess)
        {
            return;
        }

        TypeInfo elementType = context.SemanticModel.GetTypeInfo(elementAccess, context.CancellationToken);
        ITypeSymbol? receiverType = context.SemanticModel.GetTypeInfo(elementAccess.Expression, context.CancellationToken).Type;
        bool nullableArrayElement = receiverType is IArrayTypeSymbol array
            && array.ElementType.NullableAnnotation == NullableAnnotation.Annotated;
        if (!nullableArrayElement && elementType.Nullability.Annotation != NullableAnnotation.Annotated)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            expression.OperatorToken.GetLocation(),
            elementAccess.ToString()));
    }
}
