using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsyncConcurrencyAnalyzer : DiagnosticAnalyzer
{
    private const string FrameThreadOnlyAttribute = "Aibou.Core.Diagnostics.FrameThreadOnlyAttribute";
    private const string HotPathAttribute = "Aibou.Core.Diagnostics.HotPathAttribute";

    private static readonly DiagnosticDescriptor AsyncVoid = Rule(
        "AIBOU031", "Async void outside an event handler",
        "Return Task instead of async void unless this method is subscribed to a void event");
    private static readonly DiagnosticDescriptor LockThis = Rule(
        "AIBOU032", "Locking this",
        "Lock a private readonly gate instead of '{0}'");
    private static readonly DiagnosticDescriptor LockType = Rule(
        "AIBOU033", "Locking a type object",
        "Lock a private readonly gate instead of a Type object");
    private static readonly DiagnosticDescriptor LockTarget = Rule(
        "AIBOU034", "Unstable lock target",
        "Lock target '{0}' is externally mutable or not a stable private readonly gate");
    private static readonly DiagnosticDescriptor CallbackUnderLock = Rule(
        "AIBOU035", "Delegate callback under a lock",
        "Invoke callbacks after releasing the lock");
    private static readonly DiagnosticDescriptor UnboundedChannel = Rule(
        "AIBOU036", "Unbounded channel",
        "Use a bounded channel with an explicit capacity and backpressure policy");
    private static readonly DiagnosticDescriptor TaskRunOnFrame = Rule(
        "AIBOU037", "Task.Run from a frame-thread method",
        "Do not dispatch work with Task.Run from a [FrameThreadOnly] method");
    private static readonly DiagnosticDescriptor SleepOnHotPath = Rule(
        "AIBOU038", "Thread.Sleep on a hot path",
        "Do not block a [HotPath] method with Thread.Sleep");
    private static readonly DiagnosticDescriptor TaskRunOnHotPath = Rule(
        "AIBOU039", "Task.Run from a hot path",
        "Keep [HotPath] methods non-blocking; schedule owned work outside the frame path");

    private static readonly ImmutableArray<DiagnosticDescriptor> Supported = ImmutableArray.Create(
        AsyncVoid, LockThis, LockType, LockTarget, CallbackUnderLock, UnboundedChannel,
        TaskRunOnFrame, SleepOnHotPath, TaskRunOnHotPath);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => Supported;

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(startContext =>
        {
            var asyncVoidMethods = new ConcurrentDictionary<IMethodSymbol, Location>(SymbolEqualityComparer.Default);
            var eventHandlers = new ConcurrentDictionary<IMethodSymbol, byte>(SymbolEqualityComparer.Default);

            startContext.RegisterSyntaxNodeAction(nodeContext =>
            {
                if (nodeContext.SemanticModel.GetDeclaredSymbol(nodeContext.Node) is IMethodSymbol method
                    && method.IsAsync && method.ReturnsVoid)
                    asyncVoidMethods.TryAdd(method, nodeContext.Node.GetLocation());
            }, SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement);

            startContext.RegisterOperationAction(operationContext =>
            {
                var assignment = (IEventAssignmentOperation)operationContext.Operation;
                if (!IsVoidEventSubscription(assignment))
                    return;

                CollectEventHandlers(assignment.HandlerValue, eventHandlers);
            }, OperationKind.EventAssignment);

            startContext.RegisterOperationAction(operationContext =>
            {
                var function = (IAnonymousFunctionOperation)operationContext.Operation;
                if (function.Symbol.IsAsync && function.Symbol.ReturnsVoid
                    && !IsEventHandlerLambda(function))
                    Report(operationContext, AsyncVoid, function);
            }, OperationKind.AnonymousFunction);

            startContext.RegisterOperationAction(AnalyzeLock, OperationKind.Lock);
            startContext.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
            startContext.RegisterCompilationEndAction(endContext =>
            {
                foreach (var method in asyncVoidMethods)
                {
                    if (!eventHandlers.ContainsKey(method.Key))
                        endContext.ReportDiagnostic(Diagnostic.Create(
                            AsyncVoid, method.Value));
                }
            });
        });
    }

    private static void AnalyzeLock(OperationAnalysisContext context)
    {
        var operation = (ILockOperation)context.Operation;
        IOperation target = StripConversions(operation.LockedValue);

        if (target is IInstanceReferenceOperation instance
            && instance.ReferenceKind is InstanceReferenceKind.ContainingTypeInstance
                or InstanceReferenceKind.ImplicitReceiver)
        {
            Report(context, LockThis, target, target.Syntax.ToString());
            return;
        }

        if (target is ITypeOfOperation
            || target.Type?.ToDisplayString() == "System.Type")
        {
            Report(context, LockType, target);
            return;
        }

        if (target.Type?.SpecialType == SpecialType.System_String)
        {
            Report(context, LockTarget, target, target.Syntax.ToString());
            return;
        }

        if (target is IFieldReferenceOperation fieldReference)
        {
            IFieldSymbol field = fieldReference.Field;
            if (field.DeclaredAccessibility == Accessibility.Private && field.IsReadOnly)
                return;
            Report(context, LockTarget, target, target.Syntax.ToString());
            return;
        }

        if (target is IPropertyReferenceOperation propertyReference)
        {
            if (propertyReference.Property.DeclaredAccessibility != Accessibility.Public
                && IsStableAutoProperty(propertyReference.Property))
                return;
            Report(context, LockTarget, target, target.Syntax.ToString());
            return;
        }

        if (target is IParameterReferenceOperation or IInvocationOperation or IObjectCreationOperation)
            Report(context, LockTarget, target, target.Syntax.ToString());
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        IMethodSymbol method = invocation.TargetMethod;
        IMethodSymbol? containingMethod = context.ContainingSymbol as IMethodSymbol;

        if (method.MethodKind == MethodKind.DelegateInvoke && IsInsideLock(invocation)
            && !IsKnownSerializedCallbackContext(context.ContainingSymbol as IMethodSymbol))
            Report(context, CallbackUnderLock, invocation);

        if (method.Name == "CreateUnbounded"
            && method.ContainingType.ToDisplayString() == "System.Threading.Channels.Channel")
            Report(context, UnboundedChannel, invocation);

        if (containingMethod is null)
            return;

        bool frameThreadOnly = HasAttribute(containingMethod, FrameThreadOnlyAttribute);
        bool hotPath = HasAttribute(containingMethod, HotPathAttribute);
        bool isTaskRun = method.Name == "Run"
            && method.ContainingType.ToDisplayString() == "System.Threading.Tasks.Task";
        bool isThreadSleep = method.Name == "Sleep"
            && method.ContainingType.ToDisplayString() == "System.Threading.Thread";

        if (isTaskRun && frameThreadOnly && invocation.Parent is not IExpressionStatementOperation)
            Report(context, TaskRunOnFrame, invocation);
        else if (isTaskRun && hotPath && !frameThreadOnly
            && invocation.Parent is not IExpressionStatementOperation)
            Report(context, TaskRunOnHotPath, invocation);

        if (isThreadSleep && hotPath && !frameThreadOnly)
            Report(context, SleepOnHotPath, invocation);
    }

    private static bool IsInsideLock(IOperation operation)
    {
        for (IOperation? parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
                return false;
            if (parent is ILockOperation)
                return true;
        }
        return false;
    }

    private static bool IsKnownSerializedCallbackContext(IMethodSymbol? method)
        => method is not null
            && (method.ContainingType.ToDisplayString() == "Aibou.Core.Hosting.AibouServiceProvider"
                && method.Name == "Resolve"
                || method.ContainingType.ToDisplayString() == "Aibou.Core.Jobs.JobScheduler"
                && method.Name == "DispatchParallelFor");

    private static bool IsEventHandlerLambda(IAnonymousFunctionOperation function)
    {
        for (IOperation? parent = function.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IEventAssignmentOperation assignment)
                return IsVoidEventSubscription(assignment);
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
                return false;
        }
        return false;
    }

    private static bool IsVoidEventSubscription(IEventAssignmentOperation assignment)
        => assignment.Adds
            && assignment.EventReference is IEventReferenceOperation eventReference
            && eventReference.Event.Type is INamedTypeSymbol eventType
            && eventType.DelegateInvokeMethod?.ReturnsVoid == true;

    private static void CollectEventHandlers(
        IOperation operation,
        ConcurrentDictionary<IMethodSymbol, byte> eventHandlers)
    {
        if (operation is IAnonymousFunctionOperation or ILocalFunctionOperation)
            return;

        if (operation is IMethodReferenceOperation methodReference)
            eventHandlers.TryAdd(methodReference.Method, 0);

        foreach (IOperation child in operation.ChildOperations)
            CollectEventHandlers(child, eventHandlers);
    }

    private static IOperation StripConversions(IOperation operation)
    {
        while (operation is IConversionOperation conversion)
            operation = conversion.Operand;
        return operation;
    }

    private static bool IsStableAutoProperty(IPropertySymbol property)
    {
        foreach (SyntaxReference reference in property.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is PropertyDeclarationSyntax
                {
                    Initializer: not null,
                    AccessorList.Accessors.Count: 1
                } declaration
                && declaration.AccessorList!.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration)
                && declaration.AccessorList.Accessors[0].Body is null
                && declaration.AccessorList.Accessors[0].ExpressionBody is null)
                return true;
        }
        return false;
    }

    private static bool HasAttribute(ISymbol symbol, string metadataName)
    {
        foreach (AttributeData attribute in symbol.GetAttributes())
        {
            if (string.Equals(attribute.AttributeClass?.ToDisplayString(), metadataName, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static void Report(OperationAnalysisContext context, DiagnosticDescriptor rule, IOperation operation, params object[] args)
        => context.ReportDiagnostic(Diagnostic.Create(rule, operation.Syntax.GetLocation(), args));

    private static DiagnosticDescriptor Rule(string id, string title, string message)
        => new(id, title, message, "Aibou.Threading", DiagnosticSeverity.Warning, isEnabledByDefault: true);
}
