namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>Terrain candidate placement strategy.</summary>
public enum PcgSamplingMode
{
    /// <summary>Place one candidate at each cell center.</summary>
    Grid,
    /// <summary>Place one deterministically jittered candidate per cell.</summary>
    Jittered
}
