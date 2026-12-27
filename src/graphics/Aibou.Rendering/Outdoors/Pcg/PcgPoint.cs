using System.Numerics;

namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>A deterministic tile-local procedural placement with biome and exclusion metadata.</summary>
public struct PcgPoint
{
    /// <summary>Creates a procedural placement with its transform, density, bounds, layers, and stable seed.</summary>
    public PcgPoint(Vector3 position, Vector3 normal, Vector3 rotation, Vector3 scale, float density,
        float boundsRadius, PcgLayerMask layers, uint seed)
    {
        Position = position;
        Normal = normal;
        Rotation = rotation;
        Scale = scale;
        Density = density;
        BoundsRadius = boundsRadius;
        Layers = layers;
        Seed = seed;
        DistanceField = float.PositiveInfinity;
    }

    /// <summary>Tile-local XZ position and sampled terrain height.</summary>
    public Vector3 Position { get; set; }
    /// <summary>Terrain surface normal.</summary>
    public Vector3 Normal { get; set; }
    /// <summary>Euler rotation in radians.</summary>
    public Vector3 Rotation { get; set; }
    /// <summary>Nonuniform instance scale.</summary>
    public Vector3 Scale { get; set; }
    /// <summary>Accepted probability or retained placement density.</summary>
    public float Density { get; set; }
    /// <summary>Approximate bounds radius used by overlap and difference operators.</summary>
    public float BoundsRadius { get; set; }
    /// <summary>Biome or authored layer membership.</summary>
    public PcgLayerMask Layers { get; set; }
    /// <summary>Stable per-point seed.</summary>
    public uint Seed { get; set; }
    /// <summary>Last sampled signed distance field, when an exclusion operator provides one.</summary>
    public float DistanceField { get; set; }
}
