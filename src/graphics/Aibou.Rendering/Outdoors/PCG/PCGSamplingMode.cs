namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>Terrain candidate placement strategy.</summary>
public enum PCGSamplingMode
{
    /// <summary>Place one candidate at each cell center.</summary>
    Grid,
    /// <summary>Place one deterministically jittered candidate per cell.</summary>
    Jittered
}
