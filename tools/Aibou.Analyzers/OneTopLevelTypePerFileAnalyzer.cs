using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Analyzers;

/// <summary>
/// Reports <c>AIBOU002</c> when a non-generated C# source file declares more than one top-level type.
/// Nested types inside a top-level type are allowed.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OneTopLevelTypePerFileAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "AIBOU002";

    private static readonly DiagnosticDescriptor Rule = new DiagnosticDescriptor(
        DiagnosticId,
        title: "Only one top-level type is allowed per source file",
        messageFormat: "Source file declares multiple top-level types; move '{0}' into its own file",
        category: "Aibou.Architecture",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Each C# source file under src/ must declare at most one top-level type (nested types are permitted).");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        if (IsGeneratedFilePath(context.Tree.FilePath))
        {
            return;
        }

        SyntaxNode root = context.Tree.GetRoot(context.CancellationToken);
        if (root is not CompilationUnitSyntax compilationUnit)
        {
            return;
        }

        int topLevelTypeCount = 0;
        VisitMembers(context, compilationUnit.Members, ref topLevelTypeCount);
    }

    private static void VisitMembers(
        SyntaxTreeAnalysisContext context,
        SyntaxList<MemberDeclarationSyntax> members,
        ref int topLevelTypeCount)
    {
        for (int i = 0; i < members.Count; i++)
        {
            MemberDeclarationSyntax member = members[i];
            if (member is BaseNamespaceDeclarationSyntax ns)
            {
                VisitMembers(context, ns.Members, ref topLevelTypeCount);
            }
            else if (member is BaseTypeDeclarationSyntax typeDecl)
            {
                topLevelTypeCount++;
                if (topLevelTypeCount > 1)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        Rule,
                        typeDecl.Identifier.GetLocation(),
                        typeDecl.Identifier.ValueText));
                }
            }
            else if (member is DelegateDeclarationSyntax delegateDecl)
            {
                topLevelTypeCount++;
                if (topLevelTypeCount > 1)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        Rule,
                        delegateDecl.Identifier.GetLocation(),
                        delegateDecl.Identifier.ValueText));
                }
            }
        }
    }

    private static bool IsGeneratedFilePath(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return false;
        }

        string normalized = filePath!.Replace('\\', '/');
        return normalized.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase)
            || normalized.IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0
            || normalized.StartsWith("obj/", StringComparison.OrdinalIgnoreCase);
    }
}
