using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Aibou.Rhi.Materials;

namespace Aibou.Rhi.Shaders.Graph;

/// <summary>
/// Compiles a <see cref="ShaderGraph"/> with the requested backend graph emitters.
/// </summary>
/// <remarks>
/// <para>
/// Compilation proceeds in three stages. A depth-first post-order walk from the
/// <see cref="ShaderNodeKind.OutputSurface"/> root produces a topological order that contains only the nodes that contribute
/// to the output (dead-code elimination). Every live node is then type-checked against its operands. Finally, each value is
/// emitted once as a single-assignment temporary (<c>v0</c>, <c>v1</c>, ...) in each requested language.
/// </para>
/// <para>
/// The generated code includes <c>Aibou/Surface</c> and <c>Aibou/ShaderGraph</c> and defines the surface entry point consumed by
/// the built-in passes. Samples from the <see cref="MaterialTextureSlot.Normal"/>, <see cref="MaterialTextureSlot.MetalRough"/>
/// and <see cref="MaterialTextureSlot.Emissive"/> slots are compiled only when the corresponding
/// feature permutation is active and otherwise evaluate to white (an unperturbed normal for
/// <see cref="ShaderNodeKind.NormalMap"/>).
/// </para>
/// </remarks>
public static class ShaderGraphCompiler
{
    /// <summary>
    /// Compiles a graph with the explicitly selected backend emitters.
    /// </summary>
    /// <param name="graph">The graph to compile.</param>
    /// <param name="emitters">The backend emitters to use.</param>
    /// <returns>The compilation result.</returns>
    /// <exception cref="ShaderGraphException">The graph fails type checking.</exception>
    public static ShaderGraphCompilation Compile(ShaderGraph graph, params IShaderGraphEmitter[] emitters)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(emitters);
        if (emitters.Length == 0)
            throw new ArgumentException("At least one backend shader graph emitter is required.", nameof(emitters));
        ImmutableArray<ShaderNodeId> order = TopologicalSort(graph);
        TypeCheck(graph, order);
        string hlsl = string.Empty;
        string wgsl = string.Empty;
        foreach (IShaderGraphEmitter emitter in emitters)
        {
            ArgumentNullException.ThrowIfNull(emitter);
            if (emitter.Language == ShaderTargetLanguage.Hlsl)
                hlsl = Emit(graph, order, emitter);
            else if (emitter.Language == ShaderTargetLanguage.Wgsl)
                wgsl = Emit(graph, order, emitter);
            else
                throw new ArgumentOutOfRangeException(nameof(emitters), emitter.Language, "Unsupported shader language.");
        }
        return new ShaderGraphCompilation(graph, order, hlsl, wgsl);
    }

    private static ImmutableArray<ShaderNodeId> TopologicalSort(ShaderGraph graph)
    {
        ImmutableArray<ShaderNode> nodes = graph.Nodes;
        bool[] visited = new bool[nodes.Length];
        var order = ImmutableArray.CreateBuilder<ShaderNodeId>();
        var stack = new Stack<(int Node, int NextInput)>();
        foreach (ShaderNodeId root in graph.HasCustomLighting ? new[] { graph.Output, graph.LightingOutput } : new[] { graph.Output })
        {
            stack.Push((root.Value, 0));
            visited[root.Value] = true;
            while (stack.Count > 0)
            {
                (int current, int next) = stack.Pop();
                ImmutableArray<ShaderPort> inputs = nodes[current].Inputs;
                if (next < inputs.Length)
                {
                    stack.Push((current, next + 1));
                    ShaderPort port = inputs[next];
                    if (port.IsConnected && !visited[port.Node.Value])
                    {
                        visited[port.Node.Value] = true;
                        stack.Push((port.Node.Value, 0));
                    }
                }
                else
                {
                    order.Add(new ShaderNodeId(current));
                }
            }
        }
        return order.ToImmutable();
    }

    private static void TypeCheck(ShaderGraph graph, ImmutableArray<ShaderNodeId> order)
    {
        Span<ShaderValueType> inputTypes = stackalloc ShaderValueType[ShaderGraph.SurfaceFieldCount];
        foreach (ShaderNodeId id in order)
        {
            ShaderNode node = graph[id];
            if (node.Inputs.Length > inputTypes.Length)
            {
                throw new ShaderGraphException(id, $"{node.Kind} has {node.Inputs.Length} inputs; at most {inputTypes.Length} are supported.");
            }
            Span<ShaderValueType> types = inputTypes[..node.Inputs.Length];
            for (int i = 0; i < types.Length; i++)
            {
                ShaderPort port = node.Inputs[i];
                types[i] = port.IsConnected ? graph[port.Node].ValueType : ShaderValueType.Void;
            }
            ShaderValueType inferred = ShaderNodeTypeRules.Infer(node, types, out string? error);
            if (error is not null)
            {
                throw new ShaderGraphException(id, error);
            }
            if (inferred != node.ValueType)
            {
                throw new ShaderGraphException(id, $"{node.Kind} produces {inferred} but the node is declared as {node.ValueType}.");
            }
        }
    }

    private static string Emit(ShaderGraph graph, ImmutableArray<ShaderNodeId> order, IShaderGraphEmitter emitter)
    {
        var sb = new StringBuilder(4096);
        emitter.Begin(sb, graph, order.Any(id => graph[id].Kind == ShaderNodeKind.SampleThreePoint));
        EmitStage(graph, order, graph.Output, emitter, sb, lighting: false);
        if (graph.Domain == MaterialDomain.PostProcess)
            emitter.EndPostProcess(sb);
        else
            emitter.EndSurface(sb);
        if (graph.HasCustomLighting)
        {
            emitter.BeginLighting(sb);
            EmitStage(graph, order, graph.LightingOutput, emitter, sb, lighting: true);
            emitter.EndLighting(sb);
        }
        return sb.ToString();
    }

    private static void EmitStage(ShaderGraph graph, ImmutableArray<ShaderNodeId> order, ShaderNodeId root,
        IShaderGraphEmitter emitter, StringBuilder sb, bool lighting)
    {
        bool[] live = ShaderGraph.ComputeReachable(graph.Nodes, root);
        string?[] names = new string?[graph.Nodes.Length];
        int temp = 0;
        foreach (ShaderNodeId id in order)
        {
            if (!live[id.Value]) continue;
            ShaderNode node = graph[id];
            if (node.Kind == ShaderNodeKind.Constant)
            {
                names[id.Value] = emitter.Literal(node.ValueType, node.InlineConstant);
                continue;
            }
            if (node.Kind == ShaderNodeKind.Parameter && node.ValueType == ShaderValueType.Texture2D)
                continue;
            if (node.Kind == ShaderNodeKind.OutputSurface)
            {
                emitter.Surface(sb, graph, node, names);
                continue;
            }
            if (node.Kind == ShaderNodeKind.OutputColor)
            {
                emitter.OutputColor(sb, node, names);
                continue;
            }
            if (node.Kind == ShaderNodeKind.OutputLighting)
            {
                emitter.Lighting(sb, node, names);
                continue;
            }
            if (lighting && node.Kind == ShaderNodeKind.NormalMap)
                throw new ShaderGraphException(id, $"{node.Kind} is not available in the lighting stage.");
            string name = "v" + temp++.ToString(CultureInfo.InvariantCulture);
            names[id.Value] = name;
            if (node.Kind is ShaderNodeKind.SampleTexture or ShaderNodeKind.SampleThreePoint or ShaderNodeKind.NormalMap)
            {
                ShaderNode texture = graph[node.Inputs[0].Node];
                if (texture.Kind != ShaderNodeKind.Parameter ||
                    !graph.TryGetParameter(texture.ParameterName!, out ShaderGraphParameter? parameter) ||
                    parameter?.TextureSlot is not { } slot)
                    throw new ShaderGraphException(id, "Texture sampling requires a bound texture parameter.");
                emitter.Texture(sb, node, slot, name, names);
            }
            else emitter.Value(sb, graph, node, name, names, lighting);
        }
    }
}
