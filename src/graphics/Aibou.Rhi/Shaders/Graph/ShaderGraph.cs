using System.Collections.Immutable;
using System.Numerics;
using Aibou.Rhi.Materials;

namespace Aibou.Rhi.Shaders.Graph;

/// <summary>
/// Represents an immutable, validated directed acyclic graph of <see cref="ShaderNode"/> operations that defines a material surface.
/// </summary>
/// <remarks>
/// <para>
/// A graph is the single source for both the HLSL and the WGSL surface functions emitted by <see cref="ShaderGraphCompiler"/>.
/// Graphs are usually created with <see cref="ShaderGraphBuilder"/>; <see cref="Create(string, ReadOnlySpan{ShaderNode})"/> accepts
/// hand-assembled node lists.
/// </para>
/// <para>
/// Construction validates the structure (identifiers, port ranges, a single <see cref="ShaderNodeKind.OutputSurface"/> root and the
/// absence of cycles), resolves the parameter table for the nodes reachable from the root, and computes a deterministic 64-bit
/// content hash.
/// </para>
/// </remarks>
public sealed class ShaderGraph
{
    /// <summary>
    /// The number of inputs of the <see cref="ShaderNodeKind.OutputSurface"/> node.
    /// </summary>
    public const int SurfaceFieldCount = 9;

    /// <summary>
    /// The number of custom scalars available to numeric parameters.
    /// </summary>
    public const int MaxCustomScalars = 16;

    private readonly Dictionary<string, ShaderGraphParameter> _parametersByName;

    private ShaderGraph(
        string name,
        MaterialDomain domain,
        ImmutableArray<ShaderNode> nodes,
        ShaderNodeId output,
        ShaderNodeId lightingOutput,
        ImmutableArray<ShaderGraphParameter> parameters,
        Dictionary<string, ShaderGraphParameter> parametersByName,
        ulong contentHash)
    {
        Name = name;
        Domain = domain;
        Nodes = nodes;
        Output = output;
        LightingOutput = lightingOutput;
        Parameters = parameters;
        _parametersByName = parametersByName;
        ContentHash = contentHash;
    }

    /// <summary>
    /// Gets the graph name. Registered graphs use the name as the shader template name.
    /// </summary>
    public string Name { get; }

    /// <summary>Gets the rendering context for this graph.</summary>
    public MaterialDomain Domain { get; }

    /// <summary>
    /// Gets the nodes. The node at index <c>i</c> has the identifier <c>i</c>.
    /// </summary>
    public ImmutableArray<ShaderNode> Nodes { get; }

    /// <summary>
    /// Gets the identifier of the <see cref="ShaderNodeKind.OutputSurface"/> root.
    /// </summary>
    public ShaderNodeId Output { get; }

    /// <summary>Gets the optional custom lighting root, or <see cref="ShaderNodeId.None"/>.</summary>
    public ShaderNodeId LightingOutput { get; }

    /// <summary>Gets whether this graph declares a custom lighting stage.</summary>
    public bool HasCustomLighting => LightingOutput.IsValid;

    /// <summary>
    /// Gets the parameters referenced by nodes reachable from <see cref="Output"/>, in node order.
    /// </summary>
    public ImmutableArray<ShaderGraphParameter> Parameters { get; }

    /// <summary>
    /// Gets the deterministic 64-bit FNV-1a hash of the node list. Identical graphs produce identical hashes across processes.
    /// </summary>
    public ulong ContentHash { get; }

    /// <summary>
    /// Gets the node with the specified identifier.
    /// </summary>
    /// <param name="id">The node identifier.</param>
    /// <returns>The node.</returns>
    public ShaderNode this[ShaderNodeId id] => Nodes[id.Value];

    /// <summary>
    /// Looks up a parameter by name (case-insensitive).
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="parameter">Receives the parameter when found.</param>
    /// <returns><see langword="true"/> when the parameter exists; otherwise <see langword="false"/>.</returns>
    public bool TryGetParameter(string name, out ShaderGraphParameter? parameter)
    {
        if (string.IsNullOrEmpty(name))
        {
            parameter = null;
            return false;
        }
        return _parametersByName.TryGetValue(name, out parameter);
    }

    /// <summary>
    /// Validates a node list and creates a <see cref="ShaderGraph"/>.
    /// </summary>
    /// <param name="name">The graph name.</param>
    /// <param name="nodes">The nodes; the node at index <c>i</c> must have the identifier <c>i</c>.</param>
    /// <returns>The validated graph.</returns>
    /// <exception cref="ShaderGraphException">The node list is not a valid shader graph.</exception>
    public static ShaderGraph Create(string name, ReadOnlySpan<ShaderNode> nodes)
        => Create(name, nodes, MaterialDomain.Surface);

    /// <summary>Validates a node list and creates a graph in the specified material domain.</summary>
    public static ShaderGraph Create(string name, ReadOnlySpan<ShaderNode> nodes, MaterialDomain domain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((int)domain, (int)MaterialDomain.Particle);

        ImmutableArray<ShaderNode> nodeArray = ImmutableArray.Create(nodes);
        ShaderNodeId output = ValidateStructure(nodeArray, domain);
        ShaderNodeId lightingOutput = ShaderNodeId.None;
        foreach (ShaderNode node in nodeArray)
        {
            if (node.Kind == ShaderNodeKind.OutputLighting)
            {
                lightingOutput = node.Id;
            }
        }
        bool[] live = ComputeReachable(nodeArray, output);
        if (lightingOutput.IsValid)
        {
            bool[] lightingLive = ComputeReachable(nodeArray, lightingOutput);
            for (int i = 0; i < live.Length; i++)
            {
                live[i] |= lightingLive[i];
            }
        }
        bool[] surfaceLive = ComputeReachable(nodeArray, output);
        for (int i = 0; i < surfaceLive.Length; i++)
        {
            if (surfaceLive[i] && nodeArray[i].Kind == ShaderNodeKind.LightingInput)
            {
                throw new ShaderGraphException(nodeArray[i].Id, "lighting inputs cannot be used in the surface stage.");
            }
        }
        var parametersByName = new Dictionary<string, ShaderGraphParameter>(StringComparer.OrdinalIgnoreCase);
        ImmutableArray<ShaderGraphParameter> parameters = BuildParameterTable(nodeArray, live, parametersByName);
        ulong hash = ComputeContentHash(nodeArray);
        // Keep existing surface/post assets stable; identical surface nodes can now target distinct draw contracts.
        if (domain is MaterialDomain.Decal or MaterialDomain.Volume or MaterialDomain.Canvas or MaterialDomain.Particle)
        {
            hash = Mix(hash, (uint)domain);
        }
        return new ShaderGraph(name, domain, nodeArray, output, lightingOutput, parameters, parametersByName, hash);
    }

    private static ShaderNodeId ValidateStructure(ImmutableArray<ShaderNode> nodes, MaterialDomain domain)
    {
        ShaderNodeId output = ShaderNodeId.None;
        ShaderNodeId colorOutput = ShaderNodeId.None;
        ShaderNodeId lightingOutput = ShaderNodeId.None;
        for (int i = 0; i < nodes.Length; i++)
        {
            ShaderNode node = nodes[i];
            if (node.Kind is ShaderNodeKind.SceneColor or ShaderNodeKind.SceneDepth or
                ShaderNodeKind.ScreenResolution or ShaderNodeKind.Saturation or ShaderNodeKind.Contrast)
            {
                if (domain != MaterialDomain.PostProcess)
                {
                    throw new ShaderGraphException(node.Id, $"{node.Kind} requires the PostProcess domain.");
                }
            }
            if (node.Id.Value != i)
            {
                throw new ShaderGraphException(node.Id, $"node identifier must equal its index {i}.");
            }

            if (node.Kind == ShaderNodeKind.OutputSurface)
            {
                if (domain == MaterialDomain.PostProcess)
                {
                    throw new ShaderGraphException(node.Id, "PostProcess graphs must use OutputColor.");
                }

                if (output.IsValid)
                {
                    throw new ShaderGraphException(node.Id, $"a graph must contain exactly one OutputSurface node; {output} is already the root.");
                }
                if (node.Inputs.Length != SurfaceFieldCount)
                {
                    throw new ShaderGraphException(node.Id, $"OutputSurface requires {SurfaceFieldCount} inputs, found {node.Inputs.Length}.");
                }
                output = node.Id;
            }
            else if (node.Kind == ShaderNodeKind.OutputColor)
            {
                if (domain != MaterialDomain.PostProcess)
                {
                    throw new ShaderGraphException(node.Id, "OutputColor is valid only for the PostProcess domain.");
                }

                if (colorOutput.IsValid)
                {
                    throw new ShaderGraphException(node.Id, "a graph must contain exactly one OutputColor node.");
                }

                if (node.Inputs.Length != 1 || node.ValueType != ShaderValueType.Void)
                {
                    throw new ShaderGraphException(node.Id, "OutputColor requires one input.");
                }

                colorOutput = node.Id;
            }
            else if (node.Kind == ShaderNodeKind.OutputLighting)
            {
                if (lightingOutput.IsValid)
                {
                    throw new ShaderGraphException(node.Id, "a graph can contain only one OutputLighting node.");
                }

                if (node.Inputs.Length != 2)
                {
                    throw new ShaderGraphException(node.Id, "OutputLighting requires two inputs.");
                }

                lightingOutput = node.Id;
            }

            if (node.Kind == ShaderNodeKind.Parameter && string.IsNullOrWhiteSpace(node.ParameterName))
            {
                throw new ShaderGraphException(node.Id, "parameter nodes require a name.");
            }

            for (int p = 0; p < node.Inputs.Length; p++)
            {
                ShaderPort port = node.Inputs[p];
                if (!port.IsConnected)
                {
                    if (node.Kind is not (ShaderNodeKind.OutputSurface or ShaderNodeKind.OutputColor))
                    {
                        throw new ShaderGraphException(node.Id, $"input {p} is unconnected; only OutputSurface inputs are optional.");
                    }
                    continue;
                }
                if ((uint)port.Node.Value >= (uint)nodes.Length)
                {
                    throw new ShaderGraphException(node.Id, $"input {p} references missing node {port.Node}.");
                }
                if (port.OutputSlot != 0)
                {
                    throw new ShaderGraphException(node.Id, $"input {p} references output slot {port.OutputSlot}; nodes expose only slot 0.");
                }
                if (nodes[port.Node.Value].Kind is ShaderNodeKind.OutputSurface or ShaderNodeKind.OutputColor or ShaderNodeKind.OutputLighting)
                {
                    throw new ShaderGraphException(node.Id, $"input {p} references the OutputSurface node, which produces no value.");
                }
            }
        }

        if (domain == MaterialDomain.PostProcess)
        {
            if (!colorOutput.IsValid)
            {
                throw new ShaderGraphException("A PostProcess shader graph must contain an OutputColor node.");
            }

            output = colorOutput;
        }
        else if (!output.IsValid)
        {
            throw new ShaderGraphException("A shader graph must contain an OutputSurface node.");
        }

        DetectCycles(nodes);
        return output;
    }

    private static void DetectCycles(ImmutableArray<ShaderNode> nodes)
    {
        // 0 = unvisited, 1 = on the current path, 2 = finished.
        byte[] state = new byte[nodes.Length];
        var stack = new Stack<(int Node, int NextInput)>();
        for (int root = 0; root < nodes.Length; root++)
        {
            if (state[root] != 0)
            {
                continue;
            }

            stack.Push((root, 0));
            state[root] = 1;
            while (stack.Count > 0)
            {
                (int current, int next) = stack.Pop();
                ImmutableArray<ShaderPort> inputs = nodes[current].Inputs;
                if (next < inputs.Length)
                {
                    stack.Push((current, next + 1));
                    ShaderPort port = inputs[next];
                    if (!port.IsConnected)
                    {
                        continue;
                    }
                    int child = port.Node.Value;
                    if (state[child] == 1)
                    {
                        throw new ShaderGraphException(new ShaderNodeId(child), "the graph contains a cycle.");
                    }
                    if (state[child] == 0)
                    {
                        state[child] = 1;
                        stack.Push((child, 0));
                    }
                }
                else
                {
                    state[current] = 2;
                }
            }
        }
    }

    internal static bool[] ComputeReachable(ImmutableArray<ShaderNode> nodes, ShaderNodeId root)
    {
        bool[] live = new bool[nodes.Length];
        var pending = new Stack<int>();
        pending.Push(root.Value);
        live[root.Value] = true;
        while (pending.Count > 0)
        {
            int current = pending.Pop();
            foreach (ShaderPort port in nodes[current].Inputs)
            {
                if (port.IsConnected && !live[port.Node.Value])
                {
                    live[port.Node.Value] = true;
                    pending.Push(port.Node.Value);
                }
            }
        }
        return live;
    }

    private static ImmutableArray<ShaderGraphParameter> BuildParameterTable(
        ImmutableArray<ShaderNode> nodes,
        bool[] live,
        Dictionary<string, ShaderGraphParameter> byName)
    {
        var ordered = new List<ShaderNode>();
        var seen = new Dictionary<string, ShaderNode>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < nodes.Length; i++)
        {
            ShaderNode node = nodes[i];
            if (!live[i] || node.Kind != ShaderNodeKind.Parameter)
            {
                continue;
            }

            string paramName = node.ParameterName!;
            if (seen.TryGetValue(paramName, out ShaderNode first))
            {
                if (first.ValueType != node.ValueType || first.InlineConstant != node.InlineConstant)
                {
                    throw new ShaderGraphException(node.Id, $"parameter '{paramName}' is declared again by {first.Id} with a different type or default value.");
                }
                continue;
            }

            if (node.ValueType is not (ShaderValueType.Float or ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4 or ShaderValueType.Texture2D))
            {
                throw new ShaderGraphException(node.Id, $"parameter '{paramName}' has unsupported type {node.ValueType}.");
            }

            seen.Add(paramName, node);
            ordered.Add(node);
        }

        // Texture slots: exact slot-name matches first, then the remaining parameters in declaration order.
        var textureSlots = new Dictionary<string, MaterialTextureSlot>(StringComparer.OrdinalIgnoreCase);
        Span<bool> slotUsed = stackalloc bool[MaterialTextureSlotMetadata.Count];
        foreach (ShaderNode node in ordered)
        {
            if (node.ValueType == ShaderValueType.Texture2D && MaterialTextureSlotMetadata.TryMatch(node.ParameterName!, out MaterialTextureSlot slot))
            {
                if (slotUsed[(int)slot])
                {
                    throw new ShaderGraphException(node.Id, $"texture parameter '{node.ParameterName}' maps to material slot {slot}, which is already bound.");
                }
                slotUsed[(int)slot] = true;
                textureSlots[node.ParameterName!] = slot;
            }
        }
        foreach (ShaderNode node in ordered)
        {
            if (node.ValueType != ShaderValueType.Texture2D || textureSlots.ContainsKey(node.ParameterName!))
            {
                continue;
            }
            int free = slotUsed.IndexOf(false);
            if (free < 0)
            {
                throw new ShaderGraphException(node.Id, $"texture parameter '{node.ParameterName}' exceeds the eight material texture slots.");
            }
            slotUsed[free] = true;
            textureSlots[node.ParameterName!] = (MaterialTextureSlot)free;
        }

        Span<bool> scalarUsed = stackalloc bool[MaxCustomScalars];
        var builder = ImmutableArray.CreateBuilder<ShaderGraphParameter>(ordered.Count);
        foreach (ShaderNode node in ordered)
        {
            ShaderGraphParameter parameter;
            if (node.ValueType == ShaderValueType.Texture2D)
            {
                parameter = new ShaderGraphParameter(node.ParameterName!, node.ValueType, Vector4.Zero, -1, textureSlots[node.ParameterName!]);
            }
            else
            {
                int offset = AllocateCustomScalars(node, scalarUsed);
                parameter = new ShaderGraphParameter(node.ParameterName!, node.ValueType, node.InlineConstant, offset, null);
            }
            builder.Add(parameter);
            byName[parameter.Name] = parameter;
        }
        return builder.MoveToImmutable();
    }

    private static int AllocateCustomScalars(ShaderNode node, Span<bool> used)
    {
        if (node.ValueType == ShaderValueType.Float)
        {
            int slot = used.IndexOf(false);
            if (slot < 0)
            {
                throw new ShaderGraphException(node.Id, $"parameter '{node.ParameterName}' exceeds the {MaxCustomScalars} custom material scalars.");
            }
            used[slot] = true;
            return slot;
        }

        for (int row = 0; row < MaxCustomScalars; row += 4)
        {
            if (!used[row] && !used[row + 1] && !used[row + 2] && !used[row + 3])
            {
                used.Slice(row, 4).Fill(true);
                return row;
            }
        }
        throw new ShaderGraphException(node.Id, $"vector parameter '{node.ParameterName}' requires a free four-component row of custom material scalars.");
    }

    private static ulong ComputeContentHash(ImmutableArray<ShaderNode> nodes)
    {
        const ulong offsetBasis = 14695981039346656037UL;
        ulong hash = offsetBasis;
        hash = Mix(hash, (uint)nodes.Length);
        foreach (ShaderNode node in nodes)
        {
            hash = Mix(hash, (uint)node.Kind);
            hash = Mix(hash, (uint)node.ValueType);
            hash = Mix(hash, node.Payload);
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(node.InlineConstant.X));
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(node.InlineConstant.Y));
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(node.InlineConstant.Z));
            hash = Mix(hash, BitConverter.SingleToUInt32Bits(node.InlineConstant.W));
            string? paramName = node.ParameterName;
            hash = Mix(hash, paramName is null ? uint.MaxValue : (uint)paramName.Length);
            if (paramName is not null)
            {
                foreach (char c in paramName)
                {
                    hash = Mix(hash, c);
                }
            }
            hash = Mix(hash, (uint)node.Inputs.Length);
            foreach (ShaderPort port in node.Inputs)
            {
                hash = Mix(hash, (uint)port.Node.Value);
                hash = Mix(hash, port.OutputSlot);
            }
        }
        return hash;
    }

    private static ulong Mix(ulong hash, uint value)
    {
        const ulong prime = 1099511628211UL;
        for (int i = 0; i < 4; i++)
        {
            hash ^= (byte)(value >> (i * 8));
            hash *= prime;
        }
        return hash;
    }
}
