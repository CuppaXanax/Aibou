using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>One pass declaration that uses a texture in a required resource state.</summary>
public readonly struct RenderGraphUsageCapture
{
    internal RenderGraphUsageCapture(
        int passIndex,
        string passName,
        int viewIndex,
        int resourceIndex,
        string resourceName,
        RhiResourceState state)
    {
        PassIndex = passIndex;
        PassName = passName;
        ViewIndex = viewIndex;
        ResourceIndex = resourceIndex;
        ResourceName = resourceName;
        State = state;
    }

    /// <summary>Gets the pass index.</summary>
    public int PassIndex { get; }
    /// <summary>Gets the pass name.</summary>
    public string PassName { get; }
    /// <summary>Gets the screen-view index, or -1 for a shared scope.</summary>
    public int ViewIndex { get; }
    /// <summary>Gets the graph-local resource index.</summary>
    public int ResourceIndex { get; }
    /// <summary>Gets the resource name.</summary>
    public string ResourceName { get; }
    /// <summary>Gets the required state.</summary>
    public RhiResourceState State { get; }
}
