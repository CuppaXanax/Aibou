using System.Numerics;

namespace Aibou.Rendering.Outdoors;

/// <summary>Global, LOD-independent input to author-defined biome and density functions.</summary>
public readonly record struct TerrainSample(double X, double Z, float Height, Vector3 Normal)
{
    /// <summary>Zero on horizontal ground, approaching one on cliffs.</summary>
    public float Slope => 1 - Normal.Y;
}
