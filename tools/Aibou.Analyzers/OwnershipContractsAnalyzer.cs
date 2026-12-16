using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

/// <summary>Checks ownership, lifetime, and thread-affinity contracts declared by engine APIs.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OwnershipContractsAnalyzer : DiagnosticAnalyzer
{
    private const string ContractNamespace = "Aibou.Core.Diagnostics.";
    private static readonly DiagnosticDescriptor BorrowedEscape = Rule("AIBOU021", "Borrowed value escapes", "Borrowed value '{0}' cannot escape into a field, return value, or captured closure", "Aibou.Ownership");
    private static readonly DiagnosticDescriptor BorrowedTransfer = Rule("AIBOU022", "Borrowed value is consumed", "Borrowed value '{0}' cannot be disposed or transferred", "Aibou.Ownership");
    private static readonly DiagnosticDescriptor OwnedResultIgnored = Rule("AIBOU023", "Owned result is ignored", "Owned result of '{0}' must be disposed, retained, or transferred", "Aibou.Ownership");
    private static readonly DiagnosticDescriptor OwnedLocalNotReleased = Rule("AIBOU024", "Owned local is not released", "Owned value '{0}' is not disposed or transferred before this method exits", "Aibou.Ownership");
    private static readonly DiagnosticDescriptor FrameScopedEscape = Rule("AIBOU025", "Frame-scoped value escapes", "Frame-scoped value '{0}' cannot escape into a field or return value", "Aibou.Lifetime");
    private static readonly DiagnosticDescriptor FrameScopedAcrossAwait = Rule("AIBOU026", "Frame-scoped value crosses an await", "Frame-scoped value '{0}' is used after an await and may outlive its frame", "Aibou.Lifetime");
    private static readonly DiagnosticDescriptor ThreadAffineAccess = Rule("AIBOU027", "Thread-affine API accessed without affinity", "Access to thread-affine API '{0}' must occur in a method marked [ThreadAffine]", "Aibou.Threading");
    private static readonly DiagnosticDescriptor MustDisposeResultIgnored = Rule("AIBOU028", "Must-dispose result is ignored", "Result of '{0}' must be disposed", "Aibou.Ownership");
    private static readonly DiagnosticDescriptor MustDisposeLocalNotReleased = Rule("AIBOU029", "Must-dispose local is not released", "Must-dispose value '{0}' is not disposed or transferred before this method exits", "Aibou.Ownership");
    private static readonly DiagnosticDescriptor OwnedParameterNotReleased = Rule("AIBOU030", "Owned parameter is not released", "Owned parameter '{0}' is not disposed or transferred before this method exits", "Aibou.Ownership");

    private static readonly ImmutableArray<DiagnosticDescriptor> Supported = ImmutableArray.Create(
        BorrowedEscape, BorrowedTransfer, OwnedResultIgnored, OwnedLocalNotReleased,
        FrameScopedEscape, FrameScopedAcrossAwait, ThreadAffineAccess,
        MustDisposeResultIgnored, MustDisposeLocalNotReleased, OwnedParameterNotReleased);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Supported;

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationBlockAction(AnalyzeOperationBlock);
        context.RegisterOperationAction(AnalyzeThreadAffineInvocation, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzeThreadAffineProperty, OperationKind.PropertyReference);
        context.RegisterOperationAction(AnalyzeThreadAffineField, OperationKind.FieldReference);
        context.RegisterOperationAction(AnalyzeThreadAffineCreation, OperationKind.ObjectCreation);
    }

    private static void AnalyzeOperationBlock(OperationBlockAnalysisContext context)
    {
        if (context.OwningSymbol is not IMethodSymbol method)
        {
            return;
        }

        var state = new FlowState(context, method);
        foreach (IOperation block in context.OperationBlocks)
        {
            state.Visit(block);
        }
        state.ReportUnreleased();
    }

    private static void AnalyzeThreadAffineInvocation(OperationAnalysisContext context)
    {
        var operation = (IInvocationOperation)context.Operation;
        CheckThreadAffinity(context, operation.TargetMethod, operation);
    }

    private static void AnalyzeThreadAffineProperty(OperationAnalysisContext context)
    {
        var operation = (IPropertyReferenceOperation)context.Operation;
        CheckThreadAffinity(context, operation.Property, operation);
    }

    private static void AnalyzeThreadAffineField(OperationAnalysisContext context)
    {
        var operation = (IFieldReferenceOperation)context.Operation;
        CheckThreadAffinity(context, operation.Field, operation);
    }

    private static void AnalyzeThreadAffineCreation(OperationAnalysisContext context)
    {
        var operation = (IObjectCreationOperation)context.Operation;
        if (operation.Constructor is not null)
        {
            CheckThreadAffinity(context, operation.Constructor, operation);
        }
    }

    private static void CheckThreadAffinity(OperationAnalysisContext context, ISymbol member, IOperation operation)
    {
        if (!HasAttribute(member, ContractNamespace + "ThreadAffineAttribute")
            && !HasAttribute(member.ContainingType, ContractNamespace + "ThreadAffineAttribute"))
        {
            return;
        }

        ISymbol caller = context.ContainingSymbol;
        for (IOperation? parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IAnonymousFunctionOperation lambda)
            {
                caller = lambda.Symbol;
                break;
            }
            if (parent is ILocalFunctionOperation local)
            {
                caller = local.Symbol;
                break;
            }
        }
        if (HasAttribute(caller, ContractNamespace + "ThreadAffineAttribute")
            || HasAttribute(caller.ContainingType, ContractNamespace + "ThreadAffineAttribute"))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(ThreadAffineAccess, operation.Syntax.GetLocation(), member.ToDisplayString()));
    }

    private static bool HasAttribute(ISymbol? symbol, string metadataName)
        => symbol?.GetAttributes().Any(attribute =>
            string.Equals(attribute.AttributeClass?.ToDisplayString(), metadataName, StringComparison.Ordinal)) == true;

    private static DiagnosticDescriptor Rule(string id, string title, string message, string category)
        => new(id, title, message, category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    private sealed class FlowState
    {
        private readonly OperationBlockAnalysisContext _context;
        private readonly IMethodSymbol _method;
        private readonly HashSet<ISymbol> _borrowed = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ISymbol> _frameScoped = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ISymbol> _owned = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ISymbol> _mustDispose = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ISymbol> _released = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ISymbol> _transferred = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ISymbol> _reported = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ISymbol, HashSet<ISymbol>> _aliases = new(SymbolEqualityComparer.Default);

        public FlowState(OperationBlockAnalysisContext context, IMethodSymbol method)
        {
            _context = context;
            _method = method;
            foreach (IParameterSymbol parameter in method.Parameters)
            {
                if (HasAttribute(parameter, ContractNamespace + "BorrowedAttribute"))
                {
                    _borrowed.Add(parameter);
                }
                if (HasAttribute(parameter, ContractNamespace + "FrameScopedAttribute"))
                {
                    _frameScoped.Add(parameter);
                }
                if (HasAttribute(parameter, ContractNamespace + "OwnedAttribute"))
                {
                    _owned.Add(parameter);
                }
            }

        }

        public void Visit(IOperation operation)
        {
            if (operation is IAnonymousFunctionOperation anonymous)
            {
                if (_borrowed.Count != 0 || _frameScoped.Count != 0)
                {
                    ReportCapturedContracts(anonymous);
                }
                return;
            }

            foreach (IOperation child in operation.ChildOperations)
            {
                Visit(child);
            }

            switch (operation)
            {
                case IVariableDeclaratorOperation declarator:
                    TrackDeclaration(declarator);
                    break;
                case ISimpleAssignmentOperation assignment:
                    AnalyzeAssignment(assignment);
                    break;
                case IReturnOperation returned:
                    AnalyzeReturn(returned);
                    break;
                case IInvocationOperation invocation:
                    AnalyzeInvocation(invocation);
                    break;
                case IObjectCreationOperation creation:
                    AnalyzeArguments(creation.Arguments);
                    break;
                case IUsingOperation scope when scope.Resources is not IVariableDeclarationGroupOperation:
                    AnalyzeRelease(scope, Unwrap(scope.Resources));
                    break;
                case IExpressionStatementOperation expressionStatement:
                    AnalyzeIgnoredResult(expressionStatement.Operation);
                    break;
                case IAwaitOperation awaitOperation:
                    AnalyzeAwait(awaitOperation);
                    break;
            }
        }

        public void ReportUnreleased()
        {
            foreach (ISymbol symbol in _owned.Concat(_mustDispose).Where(IsUsingLocal))
            {
                MarkGroup(_released, symbol);
            }

            foreach (ISymbol symbol in _owned)
            {
                if (symbol is IParameterSymbol || _released.Contains(symbol) || _transferred.Contains(symbol) || IsUsingLocal(symbol))
                {
                    continue;
                }
                ReportOnce(symbol, OwnedLocalNotReleased);
            }
            foreach (ISymbol symbol in _mustDispose)
            {
                if (_released.Contains(symbol) || _transferred.Contains(symbol) || IsUsingLocal(symbol))
                {
                    continue;
                }
                ReportOnce(symbol, MustDisposeLocalNotReleased);
            }
            foreach (IParameterSymbol parameter in _method.Parameters)
            {
                if (HasAttribute(parameter, ContractNamespace + "OwnedAttribute")
                    && !_released.Contains(parameter) && !_transferred.Contains(parameter))
                {
                    ReportOnce(parameter, OwnedParameterNotReleased);
                }
            }
        }

        private void TrackDeclaration(IVariableDeclaratorOperation declarator)
        {
            if (declarator.Initializer is null)
            {
                return;
            }

            IOperation value = Unwrap(declarator.Initializer.Value);
            if (IsBorrowed(value))
            {
                _borrowed.Add(declarator.Symbol);
                if (IsUsingLocal(declarator.Symbol))
                {
                    Report(BorrowedTransfer, declarator, ReferencedName(value));
                }
            }
            if (IsFrameScoped(value))
            {
                _frameScoped.Add(declarator.Symbol);
            }
            if (IsOwned(value) || IsOwnedSource(value))
            {
                _owned.Add(declarator.Symbol);
            }
            if (IsMustDispose(value) || IsMustDisposeSource(value))
            {
                _mustDispose.Add(declarator.Symbol);
            }
            LinkAliases(declarator.Symbol, value);
        }

        private void AnalyzeAssignment(ISimpleAssignmentOperation assignment)
        {
            IOperation target = Unwrap(assignment.Target);
            IOperation value = Unwrap(assignment.Value);
            if (target is IDiscardOperation)
            {
                AnalyzeIgnoredResult(value);
                return;
            }
            if (target is ILocalReferenceOperation localTarget)
            {
                CopyMembership(_borrowed, localTarget.Local, IsBorrowed(value));
                CopyMembership(_frameScoped, localTarget.Local, IsFrameScoped(value));
                CopyMembership(_owned, localTarget.Local, IsOwned(value) || IsOwnedSource(value));
                CopyMembership(_mustDispose, localTarget.Local, IsMustDispose(value) || IsMustDisposeSource(value));
                LinkAliases(localTarget.Local, value);
            }

            if (target is IFieldReferenceOperation or IPropertyReferenceOperation or IArrayElementReferenceOperation)
            {
                if (IsBorrowed(value))
                {
                    Report(BorrowedEscape, assignment, ReferencedName(value));
                }
                if (IsFrameScoped(value))
                {
                    Report(FrameScopedEscape, assignment, ReferencedName(value));
                }
                if (IsOwned(value))
                {
                    Transfer(value);
                }
                if (IsMustDispose(value))
                {
                    Transfer(value);
                }
            }
        }

        private void AnalyzeReturn(IReturnOperation returned)
        {
            if (returned.ReturnedValue is null)
            {
                return;
            }
            IOperation value = Unwrap(returned.ReturnedValue);
            if (IsBorrowed(value))
            {
                Report(BorrowedEscape, returned, ReferencedName(value));
            }
            if (IsFrameScoped(value))
            {
                Report(FrameScopedEscape, returned, ReferencedName(value));
            }
            if (IsOwned(value) || IsMustDispose(value))
            {
                Transfer(value);
            }
        }

        private void AnalyzeInvocation(IInvocationOperation invocation)
        {
            AnalyzeArguments(invocation.Arguments);
            if (invocation.Instance is not null && IsDisposalMethod(invocation.TargetMethod))
            {
                AnalyzeRelease(invocation, Unwrap(invocation.Instance));
            }
        }

        private void AnalyzeArguments(ImmutableArray<IArgumentOperation> arguments)
        {
            foreach (IArgumentOperation argument in arguments)
            {
                IParameterSymbol? parameter = argument.Parameter;
                if (parameter is null)
                {
                    continue;
                }
                IOperation value = Unwrap(argument.Value);
                if (HasAttribute(parameter, ContractNamespace + "TransfersOwnershipAttribute")
                    || HasAttribute(parameter, ContractNamespace + "OwnedAttribute"))
                {
                    if (IsBorrowed(value))
                    {
                        Report(BorrowedTransfer, argument, ReferencedName(value));
                    }
                    Transfer(value);
                }
            }
        }

        private void AnalyzeIgnoredResult(IOperation operation)
        {
            string name = operation is IInvocationOperation invocation ? invocation.TargetMethod.Name : operation.Type?.Name ?? "resource";
            if (IsOwnedSource(operation))
            {
                Report(OwnedResultIgnored, operation, name);
            }
            else if (IsMustDisposeSource(operation))
            {
                Report(MustDisposeResultIgnored, operation, name);
            }
        }

        private void AnalyzeAwait(IAwaitOperation awaitOperation)
        {
            if (_frameScoped.Count == 0)
            {
                return;
            }

            foreach (IOperation reference in _context.OperationBlocks.SelectMany(Descendants)
                .Where(operation => operation.Syntax.SpanStart >= awaitOperation.Syntax.Span.End))
            {
                foreach (ISymbol symbol in ReferencedSymbols(reference))
                {
                    if (_frameScoped.Contains(symbol))
                    {
                        ReportOnce(symbol, FrameScopedAcrossAwait);
                    }
                }
            }
        }

        private void ReportCapturedContracts(IAnonymousFunctionOperation anonymous)
        {
            DataFlowAnalysis? flow = _context.Compilation.GetSemanticModel(anonymous.Syntax.SyntaxTree)
                .AnalyzeDataFlow(anonymous.Syntax);
            if (flow is null || !flow.Succeeded)
            {
                return;
            }
            foreach (ISymbol captured in flow.CapturedInside)
            {
                if (_borrowed.Contains(captured))
                {
                    ReportOnce(captured, BorrowedEscape);
                }
                if (_frameScoped.Contains(captured))
                {
                    ReportOnce(captured, FrameScopedEscape);
                }
            }
        }

        private bool IsBorrowed(IOperation operation)
            => ReferencedSymbols(operation).Any(_borrowed.Contains);

        private bool IsFrameScoped(IOperation operation)
            => ReferencedSymbols(operation).Any(_frameScoped.Contains)
                || HasAttribute(operation.Type, ContractNamespace + "FrameScopedAttribute")
                || operation is IInvocationOperation invocation
                    && HasAttribute(invocation.TargetMethod.GetReturnTypeAttributes(), ContractNamespace + "FrameScopedAttribute");

        private bool IsOwned(IOperation operation)
            => ReferencedSymbols(operation).Any(_owned.Contains);

        private bool IsMustDispose(IOperation operation)
            => ReferencedSymbols(operation).Any(_mustDispose.Contains);

        private static bool IsOwnedSource(IOperation operation)
            => operation is IInvocationOperation invocation
                && (HasAttribute(invocation.TargetMethod, ContractNamespace + "OwnedAttribute")
                    || HasAttribute(invocation.TargetMethod.GetReturnTypeAttributes(), ContractNamespace + "OwnedAttribute")
                    || HasAttribute(invocation.Type, ContractNamespace + "OwnedAttribute"))
                || operation is IObjectCreationOperation creation
                    && (HasAttribute(creation.Constructor, ContractNamespace + "OwnedAttribute")
                        || HasAttribute(creation.Type, ContractNamespace + "OwnedAttribute"));

        private static bool IsMustDisposeSource(IOperation operation)
            => operation is IInvocationOperation invocation
                && (HasAttribute(invocation.TargetMethod, ContractNamespace + "MustDisposeAttribute")
                    || HasAttribute(invocation.TargetMethod.GetReturnTypeAttributes(), ContractNamespace + "MustDisposeAttribute")
                    || HasAttribute(invocation.Type, ContractNamespace + "MustDisposeAttribute"))
                || operation is IObjectCreationOperation creation
                    && (HasAttribute(creation.Constructor, ContractNamespace + "MustDisposeAttribute")
                        || HasAttribute(creation.Type, ContractNamespace + "MustDisposeAttribute"));

        private static bool IsDisposalMethod(IMethodSymbol method)
        {
            if (method.IsStatic || method.Parameters.Length != 0)
            {
                return false;
            }
            string? contract = method.Name switch
            {
                "Dispose" => "System.IDisposable",
                "DisposeAsync" => "System.IAsyncDisposable",
                _ => null
            };
            return contract is not null && (method.ContainingType.ToDisplayString() == contract
                || method.ContainingType.AllInterfaces.Any(type => type.ToDisplayString() == contract));
        }

        private void AnalyzeRelease(IOperation operation, IOperation receiver)
        {
            if (IsBorrowed(receiver))
            {
                Report(BorrowedTransfer, operation, ReferencedName(receiver));
            }
            foreach (ISymbol symbol in ReferencedSymbols(receiver))
            {
                if (_owned.Contains(symbol) || _mustDispose.Contains(symbol))
                {
                    MarkGroup(_released, symbol);
                }
            }
        }

        private void Transfer(IOperation value)
        {
            foreach (ISymbol symbol in ReferencedSymbols(value))
            {
                if (_owned.Contains(symbol) || _mustDispose.Contains(symbol))
                {
                    MarkGroup(_transferred, symbol);
                }
            }
        }

        private void LinkAliases(ISymbol target, IOperation source)
        {
            foreach (ISymbol symbol in ReferencedSymbols(source))
            {
                if (symbol.Equals(target, SymbolEqualityComparer.Default))
                {
                    continue;
                }

                HashSet<ISymbol> group = GetAliasGroup(target);
                group.UnionWith(GetAliasGroup(symbol));
                foreach (ISymbol member in group)
                {
                    _aliases[member] = group;
                }
            }
        }

        private HashSet<ISymbol> GetAliasGroup(ISymbol symbol)
        {
            if (!_aliases.TryGetValue(symbol, out HashSet<ISymbol>? group))
            {
                group = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { symbol };
                _aliases[symbol] = group;
            }
            return group;
        }

        private void MarkGroup(HashSet<ISymbol> set, ISymbol symbol)
        {
            foreach (ISymbol member in GetAliasGroup(symbol))
            {
                set.Add(member);
            }
        }

        private static bool IsUsingLocal(ISymbol symbol)
        {
            if (symbol is not ILocalSymbol local)
            {
                return false;
            }
            SyntaxNode? declaration = local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            return declaration?.Parent?.Parent is UsingStatementSyntax
                or LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 };
        }

        private void ReportOnce(ISymbol symbol, DiagnosticDescriptor rule)
        {
            if (!_reported.Add(symbol))
            {
                return;
            }
            Location location = symbol.Locations.FirstOrDefault() ?? Location.None;
            _context.ReportDiagnostic(Diagnostic.Create(rule, location, symbol.Name));
        }

        private void Report(DiagnosticDescriptor rule, IOperation operation, string name)
            => _context.ReportDiagnostic(Diagnostic.Create(rule, operation.Syntax.GetLocation(), name));

        private static void CopyMembership(HashSet<ISymbol> set, ISymbol target, bool tainted)
        {
            if (tainted)
            {
                set.Add(target);
            }
            else
            {
                set.Remove(target);
            }
        }

        private static string ReferencedName(IOperation operation)
            => ReferencedSymbols(operation).FirstOrDefault()?.Name ?? "value";

        private static IEnumerable<ISymbol> ReferencedSymbols(IOperation operation)
        {
            operation = Unwrap(operation);
            if (operation is ILocalReferenceOperation local)
            {
                yield return local.Local;
            }
            else if (operation is IParameterReferenceOperation parameter)
            {
                yield return parameter.Parameter;
            }
            else if (operation is IConversionOperation conversion)
            {
                foreach (ISymbol symbol in ReferencedSymbols(conversion.Operand))
                {
                    yield return symbol;
                }
            }
        }

        private static IOperation Unwrap(IOperation operation)
        {
            while (operation is IConversionOperation conversion)
            {
                operation = conversion.Operand;
            }
            return operation;
        }

        private static IEnumerable<IOperation> Descendants(IOperation root)
        {
            var stack = new Stack<IOperation>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                IOperation current = stack.Pop();
                yield return current;
                foreach (IOperation child in current.ChildOperations.Reverse())
                {
                    stack.Push(child);
                }
            }
        }
    }

    private static bool HasAttribute(IEnumerable<AttributeData> attributes, string metadataName)
        => attributes.Any(attribute => string.Equals(attribute.AttributeClass?.ToDisplayString(), metadataName, StringComparison.Ordinal));

}
