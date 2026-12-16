using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Provides the device, command list, scene, renderer, and frame timing to a render-graph pass while it executes.</summary>
public sealed class RenderGraphContext
{
    /// <summary>Gets or sets the device.</summary>
    public IRhiDevice Device { get; internal set; } = null!;
    /// <summary>Gets or sets the command list.</summary>
    public IRhiCommandList CommandList { get; internal set; } = null!;
    /// <summary>Gets or sets the scene.</summary>
    public RenderScene Scene { get; internal set; } = null!;
    /// <summary>Gets or sets the renderer.</summary>
    public RendererSubsystem Renderer { get; internal set; } = null!;
    /// <summary>Gets the public scene draw dispatch list for submitting culled, batched, and skinned geometry.</summary>
    public ISceneDrawList SceneDraws => Renderer.Draws;
    /// <summary>Gets or sets the frame index.</summary>
    public ulong FrameIndex { get; internal set; }
    /// <summary>Gets or sets the total time seconds.</summary>
    public double TotalTimeSeconds { get; internal set; }

    private RenderGraph _graph = null!;
    internal void BindGraph(RenderGraph graph) => _graph = graph;
    /// <summary>Gets the device texture handle for a graph resource declared or imported into this graph.</summary>
    public RhiTextureHandle GetTexture(RenderGraphResourceId id) => _graph.GetTextureHandle(id);
}
