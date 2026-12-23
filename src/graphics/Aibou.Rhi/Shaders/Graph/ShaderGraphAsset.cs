using System.Collections.Immutable;

namespace Aibou.Rhi.Shaders.Graph;

/// <summary>
/// A stable, bounded graph asset suitable for both cooking and runtime reconstruction.
/// </summary>
public sealed class ShaderGraphAsset
{
    internal ShaderGraphAsset(string assetId, string? logicalPath, ShaderGraph graph, ImmutableArray<ShaderGraphDependency> dependencies)
    {
        AssetId = assetId;
        LogicalPath = logicalPath;
        Graph = graph;
        Dependencies = dependencies;
    }

    /// <summary>Gets the stable asset identifier.</summary>
    public string AssetId { get; }

    /// <summary>Gets the optional source logical path used for diagnostics and dependency tracking.</summary>
    public string? LogicalPath { get; }

    /// <summary>Gets the validated graph reconstructed from the asset definition.</summary>
    public ShaderGraph Graph { get; }

    /// <summary>Gets the graph's resolved numeric parameters and texture slots.</summary>
    public ImmutableArray<ShaderGraphParameter> Parameters => Graph.Parameters;

    /// <summary>Gets the asset's dependencies in deterministic order.</summary>
    public ImmutableArray<ShaderGraphDependency> Dependencies { get; }

    /// <summary>
    /// Creates a cookable graph asset from a validated graph.
    /// </summary>
    /// <param name="assetId">A stable asset identifier.</param>
    /// <param name="graph">The declarative graph definition.</param>
    /// <param name="dependencies">Dependencies referenced by the graph, including optional texture parameter bindings.</param>
    /// <param name="logicalPath">The graph source's logical path, if it has one.</param>
    /// <exception cref="ShaderGraphAssetException">The graph exceeds the bounded format or a dependency is invalid.</exception>
    public static ShaderGraphAsset Create(
        string assetId,
        ShaderGraph graph,
        IEnumerable<ShaderGraphDependency>? dependencies = null,
        string? logicalPath = null) =>
        ShaderGraphAssetCodec.CreateAsset(assetId, graph, dependencies, logicalPath);
}
