using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PolicyLiteralAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AIBOU072";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Inline wait policy literal",
        "Duration passed directly to '{0}' is an unexplained policy literal; name or configure the value",
        "Aibou.Maintainability",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeDuration, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeDuration(SyntaxNodeAnalysisContext context)
    {
        string path = context.Node.SyntaxTree.FilePath;
        if (path.EndsWith(".g.cs", System.StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".g.i.cs", System.StringComparison.OrdinalIgnoreCase)
            || path.Replace('\\', '/').IndexOf("/obj/", System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return;
        }

        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax member)
        {
            return;
        }

        string methodName = member.Name.Identifier.ValueText;
        if (IsWaitPolicy(methodName)
            && invocation.ArgumentList.Arguments.Count == 1
            && invocation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax literal
            && literal.IsKind(SyntaxKind.NumericLiteralExpression))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rule,
                literal.GetLocation(),
                methodName));
            return;
        }

        if (member.Expression.ToString() != "TimeSpan"
            || methodName is not ("FromMilliseconds" or "FromSeconds" or "FromMinutes")
            || invocation.ArgumentList.Arguments.Count != 1
            || !context.SemanticModel.GetConstantValue(invocation.ArgumentList.Arguments[0].Expression, context.CancellationToken).HasValue
            || invocation.Parent is not ArgumentSyntax argument
            || argument.Parent?.Parent is not InvocationExpressionSyntax outerInvocation
            || outerInvocation.Expression is not MemberAccessExpressionSyntax outerMember
            || !IsWaitPolicy(outerMember.Name.Identifier.ValueText))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            invocation.ArgumentList.Arguments[0].Expression.GetLocation(),
            outerMember.Name.Identifier.ValueText));
    }

    private static bool IsWaitPolicy(string methodName)
        => methodName is "Delay" or "Join" or "Wait" or "WaitAsync" or "WaitOne";
}
