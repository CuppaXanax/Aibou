using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

public sealed class RenderGraphContext
{
    public IRhiDevice Device { get; internal set; } = null!;
    public IRhiCommandList CommandList { get; internal set; } = null!;
    public RenderScene Scene { get; internal set; } = null!;
    public RendererSubsystem Renderer { get; internal set; } = null!;
    public ulong FrameIndex { get; internal set; }
    public double TotalTimeSeconds { get; internal set; }

    private RenderGraph _graph = null!;
    internal void BindGraph(RenderGraph graph) => _graph = graph;
    public RhiTextureHandle GetTexture(RenderGraphResourceId id) => _graph.GetTextureHandle(id);
}
