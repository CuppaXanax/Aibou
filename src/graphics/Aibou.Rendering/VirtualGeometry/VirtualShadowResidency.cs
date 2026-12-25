namespace Aibou.Rendering.VirtualGeometry;

/// <summary>Identifies the source used to answer a directional shadow visibility query.</summary>
public enum VirtualShadowResidency
{
    /// <summary>The query was answered by the coarse fallback map.</summary>
    CoarseFallback,
    /// <summary>The query was answered by its resident fine tile.</summary>
    Resident,
    /// <summary>The position is outside the directional shadow projection.</summary>
    OutsideShadow
}
