namespace Aibou.Rendering.RenderGraph;

/// <summary>Describes a resource's pass lifetime and the physical transient allocation assigned to it.</summary>
public readonly struct RenderGraphResourceLifetime
{
    internal RenderGraphResourceLifetime(
        string name,
        int viewIndex,
        int firstPass,
        int lastPass,
        ulong physicalAllocationId,
        ulong estimatedBytes,
        bool isAliased,
        bool isExternal,
        bool isHistory)
    {
        Name = name;
        ViewIndex = viewIndex;
        FirstPass = firstPass;
        LastPass = lastPass;
        PhysicalAllocationId = physicalAllocationId;
        EstimatedBytes = estimatedBytes;
        IsAliased = isAliased;
        IsExternal = isExternal;
        IsHistory = isHistory;
    }

    /// <summary>Gets the logical resource name.</summary>
    public string Name { get; }
    /// <summary>Gets the screen-view index, or -1 for a shared resource.</summary>
    public int ViewIndex { get; }
    /// <summary>Gets the first using pass index, or -1 when the resource is unused.</summary>
    public int FirstPass { get; }
    /// <summary>Gets the last using pass index, or -1 when the resource is unused.</summary>
    public int LastPass { get; }
    /// <summary>Gets the physical texture handle value, or zero when no handle is valid.</summary>
    public ulong PhysicalAllocationId { get; }
    /// <summary>Gets the estimated allocation size in bytes.</summary>
    public ulong EstimatedBytes { get; }
    /// <summary>Gets whether this resource shares its physical allocation with another non-overlapping lifetime.</summary>
    public bool IsAliased { get; }
    /// <summary>Gets whether the resource is imported from outside the graph.</summary>
    public bool IsExternal { get; }
    /// <summary>Gets whether the resource is a history texture.</summary>
    public bool IsHistory { get; }
}
