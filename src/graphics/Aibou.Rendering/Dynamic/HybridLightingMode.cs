namespace Aibou.Rendering.Dynamic;

/// <summary>1080p presentation contracts. Frame times are targets, not throughput guarantees.</summary>
public enum HybridLightingMode
{
    /// <summary>Temporal reconstruction with the smallest transport budget.</summary>
    Performance,
    /// <summary>Temporal reconstruction with a larger transport budget.</summary>
    Quality,
    /// <summary>Native rasterization with reduced-resolution indirect lighting.</summary>
    Native,
    /// <summary>Native rasterization and transport, up to four indirect segments.</summary>
    Cinematic
}
