using System.Numerics;

namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>A deterministic tile-local procedural placement with biome and exclusion metadata.</summary>
public struct PCGPoint
{
    private Vector3 _position;
    private double _worldX;
    private double _worldZ;
    private bool _hasWorldPosition;

    /// <summary>Creates a procedural placement with its transform, density, bounds, layers, and stable seed.</summary>
    public PCGPoint(Vector3 position, Vector3 normal, Vector3 rotation, Vector3 scale, float density,
        float boundsRadius, PCGLayerMask layers, uint seed)
    {
        _position = position;
        _worldX = 0d;
        _worldZ = 0d;
        _hasWorldPosition = false;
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
    public Vector3 Position
    {
        readonly get => _position;
        set
        {
            if (_hasWorldPosition)
            {
                _worldX += value.X - _position.X;
                _worldZ += value.Z - _position.Z;
            }
            _position = value;
        }
    }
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
    public PCGLayerMask Layers { get; set; }
    /// <summary>Stable per-point seed.</summary>
    public uint Seed { get; set; }
    /// <summary>Last sampled signed distance field, when an exclusion operator provides one.</summary>
    public float DistanceField { get; set; }

    internal readonly double WorldX => _worldX;
    internal readonly double WorldZ => _worldZ;
    internal readonly bool HasWorldPosition => _hasWorldPosition;

    internal void SetWorldPosition(double x, double z)
    {
        _worldX = x;
        _worldZ = z;
        _hasWorldPosition = true;
    }
}
