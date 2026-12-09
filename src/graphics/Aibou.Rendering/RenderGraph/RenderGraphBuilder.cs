using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

public sealed class RenderGraphBuilder
{
    private readonly RenderGraph _graph;
    private int _currentPassIndex;

    internal RenderGraphBuilder(RenderGraph graph) => _graph = graph;
    internal void SetCurrentPass(int passIndex) => _currentPassIndex = passIndex;

    public RenderGraphResourceId FindTexture(string name) => _graph.FindTexture(name);

    public RenderGraphResourceId DeclareTransientTexture(string name, in RhiTextureDesc desc) =>
        _graph.DeclareTransientTexture(name, desc);

    public void UseTexture(RenderGraphResourceId resource, RhiResourceState requiredState) =>
        _graph.RecordUsage(_currentPassIndex, resource.Index, requiredState);
}
