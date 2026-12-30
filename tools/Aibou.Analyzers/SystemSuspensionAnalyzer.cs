using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SystemSuspensionAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "AIBOU087", "World systems must be synchronous", "Move '{0}' out of IWorldSystem.Execute into a frame script",
        "Aibou.World", DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.MethodDeclaration);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var method = (MethodDeclarationSyntax)context.Node;
        if (method.Identifier.ValueText != "Execute" ||
            context.SemanticModel.GetDeclaredSymbol(method, context.CancellationToken) is not IMethodSymbol symbol ||
            !symbol.ContainingType.AllInterfaces.Any(i => i.ToDisplayString() == "Aibou.World.IWorldSystem" &&
                i.GetMembers("Execute").Any(m => SymbolEqualityComparer.Default.Equals(symbol.ContainingType.FindImplementationForInterfaceMember(m), symbol))))
        {
            return;
        }
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        Visit(symbol);

        void Visit(IMethodSymbol current)
        {
            if (!visited.Add(current.OriginalDefinition))
            {
                return;
            }
            foreach (var reference in current.DeclaringSyntaxReferences)
            {
                var syntax = reference.GetSyntax(context.CancellationToken);
#pragma warning disable RS1030 // Same-type helpers can be declared in another partial file.
                var model = syntax.SyntaxTree == context.Node.SyntaxTree ? context.SemanticModel : context.Compilation.GetSemanticModel(syntax.SyntaxTree);
#pragma warning restore RS1030
                foreach (var node in syntax.DescendantNodes(n => n == syntax || n is not LocalFunctionStatementSyntax))
                {
                    if (node is AwaitExpressionSyntax suspension)
                    {
                        context.ReportDiagnostic(Diagnostic.Create(Rule, suspension.AwaitKeyword.GetLocation(), "await"));
                    }
                    else if (node is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Result" } member &&
                        model.GetSymbolInfo(member, context.CancellationToken).Symbol is IPropertySymbol property && IsTask(property.ContainingType))
                    {
                        context.ReportDiagnostic(Diagnostic.Create(Rule, member.Name.GetLocation(), "Result"));
                    }
                    else if (node is InvocationExpressionSyntax call &&
                        model.GetSymbolInfo(call, context.CancellationToken).Symbol is IMethodSymbol target)
                    {
                        if (SymbolEqualityComparer.Default.Equals(target.ContainingType, symbol.ContainingType))
                        {
                            Visit(target);
                        }
                        else if ((target.Name is "Wait" or "WaitAll" or "WaitAny" or "Delay" && IsTask(target.ContainingType)) ||
                            (target.Name == "Sleep" && target.ContainingType.ToDisplayString() == "System.Threading.Thread") ||
                            (target.Name == "GetResult" && call.Expression is MemberAccessExpressionSyntax
                                { Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } } }))
                        {
                            context.ReportDiagnostic(Diagnostic.Create(Rule, call.GetLocation(), target.Name));
                        }
                    }
                }
            }
        }
    }

    private static bool IsTask(INamedTypeSymbol type) => type.Name is "Task" or "ValueTask" &&
        type.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks";
}
