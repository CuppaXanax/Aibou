using System.Numerics;

namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>Terrain callbacks and global tile coordinates used during one deterministic graph evaluation.</summary>
public readonly struct PCGTileContext
{
    /// <summary>Creates a global tile sampling context.</summary>
    /// <param name="x">Global tile minimum X.</param>
    /// <param name="z">Global tile minimum Z.</param>
    /// <param name="size">Tile edge length.</param>
    /// <param name="height">Global height sampler.</param>
    /// <param name="normal">Optional global normal sampler.</param>
    /// <param name="biomes">Optional global biome-weight sampler.</param>
    /// <param name="waterDepth">Optional global water-depth sampler.</param>
    /// <param name="renderTranslation">Tile-local-to-render-origin translation.</param>
    public PCGTileContext(
        double x,
        double z,
        float size,
        Func<double, double, float> height,
        Func<double, double, Vector3>? normal = null,
        Func<double, double, TerrainBiomeWeights>? biomes = null,
        Func<double, double, float>? waterDepth = null,
        Vector3 renderTranslation = default)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Tile coordinates must be finite.");
        }

        if (!float.IsFinite(size) || size <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Tile size must be finite and positive.");
        }

        X = x;
        Z = z;
        Size = size;
        Height = height ?? throw new ArgumentNullException(nameof(height));
        Normal = normal;
        Biomes = biomes;
        WaterDepth = waterDepth;
        RenderTranslation = renderTranslation;
    }

    /// <summary>Global minimum X coordinate.</summary>
    public double X { get; }
    /// <summary>Global minimum Z coordinate.</summary>
    public double Z { get; }
    /// <summary>Tile edge length.</summary>
    public float Size { get; }
    /// <summary>Global height sampler.</summary>
    public Func<double, double, float> Height { get; }
    /// <summary>Optional global normal sampler.</summary>
    public Func<double, double, Vector3>? Normal { get; }
    /// <summary>Optional global biome-weight sampler.</summary>
    public Func<double, double, TerrainBiomeWeights>? Biomes { get; }
    /// <summary>Optional global water-depth sampler.</summary>
    public Func<double, double, float>? WaterDepth { get; }
    /// <summary>Tile-local-to-render-origin translation supplied by a tile stream.</summary>
    public Vector3 RenderTranslation { get; }

    internal PCGPoint SamplePoint(double x, double z, uint seed)
    {
        float height = OutdoorTerrain.SampleHeight(Height, x, z);
        Vector3 normal;
        if (Normal is not null)
        {
            Vector3 sampled = Normal(x, z);
            float lengthSquared = sampled.LengthSquared();
            normal = float.IsFinite(lengthSquared) && lengthSquared > 1e-12f
                ? sampled / MathF.Sqrt(lengthSquared)
                : Vector3.UnitY;
        }
        else
        {
            double step = Math.Max(Size / 1024d, 0.01d);
            double dx = (Height(x + step, z) - Height(x - step, z)) / (2d * step);
            double dz = (Height(x, z + step) - Height(x, z - step)) / (2d * step);
            normal = OutdoorTerrain.Normalize(-dx, 1d, -dz);
        }

        TerrainBiomeWeights weights = Biomes?.Invoke(x, z) ?? TerrainBiomeWeights.Evaluate(
            1f - normal.Y, height, 0.5f, 0f);
        var point = new PCGPoint(
            new Vector3((float)(x - X), height, (float)(z - Z)),
            normal,
            Vector3.Zero,
            Vector3.One,
            1f,
            0f,
            weights.Layers,
            seed);
        point.SetWorldPosition(x, z);
        return point;
    }
}
