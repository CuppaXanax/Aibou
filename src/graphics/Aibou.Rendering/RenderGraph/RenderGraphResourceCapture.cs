using Aibou.RHI;

namespace Aibou.Rendering.RenderGraph;

/// <summary>One texture's dimensions, state, lifetime, and assigned allocation in a capture.</summary>
public readonly struct RenderGraphResourceCapture
{
    internal RenderGraphResourceCapture(
        int index,
        string name,
        int viewIndex,
        RHITextureDesc description,
        int firstPass,
        int lastPass,
        ulong physicalAllocationId,
        ulong estimatedBytes,
        bool isAliased,
        bool isExternal,
        bool isHistory)
    {
        Index = index;
        Name = name;
        ViewIndex = viewIndex;
        Description = description;
        FirstPass = firstPass;
        LastPass = lastPass;
        PhysicalAllocationId = physicalAllocationId;
        EstimatedBytes = estimatedBytes;
        IsAliased = isAliased;
        IsExternal = isExternal;
        IsHistory = isHistory;
    }

    /// <summary>Gets the graph-local resource index.</summary>
    public int Index { get; }
    /// <summary>Gets the graph texture name.</summary>
    public string Name { get; }
    /// <summary>Gets the screen-view index, or -1 for a shared resource.</summary>
    public int ViewIndex { get; }
    /// <summary>Gets the texture description. Imported external textures can have a default description.</summary>
    public RHITextureDesc Description { get; }
    /// <summary>Gets the first using pass index, or -1 for unused textures.</summary>
    public int FirstPass { get; }
    /// <summary>Gets the last using pass index, or -1 for unused textures.</summary>
    public int LastPass { get; }
    /// <summary>Gets the physical texture handle value, or zero when invalid.</summary>
    public ulong PhysicalAllocationId { get; }
    /// <summary>Gets the estimated texture size in bytes.</summary>
    public ulong EstimatedBytes { get; }
    /// <summary>Gets whether this transient shares an allocation with another lifetime.</summary>
    public bool IsAliased { get; }
    /// <summary>Gets whether the texture was imported from outside the graph.</summary>
    public bool IsExternal { get; }
    /// <summary>Gets whether the texture participates in history ping-pong.</summary>
    public bool IsHistory { get; }
}
