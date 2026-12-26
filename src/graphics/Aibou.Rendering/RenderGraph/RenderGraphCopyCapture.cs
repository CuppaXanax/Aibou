namespace Aibou.Rendering.RenderGraph;

/// <summary>One texture-to-texture copy declared by a render pass.</summary>
public readonly struct RenderGraphCopyCapture
{
    internal RenderGraphCopyCapture(
        int passIndex,
        string passName,
        int viewIndex,
        int sourceIndex,
        string sourceName,
        int destinationIndex,
        string destinationName)
    {
        PassIndex = passIndex;
        PassName = passName;
        ViewIndex = viewIndex;
        SourceIndex = sourceIndex;
        SourceName = sourceName;
        DestinationIndex = destinationIndex;
        DestinationName = destinationName;
    }

    /// <summary>Gets the pass index.</summary>
    public int PassIndex { get; }
    /// <summary>Gets the pass name.</summary>
    public string PassName { get; }
    /// <summary>Gets the screen-view index, or -1 for a shared scope.</summary>
    public int ViewIndex { get; }
    /// <summary>Gets the source resource index.</summary>
    public int SourceIndex { get; }
    /// <summary>Gets the source texture name.</summary>
    public string SourceName { get; }
    /// <summary>Gets the destination resource index.</summary>
    public int DestinationIndex { get; }
    /// <summary>Gets the destination texture name.</summary>
    public string DestinationName { get; }
}
