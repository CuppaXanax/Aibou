using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Declares render-graph resources and records their dependencies and copy operations for the pass being configured.</summary>
public sealed class RenderGraphBuilder
{
    private readonly RenderGraph _graph;
    private int _currentPassIndex;

    internal RenderGraphBuilder(RenderGraph graph) => _graph = graph;
    internal void SetCurrentPass(int passIndex) => _currentPassIndex = passIndex;

    /// <summary>Finds the texture entry associated with the supplied handle.</summary>
    public RenderGraphResourceId FindTexture(string name) => _graph.FindTexture(name);

    /// <summary>Declares a transient texture resource for use by the render graph.</summary>
    public RenderGraphResourceId DeclareTransientTexture(string name, in RhiTextureDesc desc) =>
        _graph.DeclareTransientTexture(name, desc);

    /// <summary>
    /// Declares a ping-pong history texture pair that swaps cleanly every frame and recreates automatically on descriptor changes.
    /// </summary>
    /// <param name="name">Stable logical name for the history texture pair.</param>
    /// <param name="desc">Descriptor for both ping-pong textures.</param>
    /// <returns>A tuple containing the current frame's target (<c>Current</c>) and the previous frame's texture (<c>Previous</c>).</returns>
    public (RenderGraphResourceId Current, RenderGraphResourceId Previous) DeclareHistoryTexture(string name, in RhiTextureDesc desc) =>
        _graph.DeclareHistoryTexture(name, desc);

    /// <summary>Declares a texture dependency for this render-graph pass.</summary>
    public void UseTexture(RenderGraphResourceId resource, RhiResourceState requiredState) =>
        _graph.RecordUsage(_currentPassIndex, resource.Index, requiredState);

    /// <summary>
    /// Schedules a texture copy from <paramref name="src"/> to <paramref name="dst"/> with automatic <see cref="RhiResourceState.CopySource"/> and <see cref="RhiResourceState.CopyDest"/> barrier synthesis.
    /// </summary>
    /// <param name="src">Source texture resource identifier.</param>
    /// <param name="dst">Destination texture resource identifier.</param>
    public void CopyTexture(RenderGraphResourceId src, RenderGraphResourceId dst) =>
        _graph.RecordCopy(_currentPassIndex, src.Index, dst.Index);
}
