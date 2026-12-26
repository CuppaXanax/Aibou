using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Outdoors;

/// <summary>Persistent terrain recipe. Keep captured rules and prototype meshes immutable.</summary>
public sealed class TerrainRecipe
{
    internal sealed record Species(AibouMesh Prototype, AssetHandle<AibouMaterial> Material,
        int Candidates, uint Seed, Func<TerrainSample, float> Density, float MinScale, float MaxScale, float Bend);

    private readonly Func<double, double, float> _height;
    private readonly AssetHandle<AibouMaterial> _ground;
    private readonly Func<TerrainSample, AssetHandle<AibouMaterial>>? _surface;
    private readonly Species[] _plants;

    /// <summary>Starts a landscape with a global height field and a fallback material.</summary>
    public TerrainRecipe(Func<double, double, float> height, AssetHandle<AibouMaterial> ground)
        : this(height, ground, null, [])
    {
        CheckMaterial(ground);
    }

    private TerrainRecipe(Func<double, double, float> height, AssetHandle<AibouMaterial> ground,
        Func<TerrainSample, AssetHandle<AibouMaterial>>? surface, Species[] plants)
    {
        _height = height ?? throw new ArgumentNullException(nameof(height));
        _ground = ground;
        _surface = surface;
        _plants = plants;
    }

    /// <summary>Composes an arbitrary global (X, Z, previous height) modifier, e.g. a river cut or terrace.</summary>
    public TerrainRecipe Shape(Func<double, double, float, float> modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        return new((x, z) => modifier(x, z, Height(x, z)), _ground, _surface, _plants);
    }

    /// <summary>Adds a smooth seeded value-noise octave. Chain octaves for multiscale relief.</summary>
    public TerrainRecipe Noise(double wavelength, float amplitude, uint seed)
    {
        if (!double.IsFinite(wavelength) || wavelength <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(wavelength));
        }
        if (!float.IsFinite(amplitude))
        {
            throw new ArgumentOutOfRangeException(nameof(amplitude));
        }
        return Shape((x, z, h) => h + amplitude * ValueNoise(x / wavelength, z / wavelength, seed));
    }

    /// <summary>Overrides the surface material at matching triangle centroids. Last match wins.</summary>
    public TerrainRecipe Paint(AssetHandle<AibouMaterial> material, Func<TerrainSample, bool> where)
    {
        CheckMaterial(material);
        ArgumentNullException.ThrowIfNull(where);
        return new(_height, _ground, sample => where(sample) ? material : _surface?.Invoke(sample) ?? _ground, _plants);
    }

    /// <summary>Scatters a static triangle prototype rooted at zero. Density is an acceptance probability;
    /// bend is the wind displacement per unit height. Candidates halve at each coarser LOD.</summary>
    public TerrainRecipe Scatter(AibouMesh prototype, AssetHandle<AibouMaterial> material,
        int candidates, uint seed, Func<TerrainSample, float> density,
        float minScale = 1, float maxScale = 1, float bend = 0)
    {
        ArgumentNullException.ThrowIfNull(prototype);
        ArgumentNullException.ThrowIfNull(density);
        CheckMaterial(material);
        if (prototype.Vertices.Length == 0 || prototype.Indices.Length == 0 ||
            prototype.Indices.Length % 3 != 0 || prototype.Indices.Any(i => i >= prototype.Vertices.Length) ||
            prototype.Lods.Length > 1 || prototype.MorphTargets.Length > 0 || prototype.SkinInfluences.Length > 0)
        {
            throw new ArgumentException("Expected a static single-LOD triangle mesh.", nameof(prototype));
        }
        if (candidates < 0 || candidates > int.MaxValue / Math.Max(prototype.Vertices.Length, prototype.Indices.Length))
        {
            throw new ArgumentOutOfRangeException(nameof(candidates));
        }
        if (!(minScale > 0 && minScale <= maxScale && float.IsFinite(maxScale)))
        {
            throw new ArgumentOutOfRangeException(nameof(minScale));
        }
        if (!float.IsFinite(bend) || bend < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bend));
        }
        return new(_height, _ground, _surface, [.. _plants,
            new Species(prototype, material, candidates, seed, density, minScale, maxScale, bend)]);
    }

    /// <summary>Evaluates the composed height field at global coordinates.</summary>
    public float Height(double x, double z) => OutdoorTerrain.SampleHeight(_height, x, z);

    /// <summary>Builds one independent tile at global tile indices. Segments must be a power of two.</summary>
    public IReadOnlyList<TerrainBatch> BuildTile(long x, long z, int size, int segments, int lod)
    {
        ValidateGrid(size, segments, lod);
        double limit = (1L << 52) / segments - 1;
        if (Math.Abs((double)x) > limit || Math.Abs((double)z) > limit)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "Global coordinates exceed sample precision.");
        }
        return new TerrainMesher(this, x, z, size, segments, lod).Build(_ground, _surface, _plants);
    }

    internal static void ValidateGrid(int size, int segments, int lod)
    {
        if (size <= 0 || size > 1 << 24)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }
        if (!BitOperations.IsPow2(segments) || segments > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(segments));
        }
        if (lod < 0 || lod > BitOperations.Log2((uint)segments))
        {
            throw new ArgumentOutOfRangeException(nameof(lod));
        }
    }

    private static void CheckMaterial(AssetHandle<AibouMaterial> material)
    {
        if (!material.IsValid)
        {
            throw new ArgumentException("Expected a registered material.", nameof(material));
        }
    }

    private static float ValueNoise(double x, double z, uint seed)
    {
        float Corner(double u, double v) =>
            new OutdoorFoliage.RandomStream(OutdoorFoliage.SeedFor(u + 0d, v + 0d, seed)).NextFloat() * 2 - 1;
        static float Smooth(float t) => t * t * (3 - 2 * t);
        double a = Math.Floor(x), b = Math.Floor(z);
        float tx = Smooth((float)(x - a)), tz = Smooth((float)(z - b));
        return float.Lerp(float.Lerp(Corner(a, b), Corner(a + 1, b), tx),
            float.Lerp(Corner(a, b + 1), Corner(a + 1, b + 1), tx), tz);
    }
}
