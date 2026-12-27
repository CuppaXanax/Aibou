using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Outdoors.Pcg;

namespace Aibou.Rendering.Outdoors;

/// <summary>Persistent terrain recipe. Keep captured rules and prototype meshes immutable.</summary>
public sealed class TerrainRecipe
{
    internal sealed record Species(AibouMesh Prototype, AssetHandle<AibouMaterial> Material,
        int Candidates, uint Seed, Func<TerrainSample, float> Density, float MinScale, float MaxScale, float Bend);

    private readonly Func<double, double, float> _height;
    private readonly AssetHandle<AibouMaterial> _ground;
    private readonly Func<TerrainSample, AssetHandle<AibouMaterial>>? _surface;
    private readonly Func<TerrainSample, TerrainBiomeWeights>? _biomes;
    private readonly Species[] _plants;

    /// <summary>Starts a landscape with a global height field and a fallback material.</summary>
    public TerrainRecipe(Func<double, double, float> height, AssetHandle<AibouMaterial> ground)
        : this(height, ground, null, [])
    {
        CheckMaterial(ground);
    }

    private TerrainRecipe(Func<double, double, float> height, AssetHandle<AibouMaterial> ground,
        Func<TerrainSample, AssetHandle<AibouMaterial>>? surface, Species[] plants,
        Func<TerrainSample, TerrainBiomeWeights>? biomes = null)
    {
        _height = height ?? throw new ArgumentNullException(nameof(height));
        _ground = ground;
        _surface = surface;
        _plants = plants;
        _biomes = biomes;
    }

    /// <summary>Composes an arbitrary global (X, Z, previous height) modifier, e.g. a river cut or terrace.</summary>
    public TerrainRecipe Shape(Func<double, double, float, float> modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        return new((x, z) => modifier(x, z, Height(x, z)), _ground, _surface, _plants, _biomes);
    }

    /// <summary>Carves a smooth channel following a global river or road spline.</summary>
    public TerrainRecipe CarveSpline(PcgSpline spline, float width, float depth, float bankFalloff = 0f)
    {
        ArgumentNullException.ThrowIfNull(spline);
        if (!float.IsFinite(width) || width <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (!float.IsFinite(depth) || depth < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(depth));
        }

        if (!float.IsFinite(bankFalloff) || bankFalloff < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(bankFalloff));
        }

        return Shape((x, z, height) =>
        {
            float distance = spline.Distance(x, z);
            float influence = bankFalloff == 0f
                ? (distance <= width ? 1f : 0f)
                : 1f - TerrainStamp.SmoothStep(width, width + bankFalloff, distance);
            return height - depth * influence;
        });
    }

    /// <summary>Composes a circular sculpt layer with a soft edge.</summary>
    public TerrainRecipe Stamp(TerrainStamp stamp)
    {
        ArgumentNullException.ThrowIfNull(stamp);
        Func<double, double, float> source = _height;
        return Shape((x, z, height) => stamp.Apply(x, z, height, source));
    }

    /// <summary>Sets shared biome/splat evaluation for terrain materials and procedural filters.</summary>
    public TerrainRecipe WithBiomes(Func<TerrainSample, TerrainBiomeWeights> evaluate)
    {
        ArgumentNullException.ThrowIfNull(evaluate);
        return new(_height, _ground, _surface, _plants, evaluate);
    }

    /// <summary>Paints triangles whose shared biome weights meet a layer threshold.</summary>
    public TerrainRecipe PaintBiome(AssetHandle<AibouMaterial> material, PcgLayerMask layers, float minimumWeight = 0.25f)
    {
        CheckMaterial(material);
        if (!float.IsFinite(minimumWeight) || minimumWeight < 0f || minimumWeight > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumWeight));
        }

        return new(_height, _ground,
            sample => BiomeWeight(sample, layers) >= minimumWeight
                ? material
                : _surface?.Invoke(sample) ?? _ground,
            _plants, _biomes);
    }

    /// <summary>Returns the combined weight for one or more biome layers at a terrain sample.</summary>
    public float BiomeWeight(TerrainSample sample, PcgLayerMask layers)
    {
        TerrainBiomeWeights weights = _biomes?.Invoke(sample) ??
            TerrainBiomeWeights.Evaluate(sample.Slope, sample.Height, 0.5f);
        float result = 0f;
        if ((layers & (PcgLayerMask.Grass | PcgLayerMask.Road)) != 0)
        {
            result += weights.Grass;
        }

        if ((layers & (PcgLayerMask.Tree | PcgLayerMask.Shrub)) != 0)
        {
            result += weights.Forest;
        }

        if ((layers & PcgLayerMask.Rock) != 0)
        {
            result += weights.Rock;
        }

        if ((layers & PcgLayerMask.Sand) != 0)
        {
            result += weights.Sand;
        }

        if ((layers & (PcgLayerMask.Wetland | PcgLayerMask.River)) != 0)
        {
            result += weights.Wetland;
        }

        return Math.Clamp(result, 0f, 1f);
    }

    /// <summary>Samples the global height, normal, and normalized biome weights at an XZ position.</summary>
    public (TerrainSample Terrain, TerrainBiomeWeights Biomes) Sample(double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z))
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        float height = Height(x, z);
        double step = 0.01d;
        double dx = (Height(x + step, z) - Height(x - step, z)) / (2d * step);
        double dz = (Height(x, z + step) - Height(x, z - step)) / (2d * step);
        var sample = new TerrainSample(x, z, height, OutdoorTerrain.Normalize(-dx, 1d, -dz));
        TerrainBiomeWeights weights = _biomes?.Invoke(sample) ??
            TerrainBiomeWeights.Evaluate(sample.Slope, height, 0.5f);
        return (sample, weights);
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
        return new(_height, _ground, sample => where(sample) ? material : _surface?.Invoke(sample) ?? _ground, _plants, _biomes);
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
            new Species(prototype, material, candidates, seed, density, minScale, maxScale, bend)], _biomes);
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
