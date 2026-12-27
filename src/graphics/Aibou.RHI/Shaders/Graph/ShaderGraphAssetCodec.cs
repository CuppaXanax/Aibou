using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aibou.RHI.Materials;

namespace Aibou.RHI.Shaders.Graph;

/// <summary>Serializes and validates the bounded, versioned shader graph asset format.</summary>
public static partial class ShaderGraphAssetCodec
{
    /// <summary>The current serialized graph asset schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The maximum node count accepted by the serialized graph format.</summary>
    public const int MaxNodeCount = 4096;

    /// <summary>The maximum number of declared dependencies accepted by the serialized graph format.</summary>
    public const int MaxDependencyCount = 256;

    /// <summary>The maximum encoded graph asset size in UTF-8 bytes.</summary>
    public const int MaxSerializedBytes = 1_048_576;

    internal const int MaxIdentifierLength = 256;
    private const int MaxLogicalPathLength = 2048;
    private const int MaxInputsPerNode = ShaderGraph.SurfaceFieldCount;

    /// <summary>Serializes an asset to deterministic compact JSON.</summary>
    /// <exception cref="ShaderGraphAssetException">The asset cannot be represented within the bounded format.</exception>
    public static string Serialize(ShaderGraphAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ValidateGraph(asset.Graph);
        var serialized = ToSerialized(asset);
        string json = JsonSerializer.Serialize(serialized, ShaderGraphAssetJsonContext.Default.SerializedAsset);
        if (Encoding.UTF8.GetByteCount(json) > MaxSerializedBytes)
        {
            throw LimitExceeded($"The serialized graph exceeds {MaxSerializedBytes} bytes.");
        }
        return json;
    }

    /// <summary>Deserializes and deterministically reconstructs a validated graph asset.</summary>
    /// <exception cref="ShaderGraphAssetException">The encoded asset is malformed, unsupported, or out of bounds.</exception>
    public static ShaderGraphAsset Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Encoding.UTF8.GetByteCount(json) > MaxSerializedBytes)
        {
            throw LimitExceeded($"The serialized graph exceeds {MaxSerializedBytes} bytes.");
        }

        try
        {
            SerializedAsset? data = JsonSerializer.Deserialize(json, ShaderGraphAssetJsonContext.Default.SerializedAsset);
            if (data is null)
            {
                throw InvalidAsset("The serialized graph asset is empty.");
            }
            return FromSerialized(data);
        }
        catch (ShaderGraphAssetException)
        {
            throw;
        }
        catch (JsonException exception)
        {
            throw new ShaderGraphAssetException("AIBOU_GRAPH_INVALID_JSON", "The serialized graph asset is invalid JSON.", exception);
        }
        catch (ShaderGraphException exception)
        {
            throw new ShaderGraphAssetException("AIBOU_GRAPH_INVALID_DEFINITION", exception.Message, exception);
        }
        catch (ArgumentException exception)
        {
            throw new ShaderGraphAssetException("AIBOU_GRAPH_INVALID_DEFINITION", exception.Message, exception);
        }
    }

    /// <summary>
    /// Attempts to create a bounded cookable asset, returning a diagnostic instead of throwing for invalid definitions.
    /// </summary>
    public static bool TryCreate(
        string assetId,
        ShaderGraph graph,
        out ShaderGraphAsset? asset,
        out ShaderGraphAssetDiagnostic? diagnostic,
        IEnumerable<ShaderGraphDependency>? dependencies = null,
        string? logicalPath = null)
    {
        try
        {
            asset = CreateAsset(assetId, graph, dependencies, logicalPath);
            diagnostic = null;
            return true;
        }
        catch (ShaderGraphAssetException exception)
        {
            asset = null;
            diagnostic = new ShaderGraphAssetDiagnostic(
                exception.Code,
                exception.Message,
                exception.Code is "AIBOU_GRAPH_RUNTIME_ONLY" or "AIBOU_GRAPH_LIMIT_EXCEEDED");
            return false;
        }
        catch (ShaderGraphException exception)
        {
            asset = null;
            diagnostic = new ShaderGraphAssetDiagnostic("AIBOU_GRAPH_INVALID_DEFINITION", exception.Message);
            return false;
        }
        catch (ArgumentException exception)
        {
            asset = null;
            diagnostic = new ShaderGraphAssetDiagnostic("AIBOU_GRAPH_INVALID_DEFINITION", exception.Message);
            return false;
        }
    }

    internal static ShaderGraphAsset CreateAsset(
        string assetId,
        ShaderGraph graph,
        IEnumerable<ShaderGraphDependency>? dependencies,
        string? logicalPath)
    {
        string stableId = ValidateText(assetId, nameof(assetId), MaxIdentifierLength);
        ArgumentNullException.ThrowIfNull(graph);
        string? validatedPath = logicalPath is null ? null : ValidateLogicalPath(logicalPath, nameof(logicalPath));
        ValidateGraph(graph);

        ShaderGraphDependency[] dependencyArray = dependencies?.ToArray() ?? [];
        if (dependencyArray.Length > MaxDependencyCount)
        {
            throw LimitExceeded($"A graph can declare at most {MaxDependencyCount} dependencies.");
        }
        foreach (ShaderGraphDependency? dependency in dependencyArray)
        {
            if (dependency is null)
            {
                throw InvalidAsset("Graph dependencies cannot contain null values.");
            }
            if (dependency.ParameterName is { } parameterName &&
                (!graph.TryGetParameter(parameterName, out ShaderGraphParameter? parameter) || parameter is null || !parameter.IsTexture))
            {
                throw InvalidAsset($"Dependency '{dependency.LogicalPath}' references missing or non-texture parameter '{parameterName}'.");
            }
        }

        if (dependencyArray
            .Where(dependency => dependency.ParameterName is not null)
            .GroupBy(dependency => dependency.ParameterName!, StringComparer.OrdinalIgnoreCase)
            .Any(group => group.Count() > 1))
        {
            throw InvalidAsset("A texture parameter can bind to at most one graph dependency.");
        }
        ImmutableArray<ShaderGraphDependency> orderedDependencies = dependencyArray
            .DistinctBy(dependency => (dependency.AssetId, dependency.LogicalPath, dependency.ParameterName))
            .OrderBy(dependency => dependency.LogicalPath, StringComparer.Ordinal)
            .ThenBy(dependency => dependency.AssetId, StringComparer.Ordinal)
            .ThenBy(dependency => dependency.ParameterName, StringComparer.Ordinal)
            .ToImmutableArray();
        var asset = new ShaderGraphAsset(stableId, validatedPath, graph, orderedDependencies);
        _ = Serialize(asset);
        return asset;
    }

    internal static string ValidateText(string value, string parameterName, int maxLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (value.Length > maxLength || value.Any(char.IsControl))
        {
            throw InvalidAsset($"{parameterName} must be at most {maxLength} characters and cannot contain NUL.");
        }
        return value;
    }

    internal static string ValidateLogicalPath(string path, string parameterName)
    {
        string validated = ValidateText(path, parameterName, MaxLogicalPathLength);
        string[] segments = validated.Split('/');
        if (validated.Contains('\\', StringComparison.Ordinal) ||
            validated[0] == '/' ||
            segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
        {
            throw InvalidAsset($"{parameterName} must be a normalized relative logical path using '/' separators.");
        }
        return validated;
    }

    private static void ValidateGraph(ShaderGraph graph)
    {
        ValidateText(graph.Name, "name", MaxIdentifierLength);
        if (graph.Nodes.Length > MaxNodeCount)
        {
            throw RuntimeOnly($"Graph '{graph.Name}' contains {graph.Nodes.Length} nodes; the bounded format permits at most {MaxNodeCount}.");
        }
        foreach (ShaderNode node in graph.Nodes)
        {
            if (node.Inputs.Length > MaxInputsPerNode)
            {
                throw RuntimeOnly($"Graph node {node.Id} exceeds the bounded input-port count.");
            }
            if (!Enum.IsDefined(node.Kind) || !Enum.IsDefined(node.ValueType))
            {
                throw InvalidAsset($"Graph node {node.Id} uses an unsupported node kind or value type.");
            }
            if (node.ParameterName is { } parameterName)
            {
                ValidateText(parameterName, "parameterName", MaxIdentifierLength);
            }
            EnsureFinite(node.InlineConstant, node.Id);
        }
        foreach (ShaderGraphParameter parameter in graph.Parameters)
        {
            EnsureFinite(parameter.DefaultValue, ShaderNodeId.None);
        }
    }

    private static void EnsureFinite(Vector4 value, ShaderNodeId node)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) || !float.IsFinite(value.W))
        {
            throw InvalidAsset($"Graph {(node.IsValid ? $"node {node}" : "parameter table")} contains a non-finite value.");
        }
    }

    private static SerializedAsset ToSerialized(ShaderGraphAsset asset) => new()
    {
        SchemaVersion = CurrentSchemaVersion,
        AssetId = asset.AssetId,
        LogicalPath = asset.LogicalPath,
        Name = asset.Graph.Name,
        Domain = asset.Graph.Domain,
        Nodes = asset.Graph.Nodes.Select(node => new SerializedNode
        {
            Id = node.Id.Value,
            Kind = node.Kind,
            ValueType = node.ValueType,
            Inputs = node.Inputs.Select(port => new SerializedPort { Node = port.Node.Value, OutputSlot = port.OutputSlot }).ToArray(),
            InlineConstant = ToComponents(node.InlineConstant),
            ParameterName = node.ParameterName,
            Payload = node.Payload,
        }).ToArray(),
        Parameters = asset.Parameters.Select(parameter => new SerializedParameter
        {
            Name = parameter.Name,
            ValueType = parameter.ValueType,
            DefaultValue = ToComponents(parameter.DefaultValue),
            CustomOffset = parameter.CustomOffset,
            TextureSlot = parameter.TextureSlot is { } slot ? (int)slot : null,
        }).ToArray(),
        Dependencies = asset.Dependencies.Select(dependency => new SerializedDependency
        {
            AssetId = dependency.AssetId,
            LogicalPath = dependency.LogicalPath,
            ParameterName = dependency.ParameterName,
        }).ToArray(),
    };

    private static ShaderGraphAsset FromSerialized(SerializedAsset data)
    {
        if (data.SchemaVersion != CurrentSchemaVersion)
        {
            throw new ShaderGraphAssetException("AIBOU_GRAPH_UNSUPPORTED_VERSION", $"Graph schema version {data.SchemaVersion} is not supported; expected {CurrentSchemaVersion}.");
        }
        string assetId = ValidateText(data.AssetId ?? string.Empty, "assetId", MaxIdentifierLength);
        string? logicalPath = data.LogicalPath is null ? null : ValidateLogicalPath(data.LogicalPath, "logicalPath");
        string name = ValidateText(data.Name ?? string.Empty, "name", MaxIdentifierLength);
        if (!Enum.IsDefined(data.Domain))
        {
            throw InvalidAsset($"Graph material domain {(int)data.Domain} is unsupported.");
        }
        if (data.Nodes is null || data.Nodes.Length > MaxNodeCount)
        {
            throw LimitExceeded($"A serialized graph must contain at most {MaxNodeCount} nodes.");
        }
        if (data.Parameters is null || data.Dependencies is null || data.Dependencies.Length > MaxDependencyCount)
        {
            throw LimitExceeded($"A serialized graph can declare at most {MaxDependencyCount} dependencies.");
        }

        var nodes = new ShaderNode[data.Nodes.Length];
        for (int i = 0; i < data.Nodes.Length; i++)
        {
            SerializedNode serializedNode = data.Nodes[i] ?? throw InvalidAsset($"Node {i} is null.");
            if (serializedNode.Inputs is null || serializedNode.Inputs.Length > MaxInputsPerNode)
            {
                throw RuntimeOnly($"Node {i} exceeds the bounded input-port count.");
            }
            ImmutableArray<ShaderPort> inputs = serializedNode.Inputs
                .Select(port => port is null
                    ? throw InvalidAsset($"Node {i} contains a null port.")
                    : new ShaderPort(new ShaderNodeId(port.Node), port.OutputSlot))
                .ToImmutableArray();
            Vector4 inlineConstant = FromComponents(serializedNode.InlineConstant, $"node {i} constant");
            nodes[i] = new ShaderNode(
                new ShaderNodeId(serializedNode.Id),
                serializedNode.Kind,
                serializedNode.ValueType,
                inputs,
                inlineConstant,
                serializedNode.ParameterName,
                serializedNode.Payload);
        }

        ShaderGraph graph = ShaderGraph.Create(name, nodes, data.Domain);
        ValidateParameters(data.Parameters, graph.Parameters);
        ShaderGraphDependency[] dependencies = data.Dependencies.Select(dependency =>
        {
            if (dependency is null)
            {
                throw InvalidAsset("Graph dependencies cannot contain null values.");
            }
            return new ShaderGraphDependency(
                dependency.AssetId ?? string.Empty,
                dependency.LogicalPath ?? string.Empty,
                dependency.ParameterName);
        }).ToArray();
        return CreateAsset(assetId, graph, dependencies, logicalPath);
    }

    private static void ValidateParameters(SerializedParameter[] serialized, ImmutableArray<ShaderGraphParameter> resolved)
    {
        if (serialized.Length != resolved.Length)
        {
            throw InvalidAsset("The serialized parameter table does not match the graph nodes.");
        }
        for (int i = 0; i < serialized.Length; i++)
        {
            SerializedParameter parameter = serialized[i] ?? throw InvalidAsset($"Parameter {i} is null.");
            ShaderGraphParameter expected = resolved[i];
            Vector4 defaultValue = FromComponents(parameter.DefaultValue, $"parameter '{parameter.Name}' default");
            MaterialTextureSlot? textureSlot = null;
            if (parameter.TextureSlot is { } slotValue)
            {
                if (slotValue < byte.MinValue || slotValue > byte.MaxValue)
                {
                    throw InvalidAsset($"Parameter '{parameter.Name}' uses an unsupported texture slot.");
                }
                var slot = (MaterialTextureSlot)(byte)slotValue;
                if (!Enum.IsDefined(slot))
                {
                    throw InvalidAsset($"Parameter '{parameter.Name}' uses an unsupported texture slot.");
                }
                textureSlot = slot;
            }
            if (!string.Equals(parameter.Name, expected.Name, StringComparison.Ordinal) ||
                parameter.ValueType != expected.ValueType ||
                defaultValue != expected.DefaultValue ||
                parameter.CustomOffset != expected.CustomOffset ||
                textureSlot != expected.TextureSlot)
            {
                throw InvalidAsset($"The serialized parameter '{parameter.Name}' does not match the resolved graph parameter table.");
            }
        }
    }

    private static Vector4 FromComponents(float[]? components, string description)
    {
        if (components is null || components.Length != 4)
        {
            throw InvalidAsset($"The {description} must contain exactly four components.");
        }
        Vector4 value = new(components[0], components[1], components[2], components[3]);
        EnsureFinite(value, ShaderNodeId.None);
        return value;
    }

    private static float[] ToComponents(Vector4 value) => [value.X, value.Y, value.Z, value.W];

    private static ShaderGraphAssetException RuntimeOnly(string message) =>
        new("AIBOU_GRAPH_RUNTIME_ONLY", message);

    private static ShaderGraphAssetException LimitExceeded(string message) =>
        new("AIBOU_GRAPH_LIMIT_EXCEEDED", message);

    private static ShaderGraphAssetException InvalidAsset(string message) =>
        new("AIBOU_GRAPH_INVALID_ASSET", message);

    private sealed class SerializedAsset
    {
        public int SchemaVersion { get; set; }
        public string? AssetId { get; set; }
        public string? LogicalPath { get; set; }
        public string? Name { get; set; }
        public MaterialDomain Domain { get; set; }
        public SerializedNode[]? Nodes { get; set; }
        public SerializedParameter[]? Parameters { get; set; }
        public SerializedDependency[]? Dependencies { get; set; }
    }

    private sealed class SerializedNode
    {
        public int Id { get; set; }
        public ShaderNodeKind Kind { get; set; }
        public ShaderValueType ValueType { get; set; }
        public SerializedPort[]? Inputs { get; set; }
        public float[]? InlineConstant { get; set; }
        public string? ParameterName { get; set; }
        public uint Payload { get; set; }
    }

    private sealed class SerializedPort
    {
        public int Node { get; set; }
        public byte OutputSlot { get; set; }
    }

    private sealed class SerializedParameter
    {
        public string Name { get; set; } = string.Empty;
        public ShaderValueType ValueType { get; set; }
        public float[]? DefaultValue { get; set; }
        public int CustomOffset { get; set; }
        public int? TextureSlot { get; set; }
    }

    private sealed class SerializedDependency
    {
        public string? AssetId { get; set; }
        public string? LogicalPath { get; set; }
        public string? ParameterName { get; set; }
    }

    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 24)]
    [JsonSerializable(typeof(SerializedAsset))]
    private sealed partial class ShaderGraphAssetJsonContext : JsonSerializerContext
    {
    }
}
