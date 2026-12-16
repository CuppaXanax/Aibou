using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Aibou.Analyzers;

/// <summary>Separates sibling statements without expanding accessors, expressions or loop headers.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StatementLayoutAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "AIBOU080", "Separate executable statements",
        "Start this statement on a separate line", "Aibou.Maintainability",
        DiagnosticSeverity.Info, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.Block, SyntaxKind.SwitchSection, SyntaxKind.CompilationUnit);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is CompilationUnitSyntax unit)
        {
            for (int i = 1; i < unit.Members.Count && unit.Members[i] is GlobalStatementSyntax current; i++)
            {
                if (unit.Members[i - 1] is GlobalStatementSyntax previous)
                {
                    Check(context, previous.Statement, current.Statement);
                }
            }
            return;
        }

        SyntaxList<StatementSyntax> statements = context.Node is BlockSyntax block
            ? block.Statements
            : ((SwitchSectionSyntax)context.Node).Statements;
        for (int i = 1; i < statements.Count; i++)
        {
            Check(context, statements[i - 1], statements[i]);
        }
    }

    private static void Check(SyntaxNodeAnalysisContext context, StatementSyntax previous, StatementSyntax current)
    {
        if (previous.IsMissing || current.IsMissing)
        {
            return;
        }

        TextLineCollection lines = current.SyntaxTree.GetText(context.CancellationToken).Lines;
        if (lines.IndexOf(previous.Span.End) == lines.IndexOf(current.SpanStart))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, current.GetFirstToken().GetLocation()));
        }
    }
}
