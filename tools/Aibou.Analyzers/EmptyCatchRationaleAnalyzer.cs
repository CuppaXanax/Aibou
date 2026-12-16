using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EmptyCatchRationaleAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AIBOU070";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Undocumented empty catch",
        "Empty catch block needs a meaningful rationale or recovery action",
        "Aibou.Correctness",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeCatch, SyntaxKind.CatchClause);
    }

    private static void AnalyzeCatch(SyntaxNodeAnalysisContext context)
    {
        if (context.Node.SyntaxTree.FilePath.EndsWith(".g.cs", System.StringComparison.OrdinalIgnoreCase)
            || context.Node.SyntaxTree.FilePath.EndsWith(".g.i.cs", System.StringComparison.OrdinalIgnoreCase)
            || context.Node.SyntaxTree.FilePath.Replace('\\', '/').IndexOf("/obj/", System.StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return;
        }

        var catchClause = (CatchClauseSyntax)context.Node;
        if (catchClause.Block.Statements.Count != 0)
        {
            return;
        }

        bool documented = catchClause.Block.DescendantTrivia(descendIntoTrivia: true)
            .Any(trivia => IsComment(trivia) && HasMeaningfulExplanation(trivia.ToString()));
        if (!documented)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, catchClause.CatchKeyword.GetLocation()));
        }
    }

    private static bool IsComment(SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia);

    private static bool HasMeaningfulExplanation(string text)
    {
        string normalized = text.Trim().TrimStart('/', '*').TrimEnd('*', '/').Trim();
        string lower = normalized.ToLowerInvariant();
        return normalized.Length >= 16
            && !lower.Contains("todo")
            && !lower.Contains("ignore")
            && !lower.Contains("false positive")
            && !lower.Contains("not applicable");
    }
}
