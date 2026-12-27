using System.Collections.Immutable;

namespace Aibou.RHI.Shaders.Graph;

/// <summary>
/// Contains the backend surface functions generated from a single <see cref="ShaderGraph"/>.
/// </summary>
public sealed class ShaderGraphCompilation
{
    internal ShaderGraphCompilation(ShaderGraph graph, ImmutableArray<ShaderNodeId> liveNodes, string hlsl, string wgsl)
    {
        Graph = graph;
        LiveNodes = liveNodes;
        Hlsl = hlsl;
        Wgsl = wgsl;
    }

    /// <summary>
    /// Gets the source graph.
    /// </summary>
    public ShaderGraph Graph { get; }

    /// <summary>
    /// Gets the nodes that contribute to the output, in topological order (operands before their consumers). The
    /// <see cref="ShaderNodeKind.OutputSurface"/> node is last. Nodes absent from this list were removed as dead code.
    /// </summary>
    public ImmutableArray<ShaderNodeId> LiveNodes { get; }

    /// <summary>
    /// Gets the HLSL source that defines <c>SurfaceOutput EvaluateSurface(SurfaceInput i)</c> for HLSL-targeting backends, or an empty string when not requested.
    /// </summary>
    public string Hlsl { get; }

    /// <summary>
    /// Gets the WGSL source that defines <c>fn EvaluateSurface(i : SurfaceInput) -> SurfaceOutput</c> for WGSL-targeting backends, or an empty string when not requested.
    /// </summary>
    public string Wgsl { get; }
}
