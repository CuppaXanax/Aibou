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

/// <summary>Semantic diagnostics for allocation sizes, ownership, and expensive value copies.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MemorySafetyAnalyzer : DiagnosticAnalyzer
{
    private const int LargeStackAllocationBytes = 1024;
    private const int LargeValueBytes = 64;

    private static readonly DiagnosticDescriptor StackAllocSize = Rule(
        "AIBOU040", "Risky stack allocation size",
        "stackalloc size is data-dependent or exceeds {0} bytes; bound it explicitly or use pooled storage",
        "Aibou.Memory", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor ArraySizeArithmetic = Rule(
        "AIBOU041", "Unchecked array-size arithmetic",
        "Array length uses unchecked {0} arithmetic that can overflow before allocation",
        "Aibou.Memory", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor ResourceSizeArithmetic = Rule(
        "AIBOU042", "Unchecked resource-size arithmetic",
        "Resource size uses unchecked {0} arithmetic before conversion to an unsigned byte size",
        "Aibou.Memory", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor ArrayPoolReturn = Rule(
        "AIBOU043", "Pooled array may not be returned",
        "ArrayPool buffer '{0}' has no matching Return in its containing method",
        "Aibou.Memory", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor MemoryPoolDispose = Rule(
        "AIBOU044", "Pooled memory owner may not be disposed",
        "MemoryPool owner '{0}' is not returned, disposed, or scoped with using in its containing method",
        "Aibou.Memory", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor NativeMemoryRelease = Rule(
        "AIBOU045", "Native allocation has no visible release",
        "NativeMemory allocation has no matching Free or AlignedFree in its containing type",
        "Aibou.Memory", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor HGlobalRelease = Rule(
        "AIBOU046", "HGlobal allocation has no visible release",
        "AllocHGlobal allocation has no matching FreeHGlobal in its containing type",
        "Aibou.Memory", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor LargeValueParameter = Rule(
        "AIBOU047", "Large value passed by value",
        "Value type '{0}' is at least {1} bytes and is passed by value",
        "Aibou.Performance", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor LargeValueReturn = Rule(
        "AIBOU048", "Large value returned by value",
        "Value type '{0}' is at least {1} bytes and is returned by value",
        "Aibou.Performance", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor LargeValueCopy = Rule(
        "AIBOU049", "Large value copied",
        "Assignment copies value type '{0}', which is at least {1} bytes",
        "Aibou.Performance", DiagnosticSeverity.Info);

    private static readonly ImmutableArray<DiagnosticDescriptor> Supported = ImmutableArray.Create(
        StackAllocSize, ArraySizeArithmetic, ResourceSizeArithmetic, ArrayPoolReturn,
        MemoryPoolDispose, NativeMemoryRelease, HGlobalRelease, LargeValueParameter,
        LargeValueReturn, LargeValueCopy);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Supported;

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeStackAlloc, SyntaxKind.StackAllocArrayCreationExpression);
        context.RegisterOperationAction(AnalyzeArrayCreation, OperationKind.ArrayCreation);
        context.RegisterOperationAction(AnalyzeBinary, OperationKind.Binary);
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzeAssignment, OperationKind.SimpleAssignment);
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
    }

    private static void AnalyzeStackAlloc(SyntaxNodeAnalysisContext context)
    {
        if (IsGenerated(context.Node.SyntaxTree.FilePath)
            || context.Node is not StackAllocArrayCreationExpressionSyntax stackAlloc
            || stackAlloc.Type is not ArrayTypeSyntax arrayType
            || arrayType.RankSpecifiers.Count != 1
            || arrayType.RankSpecifiers[0].Sizes.Count != 1)
        {
            return;
        }

        ExpressionSyntax lengthExpression = arrayType.RankSpecifiers[0].Sizes[0];
        Optional<object?> constant = context.SemanticModel.GetConstantValue(lengthExpression, context.CancellationToken);
        ITypeSymbol? elementType = context.SemanticModel.GetTypeInfo(arrayType.ElementType, context.CancellationToken).Type;
        ITypeSymbol? stackAllocType = context.SemanticModel.GetTypeInfo(stackAlloc, context.CancellationToken).Type;
        elementType ??= stackAllocType switch
        {
            INamedTypeSymbol { Name: "Span" or "ReadOnlySpan", TypeArguments.Length: 1 } span => span.TypeArguments[0],
            IPointerTypeSymbol pointer => pointer.PointedAtType,
            _ => stackAllocType,
        };
        int elementSize = EstimateSize(elementType);
        if (constant is { HasValue: true, Value: int count })
        {
            long bytes = (long)count * elementSize;
            if (bytes > LargeStackAllocationBytes)
            {
                Report(context, StackAllocSize, stackAlloc.GetLocation(), LargeStackAllocationBytes);
            }

            return;
        }

        // A variable-size stack allocation is inherently dependent on input or runtime state.
        Report(context, StackAllocSize, stackAlloc.GetLocation(), LargeStackAllocationBytes);
    }

    private static void AnalyzeArrayCreation(OperationAnalysisContext context)
    {
        if (IsGenerated(context.Operation.Syntax.SyntaxTree.FilePath)
            || context.Operation is not IArrayCreationOperation array)
        {
            return;
        }

        foreach (IOperation dimension in array.DimensionSizes)
        {
            IOperation? arithmetic = FindUncheckedSizeArithmetic(dimension);
            if (arithmetic is not null)
            {
                Report(context, ArraySizeArithmetic, arithmetic, ((IBinaryOperation)arithmetic).OperatorKind.ToString().ToLowerInvariant());
                return;
            }
        }
    }

    private static void AnalyzeBinary(OperationAnalysisContext context)
    {
        if (IsGenerated(context.Operation.Syntax.SyntaxTree.FilePath)
            || context.Operation is not IBinaryOperation binary
            || binary.IsChecked
            || binary.Type?.SpecialType != SpecialType.System_Int32
            || binary.OperatorKind is not (BinaryOperatorKind.Multiply or BinaryOperatorKind.Add or BinaryOperatorKind.Subtract)
            || !HasRuntimeOperand(binary)
            || !IsResourceSizeExpression(binary) && !IsPooledRentSize(binary))
        {
            return;
        }

        DiagnosticDescriptor descriptor = IsPooledRentSize(binary) ? ArraySizeArithmetic : ResourceSizeArithmetic;
        Report(context, descriptor, binary, binary.OperatorKind.ToString().ToLowerInvariant());
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        if (IsGenerated(context.Operation.Syntax.SyntaxTree.FilePath)
            || context.Operation is not IInvocationOperation invocation)
        {
            return;
        }

        IMethodSymbol method = invocation.TargetMethod;
        string typeName = method.ContainingType.OriginalDefinition.ToDisplayString();
        if (typeName == "System.Buffers.ArrayPool<T>" && method.Name == "Rent")
        {
            AnalyzeArrayPoolRent(context, invocation);
            return;
        }

        if (typeName == "System.Buffers.MemoryPool<T>" && method.Name == "Rent")
        {
            AnalyzeMemoryPoolRent(context, invocation);
            return;
        }

        if (typeName == "System.Runtime.InteropServices.NativeMemory"
            && method.Name is "Alloc" or "AllocZeroed" or "AlignedAlloc")
        {
            IMethodSymbol? containingMethod = context.ContainingSymbol as IMethodSymbol;
            string? allocatedName = AssignedTargetName(invocation);
            bool returned = IsDirectlyReturned(invocation)
                || containingMethod is not null && allocatedName is not null && IsLocalReturned(containingMethod, allocatedName);
            if (!returned && !HasNativeRelease(GetContainingType(context.ContainingSymbol), allocatedName))
            {
                Report(context, NativeMemoryRelease, invocation);
            }

            return;
        }

        if (typeName == "System.Runtime.InteropServices.Marshal" && method.Name == "AllocHGlobal")
        {
            IMethodSymbol? containingMethod = context.ContainingSymbol as IMethodSymbol;
            string? allocatedName = AssignedTargetName(invocation);
            bool returned = IsDirectlyReturned(invocation)
                || containingMethod is not null && allocatedName is not null && IsLocalReturned(containingMethod, allocatedName);
            if (!returned && !HasMarshalRelease(GetContainingType(context.ContainingSymbol), allocatedName))
            {
                Report(context, HGlobalRelease, invocation);
            }
        }
    }

    private static void AnalyzeArrayPoolRent(OperationAnalysisContext context, IInvocationOperation invocation)
    {
        IMethodSymbol? method = context.ContainingSymbol as IMethodSymbol;
        string? localName = AssignedLocalName(invocation);
        if (method is null || IsOwnershipTransferred(invocation)
            || localName is not null && IsLocalReturned(method, localName)
            || localName is not null && HasMatchingArrayPoolReturn(method, localName))
        {
            return;
        }

        Report(context, ArrayPoolReturn, invocation, localName ?? "returned buffer");
    }

    private static void AnalyzeMemoryPoolRent(OperationAnalysisContext context, IInvocationOperation invocation)
    {
        IMethodSymbol? method = context.ContainingSymbol as IMethodSymbol;
        string? localName = AssignedLocalName(invocation);
        if (method is null || IsScopedOwner(invocation) || IsOwnershipTransferred(invocation)
            || localName is not null && IsLocalReturned(method, localName)
            || HasOwnerRelease(method, invocation))
        {
            return;
        }

        string name = localName ?? "owner";
        Report(context, MemoryPoolDispose, invocation, name);
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;
        foreach (IParameterSymbol parameter in method.Parameters)
        {
            if (parameter.RefKind != RefKind.None || !IsLargeValueType(parameter.Type))
            {
                continue;
            }

            Report(context, LargeValueParameter, parameter, parameter.Type.ToDisplayString(), LargeValueBytes);
        }

        if (method.ReturnsByRef || method.ReturnsByRefReadonly || !IsLargeValueType(method.ReturnType))
        {
            return;
        }

        foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not MethodDeclarationSyntax declaration
                || declaration.ExpressionBody is null && declaration.Body is null
                || IsGenerated(declaration.SyntaxTree.FilePath))
            {
                continue;
            }

            Report(context, LargeValueReturn, method, method.ReturnType.ToDisplayString(), LargeValueBytes);
            break;
        }
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context)
    {
        if (IsGenerated(context.Operation.Syntax.SyntaxTree.FilePath)
            || context.Operation is not ISimpleAssignmentOperation assignment
            || !IsLargeValueType(assignment.Value.Type)
            || assignment.Value.Type?.IsValueType != true)
        {
            return;
        }

        Report(context, LargeValueCopy, assignment, assignment.Value.Type!.ToDisplayString(), LargeValueBytes);
    }

    private static IOperation? FindUncheckedSizeArithmetic(IOperation operation)
    {
        if (operation is IBinaryOperation binary)
        {
            if (!binary.IsChecked && binary.Type?.SpecialType == SpecialType.System_Int32
                && binary.OperatorKind is BinaryOperatorKind.Multiply or BinaryOperatorKind.Add
                && HasRuntimeOperand(binary))
            {
                return binary;
            }

            IOperation? nested = FindUncheckedSizeArithmetic(binary.LeftOperand);
            return nested ?? FindUncheckedSizeArithmetic(binary.RightOperand);
        }

        foreach (IOperation child in operation.ChildOperations)
        {
            IOperation? nested = FindUncheckedSizeArithmetic(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static bool IsResourceSizeExpression(IOperation operation)
    {
        for (IOperation? current = operation; current is not null; current = current.Parent)
        {
            if (current is IConversionOperation conversion
                && conversion.Type?.SpecialType == SpecialType.System_UIntPtr)
            {
                return true;
            }

            if (current is IObjectCreationOperation creation
                && creation.Constructor?.ContainingType.Name == "RhiBufferDesc")
            {
                return true;
            }

            if (current is IInvocationOperation invocation
                && (invocation.TargetMethod.Name is "CreateBuffer" or "CreateRawBufferResource"
                    or "UploadBufferData" or "Alloc" or "AllocZeroed" or "AlignedAlloc" or "AllocHGlobal"))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsPooledRentSize(IOperation operation)
    {
        for (IOperation? current = operation; current is not null; current = current.Parent)
        {
            if (current is IInvocationOperation invocation
                && invocation.TargetMethod.Name == "Rent"
                && invocation.TargetMethod.ContainingType.OriginalDefinition.ToDisplayString() == "System.Buffers.ArrayPool<T>")
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasRuntimeOperand(IBinaryOperation binary)
        => !binary.LeftOperand.ConstantValue.HasValue || !binary.RightOperand.ConstantValue.HasValue;

    private static bool HasMatchingArrayPoolReturn(IMethodSymbol method, string localName)
        => FindInvocations(method).Any(invocation =>
            invocation.Expression.ToString().Contains("ArrayPool", StringComparison.Ordinal)
            && invocation.Expression.ToString().EndsWith(".Return", StringComparison.Ordinal)
            && invocation.ArgumentList.Arguments.Any(argument => argument.Expression.ToString() == localName));

    private static bool HasOwnerRelease(IMethodSymbol method, IInvocationOperation rent)
    {
        string? localName = AssignedLocalName(rent);
        if (localName is null)
        {
            return false;
        }

        foreach (InvocationExpressionSyntax invocation in FindInvocations(method))
        {
            string expression = invocation.Expression.ToString();
            if (!expression.EndsWith(".Dispose", StringComparison.Ordinal)
                && !expression.EndsWith(".Return", StringComparison.Ordinal))
            {
                continue;
            }

            if (expression.StartsWith(localName + ".", StringComparison.Ordinal)
                || invocation.ArgumentList.Arguments.Any(argument => argument.Expression.ToString() == localName))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsScopedOwner(IInvocationOperation rent)
    {
        SyntaxNode? parent = rent.Syntax.Parent;
        while (parent is not null && parent is not LocalDeclarationStatementSyntax
               && parent is not UsingStatementSyntax)
        {
            parent = parent.Parent;
        }

        return parent is UsingStatementSyntax
            || parent is LocalDeclarationStatementSyntax local && local.UsingKeyword != default;
    }

    private static IEnumerable<InvocationExpressionSyntax> FindInvocations(IMethodSymbol method)
    {
        foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
        {
            SyntaxNode syntax = reference.GetSyntax();
            foreach (InvocationExpressionSyntax invocation in syntax.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                yield return invocation;
            }
        }
    }

    private static bool HasNativeRelease(INamedTypeSymbol? containingType, string? allocatedName)
    {
        if (containingType is null || allocatedName is null)
        {
            return false;
        }

        return FindTypeInvocations(containingType).Any(invocation =>
        {
            string expression = invocation.Expression.ToString();
            return expression.Contains("NativeMemory", StringComparison.Ordinal)
                && (expression.EndsWith(".Free", StringComparison.Ordinal) || expression.EndsWith(".AlignedFree", StringComparison.Ordinal))
                && ReferencesName(invocation, allocatedName);
        });
    }

    private static bool HasMarshalRelease(INamedTypeSymbol? containingType, string? allocatedName)
    {
        if (containingType is null || allocatedName is null)
        {
            return false;
        }

        return FindTypeInvocations(containingType).Any(invocation =>
            invocation.Expression.ToString().Contains("Marshal", StringComparison.Ordinal)
            && invocation.Expression.ToString().EndsWith(".FreeHGlobal", StringComparison.Ordinal)
            && ReferencesName(invocation, allocatedName));
    }

    private static bool ReferencesName(InvocationExpressionSyntax invocation, string name)
        => invocation.ArgumentList.Arguments.Any(argument =>
            argument.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                .Any(identifier => identifier.Identifier.ValueText == name));

    private static IEnumerable<InvocationExpressionSyntax> FindTypeInvocations(INamedTypeSymbol type)
    {
        foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
        {
            SyntaxNode syntax = reference.GetSyntax();
            foreach (InvocationExpressionSyntax invocation in syntax.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                yield return invocation;
            }
        }
    }

    private static string? AssignedLocalName(IInvocationOperation invocation)
    {
        IOperation operation = invocation;
        while (operation.Parent is IConversionOperation or IParenthesizedOperation)
        {
            operation = operation.Parent;
        }

        if (operation.Parent is IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator })
        {
            return declarator.Symbol.Name;
        }

        if (operation.Parent is ISimpleAssignmentOperation { Target: ILocalReferenceOperation local })
        {
            return local.Local.Name;
        }

        return null;
    }

    private static string? AssignedTargetName(IInvocationOperation invocation)
    {
        IOperation operation = invocation;
        while (operation.Parent is IConversionOperation or IParenthesizedOperation)
        {
            operation = operation.Parent;
        }

        return operation.Parent switch
        {
            IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator } => declarator.Symbol.Name,
            ISimpleAssignmentOperation { Target: ILocalReferenceOperation local } => local.Local.Name,
            ISimpleAssignmentOperation { Target: IFieldReferenceOperation field } => field.Field.Name,
            _ => null,
        };
    }

    private static bool IsDirectlyReturned(IInvocationOperation invocation)
    {
        IOperation operation = invocation;
        while (operation.Parent is IConversionOperation or IParenthesizedOperation)
        {
            operation = operation.Parent;
        }

        return operation.Parent is IReturnOperation;
    }

    private static bool IsOwnershipTransferred(IInvocationOperation invocation)
    {
        IOperation operation = invocation;
        while (operation.Parent is IConversionOperation or IParenthesizedOperation)
        {
            operation = operation.Parent;
        }

        return operation.Parent is IReturnOperation
            || operation.Parent is ISimpleAssignmentOperation { Target: IFieldReferenceOperation };
    }

    private static bool IsLocalReturned(IMethodSymbol method, string localName)
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal) { localName };
        foreach (SyntaxReference reference in method.DeclaringSyntaxReferences)
        {
            SyntaxNode syntax = reference.GetSyntax();
            bool added;
            do
            {
                added = false;
                foreach (AssignmentExpressionSyntax assignment in syntax.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>())
                {
                    if (assignment.Right is IdentifierNameSyntax source && aliases.Contains(source.Identifier.ValueText)
                        && assignment.Left is IdentifierNameSyntax target)
                    {
                        added |= aliases.Add(target.Identifier.ValueText);
                    }
                }
            }
            while (added);

            foreach (ReturnStatementSyntax returnStatement in syntax.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>())
            {
                if (returnStatement.Expression is not null
                    && returnStatement.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                        .Any(identifier => aliases.Contains(identifier.Identifier.ValueText)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsLargeValueType(ITypeSymbol? type)
        => type is not null && type.IsValueType && EstimateSize(type) >= LargeValueBytes;

    private static int EstimateSize(ITypeSymbol? type)
    {
        if (type is null)
        {
            return 0;
        }

        if (type.TypeKind == TypeKind.Enum && type is INamedTypeSymbol enumType)
        {
            return EstimateSize(enumType.EnumUnderlyingType);
        }

        return type.SpecialType switch
        {
            SpecialType.System_Boolean or SpecialType.System_Byte or SpecialType.System_SByte => 1,
            SpecialType.System_Char or SpecialType.System_Int16 or SpecialType.System_UInt16 => 2,
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Single => 4,
            SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Double => 8,
            SpecialType.System_Decimal => 16,
            SpecialType.System_IntPtr or SpecialType.System_UIntPtr => IntPtr.Size,
            _ => EstimateCompositeSize(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default)),
        };
    }

    private static int EstimateCompositeSize(ITypeSymbol type, HashSet<ITypeSymbol> visiting)
    {
        if (type is not INamedTypeSymbol named || !type.IsValueType || !visiting.Add(type))
        {
            return type.IsValueType ? 0 : IntPtr.Size;
        }

        int size = 0;
        foreach (IFieldSymbol field in named.GetMembers().OfType<IFieldSymbol>())
        {
            if (!field.IsStatic)
            {
                size = Math.Min(4096, size + EstimateSizeRecursive(field.Type, visiting));
            }
        }
        visiting.Remove(type);
        return size;
    }

    private static int EstimateSizeRecursive(ITypeSymbol type, HashSet<ITypeSymbol> visiting)
    {
        if (type.SpecialType != SpecialType.None || type.TypeKind == TypeKind.Enum)
        {
            return EstimateSize(type);
        }

        if (type.IsReferenceType)
        {
            return IntPtr.Size;
        }

        return EstimateCompositeSize(type, visiting);
    }

    private static void Report(OperationAnalysisContext context, DiagnosticDescriptor rule, IOperation operation, params object[] args)
        => context.ReportDiagnostic(Diagnostic.Create(rule, operation.Syntax.GetLocation(), args));

    private static void Report(SyntaxNodeAnalysisContext context, DiagnosticDescriptor rule, Location location, params object[] args)
        => context.ReportDiagnostic(Diagnostic.Create(rule, location, args));

    private static void Report(SymbolAnalysisContext context, DiagnosticDescriptor rule, ISymbol symbol, params object[] args)
        => context.ReportDiagnostic(Diagnostic.Create(rule, symbol.Locations.FirstOrDefault(), args));

    private static DiagnosticDescriptor Rule(string id, string title, string message, string category, DiagnosticSeverity severity)
        => new(id, title, message, category, severity, isEnabledByDefault: true);

    private static bool IsGenerated(string? path)
        => !string.IsNullOrEmpty(path)
            && (path!.Replace('\\', '/').IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0
                || path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase));

    private static INamedTypeSymbol? GetContainingType(ISymbol symbol)
        => symbol as INamedTypeSymbol ?? symbol.ContainingType;
}
