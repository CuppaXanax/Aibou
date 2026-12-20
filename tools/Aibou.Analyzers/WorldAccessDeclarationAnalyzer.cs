using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WorldAccessDeclarationAnalyzer : DiagnosticAnalyzer
{
    private const string WorldSystemName = "Aibou.World.IWorldSystem";
    private const string WorldName = "Aibou.World.EntityWorld";
    private const string TableName = "Aibou.World.ComponentTable<T>";
    private const string DescriptorName = "Aibou.World.SystemAccessDescriptor";

    private static readonly DiagnosticDescriptor UndeclaredAccess = new(
        "AIBOU081",
        "Undeclared ECS component access",
        "System '{0}' {1}s component '{2}' without declaring that access",
        "Aibou.World",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Declare direct component-table reads and writes in the system's SystemAccessDescriptor.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(UndeclaredAccess);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeSystemDeclaration, SyntaxKind.ClassDeclaration);
    }

    private static void AnalyzeSystemDeclaration(SyntaxNodeAnalysisContext context)
    {
        var declaration = (ClassDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is not INamedTypeSymbol system
            || !ImplementsWorldSystem(system))
        {
            return;
        }

        SyntaxReference? firstDeclaration = GetFirstDeclaration(system, context.Compilation);
        if (firstDeclaration is null
            || firstDeclaration.SyntaxTree != declaration.SyntaxTree
            || firstDeclaration.Span.Start != declaration.SpanStart)
        {
            return;
        }

        if (!TryReadDeclaration(system, context.Compilation, context.CancellationToken, out HashSet<ITypeSymbol> reads, out HashSet<ITypeSymbol> writes))
        {
            return;
        }

        foreach (IMethodSymbol method in system.GetMembers("Execute").OfType<IMethodSymbol>())
        {
            foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax(context.CancellationToken) is MethodDeclarationSyntax execute)
                {
                    SemanticModel executeModel = GetSemanticModel(context.Compilation, execute.SyntaxTree);
                    AnalyzeExecute(context, executeModel, execute, system, reads, writes);
                }
            }
        }
    }

    private static SyntaxReference? GetFirstDeclaration(INamedTypeSymbol system, Compilation compilation)
    {
        foreach (SyntaxTree tree in compilation.SyntaxTrees)
        {
            foreach (SyntaxReference reference in system.DeclaringSyntaxReferences)
            {
                if (reference.SyntaxTree == tree)
                {
                    return reference;
                }
            }
        }
        return null;
    }

    private static bool ImplementsWorldSystem(INamedTypeSymbol type)
    {
        foreach (INamedTypeSymbol contract in type.AllInterfaces)
        {
            if (contract.ToDisplayString() == WorldSystemName)
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryReadDeclaration(
        INamedTypeSymbol system,
        Compilation compilation,
        System.Threading.CancellationToken cancellationToken,
        out HashSet<ITypeSymbol> reads,
        out HashSet<ITypeSymbol> writes)
    {
        reads = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        writes = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        IPropertySymbol? access = system.GetMembers("Access").OfType<IPropertySymbol>().FirstOrDefault();
        if (access is null)
        {
            return false;
        }

        foreach (SyntaxReference reference in access.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is not PropertyDeclarationSyntax property)
            {
                continue;
            }
            SemanticModel model = GetSemanticModel(compilation, property.SyntaxTree);

            ExpressionSyntax? expression = property.Initializer?.Value ?? property.ExpressionBody?.Expression;
            if (expression is null && property.AccessorList?.Accessors.Count == 1)
            {
                AccessorDeclarationSyntax accessor = property.AccessorList.Accessors[0];
                expression = accessor.ExpressionBody?.Expression;
                if (expression is null
                    && accessor.Body?.Statements.Count == 1
                    && accessor.Body.Statements[0] is ReturnStatementSyntax { Expression: not null } ret)
                {
                    expression = ret.Expression;
                }
            }

            if (expression is not null
                && model.GetSymbolInfo(expression, cancellationToken).Symbol is IFieldSymbol field)
            {
                foreach (SyntaxReference fieldReference in field.DeclaringSyntaxReferences)
                {
                    if (fieldReference.GetSyntax(cancellationToken) is VariableDeclaratorSyntax variable
                        && variable.Initializer is not null)
                    {
                        expression = variable.Initializer.Value;
                        model = GetSemanticModel(compilation, variable.SyntaxTree);
                        break;
                    }
                }
            }

            if (expression is null)
            {
                return false;
            }

            bool sawDeclaration = false;
            foreach (InvocationExpressionSyntax invocation in expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetOperation(invocation, cancellationToken) is not IInvocationOperation operation
                    || operation.TargetMethod.ContainingType.ToDisplayString() != DescriptorName
                    || operation.TargetMethod.TypeArguments.Length != 1)
                {
                    continue;
                }

                ITypeSymbol component = operation.TargetMethod.TypeArguments[0];
                if (operation.TargetMethod.Name == "Read")
                {
                    reads.Add(component);
                    sawDeclaration = true;
                }
                else if (operation.TargetMethod.Name == "Write")
                {
                    writes.Add(component);
                    sawDeclaration = true;
                }
            }
            bool directlyBuilt = expression.DescendantNodesAndSelf()
                .OfType<ObjectCreationExpressionSyntax>()
                .Any(creation => model.GetTypeInfo(creation, cancellationToken).Type?.ToDisplayString() == DescriptorName);
            return sawDeclaration || directlyBuilt;
        }

        return false;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "RS1030:Do not invoke Compilation.GetSemanticModel() method within a diagnostic analyzer",
        Justification = "Partial system declarations require binding syntax references from their own trees.")]
    private static SemanticModel GetSemanticModel(Compilation compilation, SyntaxTree tree) =>
        compilation.GetSemanticModel(tree);

    private static void AnalyzeExecute(
        SyntaxNodeAnalysisContext context,
        SemanticModel model,
        MethodDeclarationSyntax execute,
        INamedTypeSymbol system,
        HashSet<ITypeSymbol> reads,
        HashSet<ITypeSymbol> writes)
    {
        foreach (InvocationExpressionSyntax invocation in execute.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (HasNestedFunctionBoundary(invocation, execute)
                || model.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation operation
                || operation.TargetMethod.ContainingType.OriginalDefinition.ToDisplayString() != TableName
                || operation.TargetMethod.ContainingType.TypeArguments.Length != 1)
            {
                continue;
            }

            string methodName = operation.TargetMethod.Name;
            bool? write = methodName switch
            {
                "Set" or "Remove" or "GetRef" => true,
                "Has" or "GetReadOnlyRef" => false,
                _ => null
            };
            if (write is null)
            {
                continue;
            }

            ReportIfUndeclared(context, system, operation.TargetMethod.ContainingType.TypeArguments[0], write.Value, invocation.GetLocation(), reads, writes);
        }

        foreach (MemberAccessExpressionSyntax member in execute.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            if (HasNestedFunctionBoundary(member, execute)
                || model.GetOperation(member, context.CancellationToken) is not IPropertyReferenceOperation operation
                || operation.Property.ContainingType.OriginalDefinition.ToDisplayString() != TableName
                || operation.Property.ContainingType.TypeArguments.Length != 1)
            {
                continue;
            }

            bool? write = operation.Property.Name switch
            {
                "Values" => true,
                "ReadOnlyValues" or "Entities" or "Count" => false,
                _ => null
            };
            if (write is null)
            {
                continue;
            }

            ReportIfUndeclared(context, system, operation.Property.ContainingType.TypeArguments[0], write.Value, member.GetLocation(), reads, writes);
        }
    }

    private static bool HasNestedFunctionBoundary(SyntaxNode node, SyntaxNode execute)
    {
        for (SyntaxNode? parent = node.Parent; parent is not null && parent != execute; parent = parent.Parent)
        {
            if (parent is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)
            {
                return true;
            }
        }
        return false;
    }

    private static void ReportIfUndeclared(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol system,
        ITypeSymbol component,
        bool write,
        Location location,
        HashSet<ITypeSymbol> reads,
        HashSet<ITypeSymbol> writes)
    {
        bool allowed = writes.Contains(component) || (!write && reads.Contains(component));
        if (!allowed)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                UndeclaredAccess,
                location,
                system.Name,
                write ? "write" : "read",
                component.Name));
        }
    }
}
