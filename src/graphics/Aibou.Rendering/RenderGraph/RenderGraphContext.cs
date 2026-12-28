using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Provides the device, command list, scene, renderer, and frame timing to a render-graph pass while it executes.</summary>
public sealed class RenderGraphContext
{
    /// <summary>Gets or sets the device.</summary>
    public IRHIDevice Device { get; internal set; } = null!;
    /// <summary>Gets or sets the command list.</summary>
    public IRHICommandList CommandList { get; internal set; } = null!;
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
    /// <summary>Gets the active screen-view index, or -1 outside split-screen rendering.</summary>
    public int ViewIndex { get; internal set; } = -1;
    /// <summary>Gets the active view's render-target width.</summary>
    public uint RenderWidth { get; internal set; }
    /// <summary>Gets the active view's render-target height.</summary>
    public uint RenderHeight { get; internal set; }
    /// <summary>Gets the active view's post-process width.</summary>
    public uint PostWidth { get; internal set; }
    /// <summary>Gets the active view's post-process height.</summary>
    public uint PostHeight { get; internal set; }
    /// <summary>Gets the current rendering target's width in output pixels.</summary>
    public uint OutputWidth => Width;
    /// <summary>Gets the current rendering target's height in output pixels.</summary>
    public uint OutputHeight => Height;
    /// <summary>Gets the current rendering target's width in output pixels.</summary>
    internal uint Width { get; set; }
    /// <summary>Gets the current rendering target's height in output pixels.</summary>
    internal uint Height { get; set; }
    /// <summary>Gets the object-culling mask of the active screen view.</summary>
    internal uint CullMask { get; set; } = uint.MaxValue;

    private RenderGraph _graph = null!;
    internal void BindGraph(RenderGraph graph) => _graph = graph;
    /// <summary>Gets the device texture handle for a graph resource declared or imported into this graph.</summary>
    public RHITextureHandle GetTexture(RenderGraphResourceId id) => _graph.GetTextureHandle(id);
    /// <summary>Gets a named graph texture from a specific screen-view scope.</summary>
    internal RHITextureHandle GetTexture(string name, int viewIndex) =>
        _graph.GetTextureHandle(_graph.FindTexture(name, viewIndex));
}
