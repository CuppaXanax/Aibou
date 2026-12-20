using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
            Dictionary<(string Path, string Id, string Fingerprint), int> baseline = ReadBaseline(startContext.Options.AdditionalFiles);
            startContext.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(
                "build_property.RepositoryRoot",
                out string? repositoryRoot);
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
                    diagnostic => (
                        Path: NormalizePath(diagnostic.Location.SourceTree?.FilePath ?? string.Empty, repositoryRoot),
                        diagnostic.Id,
                        Fingerprint: diagnostic.Properties["PolicyFingerprint"] ?? string.Empty)))
                {
                    int allowed = baseline.TryGetValue(group.Key, out int count) ? count : 0;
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

        report(CreatePolicyDiagnostic(ContractRule, literal, literal.Token.Text));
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
            report(CreatePolicyDiagnostic(Rule, literal, methodName));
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

        report(CreatePolicyDiagnostic(
            Rule,
            invocation.ArgumentList.Arguments[0].Expression,
            outerMember.Name.Identifier.ValueText));
    }

    private static Diagnostic CreatePolicyDiagnostic(
        DiagnosticDescriptor descriptor,
        SyntaxNode node,
        params object[] messageArguments)
    {
        SyntaxNode context = node.AncestorsAndSelf().FirstOrDefault(candidate =>
            candidate is StatementSyntax or ArrowExpressionClauseSyntax or MemberDeclarationSyntax) ?? node;
        var fingerprintInput = new StringBuilder(context.Kind().ToString());
        foreach (SyntaxToken token in context.DescendantTokens(descendIntoTrivia: false))
        {
            string text = token.Text.Replace("\r\n", "\n").Replace('\r', '\n');
            string kind = token.Kind().ToString();
            fingerprintInput
                .Append('|')
                .Append(kind.Length.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(kind)
                .Append(':')
                .Append(text.Length.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(text);
        }

        byte[] fingerprintBytes;
        using (SHA256 sha256 = SHA256.Create())
        {
            fingerprintBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(fingerprintInput.ToString()));
        }

        string fingerprint = BitConverter.ToString(fingerprintBytes).Replace("-", string.Empty).ToLowerInvariant();
        var properties = ImmutableDictionary<string, string?>.Empty.Add("PolicyFingerprint", fingerprint);
        return Diagnostic.Create(descriptor, node.GetLocation(), properties, messageArguments);
    }

    private static Dictionary<(string Path, string Id, string Fingerprint), int> ReadBaseline(ImmutableArray<AdditionalText> additionalFiles)
    {
        var baseline = new Dictionary<(string Path, string Id, string Fingerprint), int>();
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
                if (fields.Length != 4
                    || fields[0].Length == 0
                    || fields[1] is not ("AIBOU072" or "AIBOU073")
                    || fields[2].Length != 64
                    || !fields[2].All(Uri.IsHexDigit)
                    || !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                    || count <= 0)
                {
                    continue;
                }

                string path = fields[0].ToLowerInvariant();
                baseline[(path, fields[1], fields[2].ToLowerInvariant())] = count;
            }
        }

        return baseline;
    }

    private static string NormalizePath(string path, string? repositoryRoot)
    {
        string normalized = path.Replace('\\', '/');
        string normalizedRoot = repositoryRoot?.Replace('\\', '/').TrimEnd('/') ?? string.Empty;
        if (normalizedRoot.Length > 0)
        {
            if (normalized.StartsWith(normalizedRoot + "/", System.StringComparison.OrdinalIgnoreCase))
            {
                return normalized.Substring(normalizedRoot.Length + 1).ToLowerInvariant();
            }
        }

        int sourceIndex = normalized.LastIndexOf("/src/", System.StringComparison.OrdinalIgnoreCase);
        return (sourceIndex >= 0 ? normalized.Substring(sourceIndex + 1) : normalized).ToLowerInvariant();
    }

    private static bool IsWaitPolicy(string methodName)
        => methodName is "Delay" or "Join" or "Wait" or "WaitAsync" or "WaitOne";
}
