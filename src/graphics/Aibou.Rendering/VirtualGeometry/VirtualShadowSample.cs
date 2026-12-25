namespace Aibou.Rendering.VirtualGeometry;

/// <summary>Contains the result of a directional shadow visibility query.</summary>
public readonly record struct VirtualShadowSample(
    bool IsVisible,
    VirtualShadowResidency Residency,
    float ReceiverDepth,
    float OccluderDepth,
    VirtualShadowTileKey Tile)
{
    /// <summary>Gets whether this sample used a resident fine tile.</summary>
    public bool IsResident => Residency == VirtualShadowResidency.Resident;
    /// <summary>Gets whether this sample used the coarse fallback map.</summary>
    public bool IsCoarseFallback => Residency == VirtualShadowResidency.CoarseFallback;
}
