using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WorldReentryAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new(
        "AIBOU088", "Re-enter the world lane after external awaits",
        "Await a FrameScheduler boundary before world mutation '{0}'",
        "Aibou.World", DiagnosticSeverity.Info, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName("Aibou.World.EntityWorld") is not null)
            {
                start.RegisterOperationAction(Analyze, OperationKind.MethodBodyOperation);
            }
        });
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        var body = (IMethodBodyOperation)context.Operation;
        if (!body.Descendants().Any(op => op is IAwaitOperation) ||
            !body.Descendants().OfType<IInvocationOperation>().Any(i => IsMutation(i.TargetMethod)))
        {
            return;
        }
        var reported = new HashSet<SyntaxNode>();
        Inspect(ControlFlowGraph.Create(body, context.CancellationToken));

        void Inspect(ControlFlowGraph graph)
        {
            foreach (var local in graph.LocalFunctions)
            {
                Inspect(graph.GetLocalFunctionControlFlowGraph(local, context.CancellationToken));
            }
            var offLane = new bool[graph.Blocks.Length];
            var visited = new HashSet<int>();
            var pending = new Queue<BasicBlock>();
            pending.Enqueue(graph.Blocks[0]);
            while (pending.Count != 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var block = pending.Dequeue();
                bool unsafePath = offLane[block.Ordinal];
                bool first = visited.Add(block.Ordinal);
                foreach (var op in block.Operations)
                {
                    Walk(op);
                }
                if (block.BranchValue is { } branch)
                {
                    Walk(branch);
                }
                Propagate(block.FallThroughSuccessor?.Destination);
                Propagate(block.ConditionalSuccessor?.Destination);

                void Propagate(BasicBlock? destination)
                {
                    if (destination is not null && (first || (unsafePath && !offLane[destination.Ordinal])))
                    {
                        offLane[destination.Ordinal] |= unsafePath;
                        pending.Enqueue(destination);
                    }
                }

                void Walk(IOperation op)
                {
                    if (op is IFlowAnonymousFunctionOperation lambda && first)
                    {
                        Inspect(graph.GetAnonymousFunctionControlFlowGraph(lambda, context.CancellationToken));
                    }
                    foreach (var child in op.ChildOperations)
                    {
                        Walk(child);
                    }
                    if (op is IAwaitOperation wait)
                    {
                        var awaited = wait.Operation;
                        if (awaited is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } receiver })
                        {
                            awaited = receiver;
                        }
                        unsafePath = awaited is not IInvocationOperation call ||
                            call.TargetMethod.ContainingType.ToDisplayString() != "Aibou.Core.Time.FrameScheduler" ||
                            call.TargetMethod.Name is not ("NextAsync" or "NextFixedUpdateAsync" or "EndOfFrameAsync" or
                                "DelayGameAsync" or "DelayRealAsync" or "JoinAtFixedStepAsync");
                    }
                    else if (unsafePath && op is IInvocationOperation mutation &&
                        IsMutation(mutation.TargetMethod) && reported.Add(op.Syntax))
                    {
                        context.ReportDiagnostic(Diagnostic.Create(Rule, op.Syntax.GetLocation(), mutation.TargetMethod.Name));
                    }
                }
            }
        }
    }

    private static bool IsMutation(IMethodSymbol method) =>
        method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Aibou.Core.Diagnostics.WorldMutationAttribute") ||
        (method.ContainingType.ContainingNamespace.ToDisplayString() == "Aibou.World" &&
         method.ContainingType.Name is "EntityWorld" or "Entity" or "ComponentTable" or "EntityRegistry" &&
         method.Name is "Spawn" or "SpawnActor" or "Despawn" or "Set" or "Remove" or "GetRef" or
             "Reset" or "SetParent" or "Allocate" or "Free" or "FreeAll" or "CommitCommands");
}
