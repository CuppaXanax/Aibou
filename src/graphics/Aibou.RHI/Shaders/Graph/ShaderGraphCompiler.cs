using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Aibou.RHI.Materials;

namespace Aibou.RHI.Shaders.Graph;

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
        => CompileCore(graph, emitters, evaluatorSource: null, invokeEvaluator: false);

    internal static ShaderGraphCompilation CompileWithEvaluator(
        ShaderGraph graph,
        IShaderGraphEmitter emitter,
        string evaluatorSource,
        bool embedEvaluatorSource = true,
        bool surfaceLighting = false)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        ArgumentException.ThrowIfNullOrWhiteSpace(evaluatorSource);
        return CompileCore(
            graph,
            [emitter],
            embedEvaluatorSource ? evaluatorSource : null,
            invokeEvaluator: true,
            surfaceLighting: surfaceLighting);
    }

    private static ShaderGraphCompilation CompileCore(
        ShaderGraph graph,
        IShaderGraphEmitter[] emitters,
        string? evaluatorSource,
        bool invokeEvaluator,
        bool surfaceLighting = false)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(emitters);
        if (emitters.Length == 0)
        {
            throw new ArgumentException("At least one backend shader graph emitter is required.", nameof(emitters));
        }

        ImmutableArray<ShaderNodeId> order = TopologicalSort(graph);
        TypeCheck(graph, order);
        string hlsl = string.Empty;
        string wgsl = string.Empty;
        foreach (IShaderGraphEmitter emitter in emitters)
        {
            ArgumentNullException.ThrowIfNull(emitter);
            if (emitter.Language == ShaderTargetLanguage.Hlsl)
            {
                hlsl = Emit(graph, order, emitter, evaluatorSource, invokeEvaluator, surfaceLighting);
            }
            else if (emitter.Language == ShaderTargetLanguage.Wgsl)
            {
                wgsl = Emit(graph, order, emitter, evaluatorSource, invokeEvaluator, surfaceLighting);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(emitters), emitter.Language, "Unsupported shader language.");
            }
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

    private static string Emit(
        ShaderGraph graph,
        ImmutableArray<ShaderNodeId> order,
        IShaderGraphEmitter emitter,
        string? evaluator,
        bool invokeEvaluator,
        bool surfaceLighting)
    {
        var sb = new StringBuilder(4096);
        if (evaluator is not null)
        {
            sb.Append("#define AIBOU_SURFACE_EVALUATOR\n")
              .Append(evaluator)
              .Append("\n#undef AIBOU_SURFACE_EVALUATOR\n");
        }
        emitter.Begin(sb, graph, order.Any(id => graph[id].Kind == ShaderNodeKind.SampleThreePoint));
        EmitStage(graph, order, graph.Output, emitter, sb, lighting: false);
        if (graph.Domain == MaterialDomain.PostProcess)
        {
            emitter.EndPostProcess(sb);
        }
        else
        {
            if (invokeEvaluator)
            {
                GraphEmitterBase.ApplySurfaceEvaluator(sb, emitter.Language);
            }
            emitter.EndSurface(sb);
            if (surfaceLighting)
            {
                GraphEmitterBase.EmitSurfaceLighting(sb, emitter.Language);
            }
        }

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
            if (!live[id.Value])
            {
                continue;
            }

            ShaderNode node = graph[id];
            if (node.Kind == ShaderNodeKind.Constant)
            {
                names[id.Value] = emitter.Literal(node.ValueType, node.InlineConstant);
                continue;
            }
            if (node.Kind == ShaderNodeKind.Parameter && node.ValueType == ShaderValueType.Texture2D)
            {
                continue;
            }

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
            {
                throw new ShaderGraphException(id, $"{node.Kind} is not available in the lighting stage.");
            }

            string name = "v" + temp++.ToString(CultureInfo.InvariantCulture);
            names[id.Value] = name;
            if (node.Kind is ShaderNodeKind.SampleTexture or ShaderNodeKind.SampleThreePoint or ShaderNodeKind.NormalMap)
            {
                ShaderNode texture = graph[node.Inputs[0].Node];
                if (texture.Kind != ShaderNodeKind.Parameter ||
                    !graph.TryGetParameter(texture.ParameterName!, out ShaderGraphParameter? parameter) ||
                    parameter?.TextureSlot is not { } slot)
                {
                    throw new ShaderGraphException(id, "Texture sampling requires a bound texture parameter.");
                }

                emitter.Texture(sb, node, slot, name, names);
            }
            else
            {
                emitter.Value(sb, graph, node, name, names, lighting);
            }
        }
    }

    /// <summary>
    /// Wraps a compiled <see cref="MaterialDomain.PostProcess"/> shader graph with fullscreen vertex/pixel entry points
    /// matching Aibou's bindless and explicit-binding post-processing layouts.
    /// </summary>
    public static (string Hlsl, string Wgsl) BuildPostProcessPassSources(ShaderGraphCompilation compilation)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        var hlsl = new StringBuilder(compilation.Hlsl.Length + 1200).Append(compilation.Hlsl);
        hlsl.Append("""

            Texture2D<float4> BindlessTex2D[] : register(t0, space1);
            SamplerState LinearClamp : register(s1, space0);
            cbuffer CustomPostConstants : register(b0, space0) { float4 MaterialCustom[4]; float4 CustomPostWeight; };
            struct CustomPostVertexOut { float4 Position : SV_Position; float2 UV : TEXCOORD0; };
            CustomPostVertexOut CustomPostVS(uint vertexId : SV_VertexID)
            {
                float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
                CustomPostVertexOut output;
                output.Position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
                output.UV = uv;
                return output;
            }
            float4 CustomPostPS(CustomPostVertexOut input) : SV_Target0
            {
                uint width, height;
                uint SceneTexIndex = asuint(CustomPostWeight.y);
                uint DepthTexIndex = asuint(CustomPostWeight.z);
                BindlessTex2D[SceneTexIndex].GetDimensions(width, height);
                float3 color = BindlessTex2D[SceneTexIndex].SampleLevel(LinearClamp, input.UV, 0.0).xyz;
                float sceneDepth = BindlessTex2D[DepthTexIndex].SampleLevel(LinearClamp, input.UV, 0.0).x;
                float3 processed = EvaluatePostProcess(color, sceneDepth, input.UV, float2(width, height),
                    MaterialCustom[0], MaterialCustom[1], MaterialCustom[2], MaterialCustom[3]);
                return float4(lerp(color, processed, CustomPostWeight.x), 1.0);
            }
            """);

        var wgsl = new StringBuilder(compilation.Wgsl.Length + 1400).Append(compilation.Wgsl);
        wgsl.Append("""

            @group(0) @binding(0) var<uniform> CustomPostConstants : array<vec4<f32>, 5>;
            @group(1) @binding(0) var SceneTexture : texture_2d<f32>;
            @group(1) @binding(1) var LinearClamp : sampler;
            @group(1) @binding(2) var SceneDepthTexture : texture_2d<f32>;
            struct CustomPostVertexOut {
                @builtin(position) Position : vec4<f32>,
                @location(0) UV : vec2<f32>,
            };
            @vertex
            fn CustomPostVS(@builtin(vertex_index) vertexId : u32) -> CustomPostVertexOut {
                let uv = vec2<f32>(f32((vertexId << 1u) & 2u), f32(vertexId & 2u));
                var output : CustomPostVertexOut;
                output.Position = vec4<f32>(uv * vec2<f32>(2.0, -2.0) + vec2<f32>(-1.0, 1.0), 0.0, 1.0);
                output.UV = uv;
                return output;
            }
            @fragment
            fn CustomPostPS(input : CustomPostVertexOut) -> @location(0) vec4<f32> {
                let dimensions = textureDimensions(SceneTexture);
                let color = textureSample(SceneTexture, LinearClamp, input.UV).xyz;
                let sceneDepth = textureSampleLevel(SceneDepthTexture, LinearClamp, input.UV, 0.0).x;
                let processed = EvaluatePostProcess(color, sceneDepth, input.UV,
                    vec2<f32>(f32(dimensions.x), f32(dimensions.y)),
                    CustomPostConstants[0], CustomPostConstants[1], CustomPostConstants[2], CustomPostConstants[3]);
                return vec4<f32>(mix(color, processed, CustomPostConstants[4].x), 1.0);
            }
            """);
        return (hlsl.ToString(), wgsl.ToString());
    }
}
