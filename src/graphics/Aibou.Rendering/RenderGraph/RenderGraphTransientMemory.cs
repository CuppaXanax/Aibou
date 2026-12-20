namespace Aibou.Rendering.RenderGraph;

/// <summary>Reports estimated logical, peak-live, and physical transient texture memory for a completed graph scope.</summary>
public readonly struct RenderGraphTransientMemory
{
    internal RenderGraphTransientMemory(ulong logicalBytes, ulong peakLiveBytes, ulong physicalBytes, int physicalTextureCount)
    {
        LogicalBytes = logicalBytes;
        PeakLiveBytes = peakLiveBytes;
        PhysicalBytes = physicalBytes;
        PhysicalTextureCount = physicalTextureCount;
    }

    /// <summary>Gets the total estimated bytes requested by transient resources before aliasing.</summary>
    public ulong LogicalBytes { get; }
    /// <summary>Gets the estimated maximum bytes live together according to recorded pass lifetimes.</summary>
    public ulong PeakLiveBytes { get; }
    /// <summary>Gets the estimated bytes backed by distinct physical transient texture handles.</summary>
    public ulong PhysicalBytes { get; }
    /// <summary>Gets the number of distinct physical transient texture handles in use.</summary>
    public int PhysicalTextureCount { get; }
    /// <summary>Gets the estimated allocation bytes saved by physical lifetime aliasing.</summary>
    public ulong SavedBytes => LogicalBytes > PhysicalBytes ? LogicalBytes - PhysicalBytes : 0;
}
