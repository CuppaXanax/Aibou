namespace Aibou.Rendering.RenderGraph;

/// <summary>
/// Records a scheduled texture-to-texture copy operation associated with a render pass in <see cref="RenderGraph"/>.
/// </summary>
internal struct GraphCopyEntry
{
    /// <summary>
    /// Gets or sets the pass index that scheduled the copy.
    /// </summary>
    public int PassIndex;

    /// <summary>
    /// Gets or sets the source resource index in the graph.
    /// </summary>
    public int SrcIndex;

    /// <summary>
    /// Gets or sets the destination resource index in the graph.
    /// </summary>
    public int DstIndex;

    /// <summary>Gets or sets the screen-view scope that recorded the copy.</summary>
    public int ViewIndex;
}
