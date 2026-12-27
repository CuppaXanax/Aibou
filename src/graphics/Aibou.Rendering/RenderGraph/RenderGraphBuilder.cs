using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Declares render-graph resources and records their dependencies and copy operations for the pass being configured.</summary>
public sealed class RenderGraphBuilder
{
    private readonly RenderGraph _graph;
    private int _currentPassIndex;
    private int _viewIndex = -1;

    internal RenderGraphBuilder(RenderGraph graph) => _graph = graph;
    internal void SetCurrentPass(int passIndex) => _currentPassIndex = passIndex;
    internal void SetViewIndex(int viewIndex) => _viewIndex = viewIndex;

    /// <summary>Finds a named texture or returns <see cref="RenderGraphResourceId.Invalid"/>. Check optional dependencies before recording them.</summary>
    public RenderGraphResourceId FindTexture(string name) => _graph.FindTexture(name);
    /// <summary>Finds a texture declared in a particular screen-view scope.</summary>
    internal RenderGraphResourceId FindTexture(string name, int viewIndex) => _graph.FindTexture(name, viewIndex);

    /// <summary>Declares a transient texture resource for use by the render graph.</summary>
    public RenderGraphResourceId DeclareTransientTexture(string name, in RHITextureDesc desc) =>
        _graph.DeclareTransientTexture(name, desc);

    /// <summary>Gets the render dimensions active for this setup callback.</summary>
    internal uint RenderWidth => _graph.GetRenderWidth(_viewIndex);
    /// <summary>Gets the render dimensions active for this setup callback.</summary>
    internal uint RenderHeight => _graph.GetRenderHeight(_viewIndex);
    /// <summary>Gets the post-process dimensions active for this setup callback.</summary>
    internal uint PostWidth => _graph.GetPostWidth(_viewIndex);
    /// <summary>Gets the post-process dimensions active for this setup callback.</summary>
    internal uint PostHeight => _graph.GetPostHeight(_viewIndex);

    /// <summary>
    /// Declares a ping-pong history texture pair that swaps cleanly every frame and recreates automatically on descriptor changes.
    /// </summary>
    /// <param name="name">Stable logical name for the history texture pair.</param>
    /// <param name="desc">Descriptor for both ping-pong textures.</param>
    /// <returns>A tuple containing the current frame's target (<c>Current</c>) and the previous frame's texture (<c>Previous</c>).</returns>
    public (RenderGraphResourceId Current, RenderGraphResourceId Previous) DeclareHistoryTexture(string name, in RHITextureDesc desc) =>
        _graph.DeclareHistoryTexture(name, desc);

    /// <summary>Declares a texture dependency for this render-graph pass.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The resource index is outside this frame's declared textures.</exception>
    public void UseTexture(RenderGraphResourceId resource, RHIResourceState requiredState) =>
        _graph.RecordUsage(_currentPassIndex, resource.Index, requiredState);

    internal void RequireTextureUsage(RenderGraphResourceId resource, RHITextureUsage usage) =>
        _graph.RequireTextureUsage(resource.Index, usage);

    /// <summary>
    /// Schedules a texture copy from <paramref name="src"/> to <paramref name="dst"/> with automatic <see cref="RHIResourceState.CopySource"/> and <see cref="RHIResourceState.CopyDest"/> barrier synthesis.
    /// </summary>
    /// <param name="src">Source texture resource identifier.</param>
    /// <param name="dst">Destination texture resource identifier.</param>
    /// <exception cref="ArgumentOutOfRangeException">Either index is outside this frame's declared textures.</exception>
    public void CopyTexture(RenderGraphResourceId src, RenderGraphResourceId dst) =>
        _graph.RecordCopy(_currentPassIndex, src.Index, dst.Index);
}
