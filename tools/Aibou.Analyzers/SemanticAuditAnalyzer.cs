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

/// <summary>Semantic audit rules for engine contracts and legacy architecture debt.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SemanticAuditAnalyzer : DiagnosticAnalyzer
{
    private const string DiagnosticsNamespace = "Aibou.Core.Diagnostics.";
    private static readonly DiagnosticDescriptor RawShader = Rule("AIBOU006", "Raw C# shader literal", "Raw shader source must be authored through the shader DSL", "Aibou.Shaders", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor BackendDispatch = Rule("AIBOU007", "Backend-name dispatch", "Dispatch through typed shader/device capabilities instead of backend name '{0}'", "Aibou.Architecture", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor MustUse = Rule("AIBOU008", "Ignored mandatory result", "The return value of '{0}' must be observed", "Aibou.Correctness", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor ServiceResolution = Rule("AIBOU009", "Service resolution in a hot path", "Service resolution is not allowed in a method marked [HotPath]", "Aibou.Performance", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor BlockingFrame = Rule("AIBOU010", "Blocking frame operation", "Blocking operation '{0}' is not allowed in a method marked [FrameThreadOnly]", "Aibou.Threading", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor Allocation = Rule("AIBOU011", "Managed allocation in an allocation-free method", "This operation allocates managed memory in a method marked [AllocationFree]", "Aibou.Performance", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor StaticState = Rule("AIBOU012", "Mutable host-scoped static state", "Mutable static field '{0}' is not allowed in portable host code", "Aibou.Architecture", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor WallClock = Rule("AIBOU013", "Nondeterministic source in deterministic code", "Nondeterministic source '{0}' is not allowed in a method marked [Deterministic]", "Aibou.Determinism", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor UnownedAsync = Rule("AIBOU014", "Unowned asynchronous work", "Task-returning operation '{0}' is started without an owner", "Aibou.Threading", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor WorldMutation = Rule("AIBOU015", "Structural mutation outside a commit context", "World mutation '{0}' must be performed from a method marked [WorldMutation]", "Aibou.World", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor DelegateCapture = Rule("AIBOU016", "Hot-path delegate capture", "Delegate capture is not allowed in a method marked [HotPath]", "Aibou.Performance", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor MutableCollection = Rule("AIBOU017", "Mutable public collection", "Public member '{0}' exposes a mutable collection; expose a read-only view", "Aibou.Api", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor PlatformDependency = Rule("AIBOU018", "Platform dependency in portable code", "Portable code references implementation symbol '{0}'", "Aibou.Architecture", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor PlaceholderDocumentation = Rule("AIBOU019", "Placeholder documentation", "Public symbol '{0}' has placeholder documentation", "Aibou.Documentation", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor CollectionGrowth = Rule("AIBOU060", "Potential collection growth in an allocation-free method", "Collection operation '{0}' may grow managed storage in a method marked [AllocationFree]", "Aibou.Performance", DiagnosticSeverity.Info);
    private static readonly DiagnosticDescriptor UnjustifiedSuppression = Rule("AIBOU020", "Unjustified suppression", "Suppression '{0}' requires a meaningful explanation", "Aibou.Maintainability", DiagnosticSeverity.Info);

    private static readonly ImmutableArray<DiagnosticDescriptor> Supported = ImmutableArray.Create(
        RawShader, BackendDispatch, MustUse, ServiceResolution, BlockingFrame, Allocation,
        StaticState, WallClock, UnownedAsync, WorldMutation, DelegateCapture,
        MutableCollection, PlatformDependency, PlaceholderDocumentation, UnjustifiedSuppression, CollectionGrowth);

    private static readonly string[] WorldMutationNames =
        { "Spawn", "Despawn", "Destroy", "Add", "Remove", "Set", "CreateEntity", "DestroyEntity" };

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Supported;

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterOperationAction(AnalyzeLiteral, OperationKind.Literal);
        context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
        context.RegisterOperationAction(AnalyzePropertyReference, OperationKind.PropertyReference);
        context.RegisterOperationAction(AnalyzeObjectCreation, OperationKind.ObjectCreation);
        context.RegisterOperationAction(AnalyzeArrayCreation, OperationKind.ArrayCreation);
        context.RegisterOperationAction(AnalyzeDelegateCreation, OperationKind.DelegateCreation);
        context.RegisterOperationAction(AnalyzeAnonymousFunction, OperationKind.AnonymousFunction);
        context.RegisterOperationAction(AnalyzeConversion, OperationKind.Conversion);
        context.RegisterOperationAction(AnalyzeInterpolatedString, OperationKind.InterpolatedString);
        context.RegisterOperationAction(AnalyzeLock, OperationKind.Lock);
        context.RegisterOperationAction(AnalyzeLoop, OperationKind.Loop);
        context.RegisterSymbolAction(AnalyzeField, SymbolKind.Field);
        context.RegisterSymbolAction(AnalyzeProperty, SymbolKind.Property);
        context.RegisterSymbolAction(AnalyzeNamedType, SymbolKind.NamedType);
        context.RegisterSymbolAction(AnalyzeMethod, SymbolKind.Method);
        context.RegisterSymbolAction(AnalyzeEvent, SymbolKind.Event);
        context.RegisterSymbolAction(AnalyzeSuppression, SymbolKind.NamedType, SymbolKind.Method, SymbolKind.Property, SymbolKind.Field, SymbolKind.Event);
        context.RegisterSyntaxTreeAction(AnalyzePragmaSuppressions);
    }

    private static void AnalyzeLiteral(OperationAnalysisContext context)
    {
        if (IsGenerated(context.Operation.Syntax.SyntaxTree.FilePath) || IsRawShaderExempt(context.Operation.Syntax.SyntaxTree.FilePath))
        {
            return;
        }

        if (context.Operation is ILiteralOperation { ConstantValue: { HasValue: true, Value: string text } }
            && ContainsRawShader(text))
        {
            Report(context, RawShader, context.Operation);
        }
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var operation = (IInvocationOperation)context.Operation;
        IMethodSymbol method = operation.TargetMethod;
        IMethodSymbol? containing = context.ContainingSymbol as IMethodSymbol;

        if (HasAttribute(method, "Aibou.Core.Diagnostics.MustUseReturnValueAttribute")
            && operation.Parent is IExpressionStatementOperation)
        {
            Report(context, MustUse, operation, method.Name);
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "HotPathAttribute")
            && IsServiceResolution(method))
        {
            Report(context, ServiceResolution, operation);
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "FrameThreadOnlyAttribute")
            && IsBlocking(method))
        {
            Report(context, BlockingFrame, operation, method.Name);
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "DeterministicAttribute")
            && IsWallClockMethod(method))
        {
            Report(context, WallClock, operation, method.ToDisplayString());
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "DeterministicAttribute")
            && IsRandomMethod(method))
        {
            Report(context, WallClock, operation, method.ToDisplayString());
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "AllocationFreeAttribute")
            && (IsAllocatingLinq(method)
                || operation.Arguments.Any(IsAllocatingImplicitParamsArgument)))
        {
            Report(context, Allocation, operation);
        }

        if (IsTaskType(method.ReturnType)
            && !(IsTaskRun(method) && containing is not null
                && HasAttribute(containing, DiagnosticsNamespace + "FrameThreadOnlyAttribute"))
            && IsUnownedTaskInvocation(operation))
        {
            Report(context, UnownedAsync, operation, method.Name);
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "AllocationFreeAttribute")
            && IsPotentialCollectionGrowth(method))
        {
            Report(context, CollectionGrowth, operation, method.Name);
        }

        if (containing is not null && !HasAttribute(containing, DiagnosticsNamespace + "WorldMutationAttribute")
            && IsWorldMutation(method))
        {
            Report(context, WorldMutation, operation, method.Name);
        }

        if (IsPlatformSymbol(method) && !IsPlatformAssembly(context.Compilation.Assembly))
        {
            Report(context, PlatformDependency, operation, method.ToDisplayString());
        }
    }

    private static void AnalyzePropertyReference(OperationAnalysisContext context)
    {
        var operation = (IPropertyReferenceOperation)context.Operation;
        IPropertySymbol property = operation.Property;
        IMethodSymbol? containing = context.ContainingSymbol as IMethodSymbol;

        if (IsBackendName(property) && !IsPlatformAssembly(context.Compilation.Assembly) && IsDispatch(operation))
        {
            Report(context, BackendDispatch, operation, property.ContainingType.Name);
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "FrameThreadOnlyAttribute")
            && string.Equals(property.Name, "Result", StringComparison.Ordinal)
            && IsTaskType(property.ContainingType))
        {
            Report(context, BlockingFrame, operation, property.Name);
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "DeterministicAttribute")
            && IsWallClockProperty(property))
        {
            Report(context, WallClock, operation, property.ToDisplayString());
        }

        if (IsPlatformSymbol(property) && !IsPlatformAssembly(context.Compilation.Assembly))
        {
            Report(context, PlatformDependency, operation, property.ToDisplayString());
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "DeterministicAttribute")
            && IsRandomProperty(property)
            && !(operation.Parent is IInvocationOperation invocation && IsRandomMethod(invocation.TargetMethod)))
        {
            Report(context, WallClock, operation, property.ToDisplayString());
        }
    }

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var operation = (IObjectCreationOperation)context.Operation;
        if (operation.Parent is IAttributeOperation)
        {
            return;
        }

        IMethodSymbol? containing = context.ContainingSymbol as IMethodSymbol;
        if (operation.Type?.IsReferenceType == true && containing is not null &&
            HasAttribute(containing, DiagnosticsNamespace + "AllocationFreeAttribute"))
        {
            Report(context, Allocation, operation);
        }

        if (containing is not null && HasAttribute(containing, DiagnosticsNamespace + "DeterministicAttribute")
            && IsRandomType(operation.Type))
        {
            Report(context, WallClock, operation, operation.Type!.ToDisplayString());
        }

        if (operation.Constructor is not null
            && IsPlatformSymbol(operation.Constructor)
            && !IsPlatformAssembly(context.Compilation.Assembly))
        {
            Report(context, PlatformDependency, operation, operation.Constructor.ToDisplayString());
        }
    }

    private static void AnalyzeArrayCreation(OperationAnalysisContext context)
    {
        if (context.Operation.IsImplicit
            && context.Operation.Parent is IArgumentOperation { ArgumentKind: ArgumentKind.ParamArray })
        {
            return;
        }

        if (context.ContainingSymbol is IMethodSymbol method
            && HasAttribute(method, DiagnosticsNamespace + "AllocationFreeAttribute"))
        {
            Report(context, Allocation, context.Operation);
        }
    }

    private static void AnalyzeDelegateCreation(OperationAnalysisContext context)
    {
        var creation = (IDelegateCreationOperation)context.Operation;
        if (creation.Target is IAnonymousFunctionOperation ||
            creation is { IsImplicit: true, Target: IMethodReferenceOperation { Method.IsStatic: true, Instance: null } })
        {
            return;
        }
        if (context.ContainingSymbol is IMethodSymbol method
            && HasAttribute(method, DiagnosticsNamespace + "AllocationFreeAttribute"))
        {
            Report(context, Allocation, context.Operation);
        }
    }

    private static void AnalyzeAnonymousFunction(OperationAnalysisContext context)
    {
        var operation = (IAnonymousFunctionOperation)context.Operation;
        if (context.ContainingSymbol is not IMethodSymbol method || operation.Symbol.IsStatic)
        {
            return;
        }

        bool isHotPath = HasAttribute(method, DiagnosticsNamespace + "HotPathAttribute");
        bool isAllocationFree = HasAttribute(method, DiagnosticsNamespace + "AllocationFreeAttribute");
        if (!isHotPath && !isAllocationFree)
        {
            return;
        }

        bool captures = operation.SemanticModel?.AnalyzeDataFlow(operation.Syntax)?.CapturedInside.Length > 0;
        if (!captures)
        {
            return;
        }

        if (isHotPath)
        {
            Report(context, DelegateCapture, operation);
        }

        if (isAllocationFree)
        {
            Report(context, Allocation, operation);
        }
    }

    private static void AnalyzeConversion(OperationAnalysisContext context)
    {
        var operation = (IConversionOperation)context.Operation;
        if (context.ContainingSymbol is IMethodSymbol method
            && HasAttribute(method, DiagnosticsNamespace + "AllocationFreeAttribute")
            && operation.Operand.Type is { } source && operation.Type is { } target
            && ((CSharpCompilation)context.Compilation).ClassifyConversion(source, target).IsBoxing)
        {
            Report(context, Allocation, operation);
        }
    }

    private static void AnalyzeInterpolatedString(OperationAnalysisContext context)
    {
        if (context.ContainingSymbol is IMethodSymbol method
            && HasAttribute(method, DiagnosticsNamespace + "AllocationFreeAttribute"))
        {
            Report(context, Allocation, context.Operation);
        }
    }

    private static void AnalyzeLock(OperationAnalysisContext context)
    {
        if (context.ContainingSymbol is IMethodSymbol method
            && HasAttribute(method, DiagnosticsNamespace + "FrameThreadOnlyAttribute"))
        {
            Report(context, BlockingFrame, context.Operation, "lock");
        }
    }

    private static void AnalyzeLoop(OperationAnalysisContext context)
    {
        if (context.Operation is IForEachLoopOperation loop
            && context.ContainingSymbol is IMethodSymbol method
            && HasAttribute(method, DiagnosticsNamespace + "DeterministicAttribute")
            && IsUnorderedCollection(loop.Collection.Type))
        {
            Report(context, WallClock, loop, loop.Collection.Type!.ToDisplayString());
        }
    }

    private static void AnalyzeField(SymbolAnalysisContext context)
    {
        var field = (IFieldSymbol)context.Symbol;
        if (field.IsStatic && !field.IsConst && !field.IsReadOnly && IsPortableAssembly(context.Compilation.Assembly)
            && !HasAttribute(field, "Aibou.Shaders.ShaderBindingAttribute")
            && !HasAttribute(field, "Aibou.Shaders.GroupSharedAttribute"))
        {
            Report(context, StaticState, field, field.Name);
        }

        if (IsPublicApi(field) && IsMutableCollection(field.Type))
        {
            Report(context, MutableCollection, field, field.Name);
        }

        if (field.DeclaredAccessibility == Accessibility.Public && HasPlaceholderDocumentation(field))
        {
            Report(context, PlaceholderDocumentation, field, field.Name);
        }
    }

    private static void AnalyzeProperty(SymbolAnalysisContext context)
    {
        var property = (IPropertySymbol)context.Symbol;
        if (IsPublicApi(property) && IsMutableCollection(property.Type))
        {
            Report(context, MutableCollection, property, property.Name);
        }

        if (property.DeclaredAccessibility == Accessibility.Public && HasPlaceholderDocumentation(property))
        {
            Report(context, PlaceholderDocumentation, property, property.Name);
        }
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.DeclaredAccessibility == Accessibility.Public && HasPlaceholderDocumentation(type))
        {
            Report(context, PlaceholderDocumentation, type, type.Name);
        }
    }

    private static void AnalyzeMethod(SymbolAnalysisContext context)
    {
        var method = (IMethodSymbol)context.Symbol;
        if (method.DeclaredAccessibility == Accessibility.Public && HasPlaceholderDocumentation(method))
        {
            Report(context, PlaceholderDocumentation, method, method.Name);
        }
    }

    private static void AnalyzeEvent(SymbolAnalysisContext context)
    {
        var symbol = (IEventSymbol)context.Symbol;
        if (symbol.DeclaredAccessibility == Accessibility.Public && HasPlaceholderDocumentation(symbol))
        {
            Report(context, PlaceholderDocumentation, symbol, symbol.Name);
        }
    }

    private static void AnalyzeSuppression(SymbolAnalysisContext context)
    {
        foreach (AttributeData attribute in context.Symbol.GetAttributes())
        {
            if (!IsAttribute(attribute, "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute"))
            {
                continue;
            }

            KeyValuePair<string, TypedConstant>? justification = attribute.NamedArguments
                .FirstOrDefault(pair => string.Equals(pair.Key, "Justification", StringComparison.Ordinal));
            object? value = justification.HasValue ? justification.Value.Value.Value : null;
            if (value is not string text || !HasMeaningfulExplanation(text))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    UnjustifiedSuppression,
                    attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation() ?? context.Symbol.Locations.FirstOrDefault(),
                    "SuppressMessageAttribute"));
            }
        }
    }

    private static void AnalyzePragmaSuppressions(SyntaxTreeAnalysisContext context)
    {
        if (IsGenerated(context.Tree.FilePath))
        {
            return;
        }

        SyntaxNode root = context.Tree.GetRoot(context.CancellationToken);
        foreach (SyntaxTrivia trivia in root.DescendantTrivia(descendIntoTrivia: true))
        {
            if (trivia.GetStructure() is not PragmaWarningDirectiveTriviaSyntax directive
                || !directive.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
            {
                continue;
            }

            bool hasExplanation = directive.GetTrailingTrivia()
                .Concat(directive.EndOfDirectiveToken.TrailingTrivia)
                .Any(item => IsComment(item) && HasMeaningfulPragmaExplanation(item.ToString()))
                || HasCommentExplanation(directive.ParentTrivia.ToFullString());
            if (!hasExplanation)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    UnjustifiedSuppression,
                    directive.GetLocation(),
                    "#pragma warning disable"));
            }
        }
    }

    private static bool IsComment(SyntaxTrivia trivia)
        => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
            || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
            || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    private static bool HasCommentExplanation(string directiveText)
    {
        int start = directiveText.IndexOf("//", StringComparison.Ordinal);
        if (start < 0)
        {
            start = directiveText.IndexOf("/*", StringComparison.Ordinal);
        }

        return start >= 0 && HasMeaningfulPragmaExplanation(directiveText.Substring(start));
    }

    private static bool HasMeaningfulPragmaExplanation(string text)
    {
        string normalized = text.Trim().TrimStart('/', '*').TrimEnd('*', '/').Trim();
        return normalized.Length >= 16 && HasMeaningfulExplanation(normalized);
    }

    private static bool HasMeaningfulExplanation(string text)
    {
        string normalized = text.Trim().TrimStart('/', '*').TrimEnd('*', '/').Trim();
        if (normalized.Length == 0)
        {
            return false;
        }

        string lower = normalized.ToLowerInvariant();
        return lower != "n/a"
            && lower != "none"
            && !lower.Contains("todo")
            && !lower.Contains("false positive")
            && !lower.Contains("not applicable");
    }

    private static bool HasAttribute(ISymbol symbol, string metadataName)
        => symbol.GetAttributes().Any(attribute => IsAttribute(attribute, metadataName));

    private static bool IsAttribute(AttributeData attribute, string metadataName)
        => string.Equals(attribute.AttributeClass?.ToDisplayString(), metadataName, StringComparison.Ordinal);

    private static bool IsDispatch(IOperation operation)
    {
        while (operation.Parent is IArgumentOperation or IConversionOperation)
        {
            operation = operation.Parent;
        }

        return operation.Parent is IBinaryOperation or ISwitchOperation or ISwitchExpressionOperation or IIsPatternOperation
            or IInvocationOperation { TargetMethod.Name: "Equals" or "Contains" or "StartsWith" or "EndsWith" or "Compare" or "CompareTo" };
    }

    private static bool IsBackendName(IPropertySymbol property)
        => string.Equals(property.Name, "BackendName", StringComparison.Ordinal)
            && string.Equals(property.ContainingType.ToDisplayString(), "Aibou.RHI.IRHIDevice", StringComparison.Ordinal);

    private static bool IsServiceResolution(IMethodSymbol method)
        => (method.Name is "GetService" or "GetRequiredService" or "GetServices")
            && (method.ContainingType.ToDisplayString() is "Aibou.Core.Hosting.IAibouServiceProvider"
                or "Aibou.Core.Hosting.AibouServiceProvider");

    private static bool IsBlocking(IMethodSymbol method)
        => method.ContainingType.ToDisplayString() switch
        {
            _ when method.Name == "GetResult" && method.ContainingType.OriginalDefinition.ToDisplayString() is
                "System.Runtime.CompilerServices.TaskAwaiter" or "System.Runtime.CompilerServices.TaskAwaiter<TResult>"
                or "System.Runtime.CompilerServices.ValueTaskAwaiter" or "System.Runtime.CompilerServices.ValueTaskAwaiter<TResult>" => true,
            "System.Threading.Thread" when method.Name == "Sleep" => true,
            "System.Threading.Tasks.Task" when method.Name is "Wait" or "WaitAll" or "WaitAny" => true,
            "System.Threading.Monitor" when method.Name is "Enter" or "Wait" => true,
            "System.Threading.WaitHandle" when method.Name.StartsWith("Wait", StringComparison.Ordinal) => true,
            _ => false,
        };

    private static bool IsWallClockMethod(IMethodSymbol method)
        => string.Equals(method.ContainingType.ToDisplayString(), "System.Diagnostics.Stopwatch", StringComparison.Ordinal)
            && method.Name == "GetTimestamp";

    private static bool IsRandomMethod(IMethodSymbol method)
        => IsRandomType(method.ContainingType)
            || (method.ContainingType.ToDisplayString() == "System.Guid" && method.Name == "NewGuid");

    private static bool IsRandomType(ITypeSymbol? type)
        => type?.OriginalDefinition.ToDisplayString() == "System.Random";

    private static bool IsRandomProperty(IPropertySymbol property)
        => IsRandomType(property.ContainingType) && property.Name == "Shared";

    private static bool IsAllocatingLinq(IMethodSymbol method)
        => method.ContainingType.ToDisplayString() is "System.Linq.Enumerable" or "System.Linq.Queryable"
            && method.Name is "Append" or "Cast" or "Chunk" or "Concat" or "Distinct" or "Except" or "GroupBy"
                or "Intersect" or "Join" or "OfType" or "OrderBy" or "OrderByDescending" or "Prepend"
                or "Reverse" or "Select" or "SelectMany" or "Where" or "Skip" or "SkipLast" or "SkipWhile"
                or "Take" or "TakeLast" or "TakeWhile" or "ThenBy" or "ThenByDescending" or "ToArray"
                or "ToDictionary" or "ToHashSet" or "ToList" or "ToLookup" or "Union" or "Zip";

    private static bool IsPotentialCollectionGrowth(IMethodSymbol method)
    {
        string typeName = method.ContainingType.OriginalDefinition.ToDisplayString();
        return (typeName.StartsWith("System.Collections.Generic.List<", StringComparison.Ordinal)
                && method.Name is "Add" or "AddRange" or "Insert" or "InsertRange" or "EnsureCapacity")
            || (typeName.StartsWith("System.Collections.Generic.Dictionary<", StringComparison.Ordinal)
                && method.Name is "Add" or "TryAdd" or "EnsureCapacity")
            || (typeName.StartsWith("System.Collections.Generic.HashSet<", StringComparison.Ordinal)
                && method.Name is "Add" or "UnionWith" or "EnsureCapacity")
            || (typeName.StartsWith("System.Collections.Generic.Queue<", StringComparison.Ordinal)
                && method.Name is "Enqueue" or "EnqueueRange" or "EnsureCapacity")
            || (typeName.StartsWith("System.Collections.Generic.Stack<", StringComparison.Ordinal)
                && method.Name is "Push" or "PushRange" or "EnsureCapacity")
            || (typeName == "System.Text.StringBuilder" && method.Name == "Append");
    }

    private static bool IsAllocatingImplicitParamsArgument(IArgumentOperation argument)
        => argument.ArgumentKind == ArgumentKind.ParamArray
            && argument.Value.IsImplicit
            && !IsEmptyImplicitArray(argument.Value);

    private static bool IsEmptyImplicitArray(IOperation operation)
    {
        if (operation is not IArrayCreationOperation array)
        {
            return false;
        }

        if (array.Initializer is { ElementValues.IsEmpty: true })
        {
            return true;
        }

        return array.DimensionSizes.Any(size => size.ConstantValue is { HasValue: true, Value: 0 });
    }

    private static bool IsTaskRun(IMethodSymbol method)
        => method.ContainingType.ToDisplayString() == "System.Threading.Tasks.Task"
            && method.Name == "Run";

    private static bool IsUnownedTaskInvocation(IInvocationOperation operation)
        => operation.Parent is IExpressionStatementOperation
            || operation.Parent is ISimpleAssignmentOperation assignment
                && assignment.Target is IDiscardOperation;

    private static bool IsUnorderedCollection(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol namedType)
        {
            return false;
        }

        string name = namedType.OriginalDefinition.ToDisplayString();
        if (name.StartsWith("System.Collections.Generic.Dictionary<", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.HashSet<", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Concurrent.ConcurrentDictionary<", StringComparison.Ordinal))
        {
            return true;
        }

        string? containingTypeName = namedType.ContainingType?.OriginalDefinition.ToDisplayString();
        return containingTypeName is not null
            && (containingTypeName.StartsWith("System.Collections.Generic.Dictionary<", StringComparison.Ordinal)
                || containingTypeName.StartsWith("System.Collections.Concurrent.ConcurrentDictionary<", StringComparison.Ordinal));
    }

    private static bool IsWallClockProperty(IPropertySymbol property)
        => (property.ContainingType.ToDisplayString() is "System.DateTime" or "System.DateTimeOffset"
            && property.Name is "Now" or "UtcNow")
            || (property.ContainingType.ToDisplayString() == "System.Environment"
                && property.Name is "TickCount" or "TickCount64");

    private static bool IsTaskType(ITypeSymbol type)
        => type.OriginalDefinition.ToDisplayString() is "System.Threading.Tasks.Task"
            or "System.Threading.Tasks.Task<TResult>"
            or "System.Threading.Tasks.ValueTask"
            or "System.Threading.Tasks.ValueTask<TResult>";

    private static bool IsWorldMutation(IMethodSymbol method)
        => (method.ContainingType.ToDisplayString() is "Aibou.World.EntityWorld"
            or "Aibou.World.EntityCommandBuffer")
            && WorldMutationNames.Contains(method.Name, StringComparer.Ordinal);

    private static bool IsPlatformSymbol(ISymbol symbol)
    {
        string ns = symbol.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return ns.StartsWith("Aibou.RHI.D3D12", StringComparison.Ordinal)
            || ns.StartsWith("Aibou.RHI.WebGpu", StringComparison.Ordinal)
            || ns.StartsWith("Aibou.Platform.Windows", StringComparison.Ordinal)
            || ns.StartsWith("Aibou.Platform.Web", StringComparison.Ordinal)
            || ns.StartsWith("Aibou.Audio.XAudio2", StringComparison.Ordinal)
            || ns.StartsWith("Aibou.Audio.Sdl3", StringComparison.Ordinal)
            || ns.StartsWith("Aibou.Audio.WebAudio", StringComparison.Ordinal)
            || ns.StartsWith("TerraFX.", StringComparison.Ordinal)
            || ns.StartsWith("Avalonia.", StringComparison.Ordinal)
            || ns.StartsWith("Jolt.", StringComparison.Ordinal);
    }

    private static bool IsPlatformAssembly(IAssemblySymbol assembly)
        => assembly.Name.EndsWith(".D3D12", StringComparison.OrdinalIgnoreCase)
            || assembly.Name.EndsWith(".WebGpu", StringComparison.OrdinalIgnoreCase)
            || assembly.Name.EndsWith(".Windows", StringComparison.OrdinalIgnoreCase)
            || assembly.Name.Equals("Aibou.Audio.XAudio2", StringComparison.OrdinalIgnoreCase)
            || assembly.Name.Equals("Aibou.Audio.Sdl3", StringComparison.OrdinalIgnoreCase)
            || assembly.Name.Equals("Aibou.Audio.WebAudio", StringComparison.OrdinalIgnoreCase)
            || assembly.Name.EndsWith(".Web", StringComparison.OrdinalIgnoreCase)
            || assembly.Name.StartsWith("Aibou.Plugin.", StringComparison.OrdinalIgnoreCase);

    private static bool IsPortableAssembly(IAssemblySymbol assembly)
        => !IsPlatformAssembly(assembly) && !assembly.Name.Equals("Aibou.Analyzers", StringComparison.OrdinalIgnoreCase);

    private static bool IsPublicApi(ISymbol symbol)
    {
        for (ISymbol? current = symbol; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility != Accessibility.Public)
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsMutableCollection(ITypeSymbol type)
    {
        string name = type.OriginalDefinition?.ToDisplayString() ?? string.Empty;
        return name.StartsWith("System.Collections.Generic.List<", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.Dictionary<", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.HashSet<", StringComparison.Ordinal)
            || name is "System.Collections.IList" or "System.Collections.ICollection" or "System.Collections.IDictionary"
            || name.StartsWith("System.Collections.Generic.IList<", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.ICollection<", StringComparison.Ordinal)
            || name.StartsWith("System.Collections.Generic.IDictionary<", StringComparison.Ordinal);
    }

    private static bool HasPlaceholderDocumentation(ISymbol symbol)
    {
        string? xml = symbol.GetDocumentationCommentXml();
        if (ContainsPlaceholderDocumentation(xml))
        {
            return true;
        }

        foreach (SyntaxReference declaration in symbol.DeclaringSyntaxReferences)
        {
            SyntaxNode node = declaration.GetSyntax();
            if (node is VariableDeclaratorSyntax && node.Parent?.Parent is BaseFieldDeclarationSyntax field)
            {
                node = field;
            }

            foreach (SyntaxTrivia trivia in node.GetLeadingTrivia())
            {
                if (trivia.GetStructure() is DocumentationCommentTriviaSyntax documentation
                    && ContainsPlaceholderDocumentation(documentation.ToFullString()))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsPlaceholderDocumentation(string? documentation)
    {
        if (documentation is null || documentation.Length == 0)
        {
            return false;
        }

        if (ContainsMarker(documentation, "TODO")
            || ContainsMarker(documentation, "TBD")
            || ContainsMarker(documentation, "placeholder")
            || documentation.IndexOf("not documented", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        if (documentation.IndexOf("Performs the ", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        var plainText = new System.Text.StringBuilder(documentation.Length);
        bool inTag = false;
        for (int index = 0; index < documentation.Length; index++)
        {
            char character = documentation[index];
            if (character == '<' && !inTag && documentation.IndexOf('>', index + 1) >= 0)
            {
                inTag = true;
                plainText.Append(' ');
            }
            else if (character == '>' && inTag)
            {
                inTag = false;
            }
            else if (!inTag)
            {
                plainText.Append(character);
            }
        }

        string normalized = plainText.ToString();
        int cannedSummary = normalized.IndexOf("Performs the ", StringComparison.OrdinalIgnoreCase);
        return cannedSummary >= 0
            && normalized.IndexOf(" operation.", cannedSummary, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool ContainsMarker(string xml, string marker)
    {
        for (int start = 0; start < xml.Length;)
        {
            int index = xml.IndexOf(marker, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return false;
            }

            start = index + marker.Length;
            if ((index == 0 || !IsIdentifierPart(xml[index - 1])) &&
                (start == xml.Length || !IsIdentifierPart(xml[start])))
            {
                return true;
            }
        }
        return false;

        static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value == '_';
    }

    private static bool ContainsRawShader(string text)
        => text.IndexOf("SV_Target", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("SV_Position", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("[numthreads", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("@workgroup_size", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("@vertex", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("@fragment", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("@compute", StringComparison.OrdinalIgnoreCase) >= 0;

    private static void Report(OperationAnalysisContext context, DiagnosticDescriptor rule, IOperation operation, params object[] args)
        => context.ReportDiagnostic(Diagnostic.Create(rule, operation.Syntax.GetLocation(), args));

    private static void Report(SymbolAnalysisContext context, DiagnosticDescriptor rule, ISymbol symbol, params object[] args)
        => context.ReportDiagnostic(Diagnostic.Create(rule, symbol.Locations.FirstOrDefault(), args));

    private static DiagnosticDescriptor Rule(string id, string title, string message, string category, DiagnosticSeverity severity)
        => new(id, title, message, category, severity, true);

    private static bool IsGenerated(string? path)
        => !string.IsNullOrEmpty(path)
            && (path!.Replace('\\', '/').IndexOf("/obj/", StringComparison.OrdinalIgnoreCase) >= 0
                || path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase));

    private static bool IsRawShaderExempt(string? path)
        => !string.IsNullOrEmpty(path)
            && (path!.Replace('\\', '/').IndexOf("tools/Aibou.Shaders.Generator/", StringComparison.OrdinalIgnoreCase) >= 0
                || path.Replace('\\', '/').EndsWith("src/graphics/Aibou.RHI/Shaders/Graph/ShaderGraphCompiler.cs", StringComparison.OrdinalIgnoreCase));
}
