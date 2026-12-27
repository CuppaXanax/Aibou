using Aibou.Rendering.Outdoors.Pcg;

namespace Aibou.Rendering.Outdoors;

/// <summary>Mutable ordered height layers with tile invalidation for cached terrain meshes.</summary>
public sealed class TerrainLayerStack
{
    private readonly List<Func<double, double, float, float>> _layers = [];
    private readonly Func<double, double, float> _baseHeight;

    /// <summary>Creates an ordered stack of modifiers over a global base heightfield.</summary>
    public TerrainLayerStack(Func<double, double, float> baseHeight, float tileSize)
    {
        _baseHeight = baseHeight ?? throw new ArgumentNullException(nameof(baseHeight));
        if (!float.IsFinite(tileSize) || tileSize <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(tileSize));
        }

        TileSize = tileSize;
    }

    /// <summary>Tile edge length used for dirtied-tile notifications.</summary>
    public float TileSize { get; }
    /// <summary>Revision incremented whenever a layer is added.</summary>
    public int Revision { get; private set; }
    /// <summary>Raised for global tile coordinates affected by a newly added modifier.</summary>
    public event Action<long, long>? TileDirtied;

    /// <summary>Adds a circular sculpt operation.</summary>
    public TerrainLayerStack AddStamp(TerrainStamp stamp)
    {
        ArgumentNullException.ThrowIfNull(stamp);
        _layers.Add((x, z, height) => stamp.Apply(x, z, height, _baseHeight));
        Invalidate(stamp.X - stamp.Radius, stamp.Z - stamp.Radius,
            stamp.X + stamp.Radius, stamp.Z + stamp.Radius);
        return this;
    }

    /// <summary>Adds a spline-aligned river or road channel.</summary>
    public TerrainLayerStack CarveSpline(PcgSpline spline, float width, float depth, float bankFalloff = 0f)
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

        _layers.Add((x, z, height) =>
        {
            float distance = spline.Distance(x, z);
            float influence = bankFalloff == 0f
                ? (distance <= width ? 1f : 0f)
                : 1f - TerrainStamp.SmoothStep(width, width + bankFalloff, distance);
            return height - depth * influence;
        });
        Invalidate(spline.BoundsMinX - width - bankFalloff, spline.BoundsMinZ - width - bankFalloff,
            spline.BoundsMaxX + width + bankFalloff, spline.BoundsMaxZ + width + bankFalloff);
        return this;
    }

    /// <summary>Evaluates the base height and all ordered layers.</summary>
    public float Height(double x, double z)
    {
        float value = OutdoorTerrain.SampleHeight(_baseHeight, x, z);
        foreach (Func<double, double, float, float> layer in _layers)
        {
            value = layer(x, z, value);
            if (!float.IsFinite(value))
            {
                throw new InvalidOperationException("A terrain layer returned a non-finite height.");
            }
        }
        return value;
    }

    private void Invalidate(double minX, double minZ, double maxX, double maxZ)
    {
        Revision = checked(Revision + 1);
        long x0 = checked((long)Math.Floor(minX / TileSize) - 1);
        long z0 = checked((long)Math.Floor(minZ / TileSize) - 1);
        long x1 = checked((long)Math.Floor(maxX / TileSize) + 1);
        long z1 = checked((long)Math.Floor(maxZ / TileSize) + 1);
        for (long x = x0; ; x++)
        {
            for (long z = z0; ; z++)
            {
                TileDirtied?.Invoke(x, z);
                if (z == z1)
                {
                    break;
                }
            }
            if (x == x1)
            {
                break;
            }
        }
    }
}
