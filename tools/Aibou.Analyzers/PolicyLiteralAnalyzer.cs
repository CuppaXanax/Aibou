using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Collections.Immutable;
using System.Linq;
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

    private static readonly DiagnosticDescriptor ContractRule = new(
        "AIBOU073",
        "Unnamed capacity or configuration key",
        "Name the contract for {0} or bind it through subsystem options",
        "Aibou.Maintainability",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule, ContractRule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            Dictionary<string, Dictionary<string, int>> baseline = ReadBaseline(startContext.Options.AdditionalFiles);
            var diagnostics = new ConcurrentQueue<Diagnostic>();
            startContext.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeDuration(nodeContext, diagnostics.Enqueue),
                SyntaxKind.InvocationExpression);
            startContext.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeContract(nodeContext, diagnostics.Enqueue),
                SyntaxKind.NumericLiteralExpression,
                SyntaxKind.StringLiteralExpression);
            startContext.RegisterCompilationEndAction(endContext =>
            {
                foreach (var group in diagnostics.GroupBy(
                    diagnostic => (Path: NormalizePath(diagnostic.Location.SourceTree?.FilePath ?? string.Empty), diagnostic.Id)))
                {
                    int allowed = baseline.TryGetValue(group.Key.Path, out var byRule)
                        && byRule.TryGetValue(group.Key.Id, out int count)
                            ? count
                            : 0;
                    foreach (Diagnostic diagnostic in group
                        .OrderBy(item => item.Location.SourceSpan.Start)
                        .Skip(allowed))
                    {
                        endContext.ReportDiagnostic(diagnostic);
                    }
                }
            });
        });
    }

    private static void AnalyzeContract(SyntaxNodeAnalysisContext context, Action<Diagnostic> report)
    {
        var literal = (LiteralExpressionSyntax)context.Node;
        bool numeric = literal.IsKind(SyntaxKind.NumericLiteralExpression);
        if (numeric && literal.Token.Value is not (int and > 1 or uint and > 1u or long and > 1L or ulong and > 1UL))
        {
            return;
        }

        if (literal.Parent is ArrayRankSpecifierSyntax rank && numeric)
        {
            if (rank.Parent?.Parent is not (ArrayCreationExpressionSyntax or StackAllocArrayCreationExpressionSyntax))
            {
                return;
            }
        }
        else if (literal.Parent is ArgumentSyntax argument &&
                 argument.Parent?.Parent is InvocationExpressionSyntax invocation &&
                 invocation.Expression is MemberAccessExpressionSyntax member)
        {
            string name = member.Name.Identifier.ValueText;
            if (numeric ? name is not ("Min" or "Clamp") : name is not ("GetEnvironmentVariable" or "GetData" or "TryGetSwitch"))
            {
                return;
            }

            var method = context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol as IMethodSymbol;
            string? owner = method?.ContainingType.ToDisplayString();
            if (numeric ? owner != "System.Math" : owner is not ("System.Environment" or "System.AppContext"))
            {
                return;
            }
        }
        else
        {
            return;
        }

        report(Diagnostic.Create(ContractRule, literal.GetLocation(), literal.Token.Text));
    }

    private static void AnalyzeDuration(SyntaxNodeAnalysisContext context, Action<Diagnostic> report)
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
            report(Diagnostic.Create(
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

        report(Diagnostic.Create(
            Rule,
            invocation.ArgumentList.Arguments[0].Expression.GetLocation(),
            outerMember.Name.Identifier.ValueText));
    }

    private static Dictionary<string, Dictionary<string, int>> ReadBaseline(ImmutableArray<AdditionalText> additionalFiles)
    {
        var baseline = new Dictionary<string, Dictionary<string, int>>(System.StringComparer.OrdinalIgnoreCase);
        foreach (AdditionalText file in additionalFiles)
        {
            if (!file.Path.EndsWith("policy-literal-baseline.txt", System.StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (string line in file.GetText()?.Lines.Select(static item => item.ToString()) ?? Enumerable.Empty<string>())
            {
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                string[] fields = line.Split('|');
                if (fields.Length != 3
                    || fields[0].Length == 0
                    || fields[1] is not ("AIBOU072" or "AIBOU073")
                    || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                    || count <= 0)
                {
                    continue;
                }

                string path = fields[0].ToLowerInvariant();
                if (!baseline.TryGetValue(path, out var byRule))
                {
                    byRule = new Dictionary<string, int>(System.StringComparer.Ordinal);
                    baseline.Add(path, byRule);
                }

                byRule[fields[1]] = count;
            }
        }

        return baseline;
    }

    private static string NormalizePath(string path)
    {
        string normalized = path.Replace('\\', '/');
        int sourceIndex = normalized.IndexOf("/src/", System.StringComparison.OrdinalIgnoreCase);
        return (sourceIndex >= 0 ? normalized.Substring(sourceIndex + 1) : normalized).ToLowerInvariant();
    }

    private static bool IsWaitPolicy(string methodName)
        => methodName is "Delay" or "Join" or "Wait" or "WaitAsync" or "WaitOne";
}
