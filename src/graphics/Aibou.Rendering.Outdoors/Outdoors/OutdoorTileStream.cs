using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Rendering.Outdoors;

/// <summary>Keeps a square of outdoor tiles resident around the camera.</summary>
public sealed class OutdoorTileStream : IDisposable
{
    private readonly float _tileSize;
    private readonly int _radius;
    private readonly Func<long, long, Vector3, IDisposable> _load;
    private readonly Dictionary<(long X, long Z), IDisposable> _tiles = [];
    private readonly List<(long X, long Z)> _departures = [];
    private bool _disposed;

    /// <summary>Initializes a new tile stream.</summary>
    /// <param name="tileSize">The width and depth of each tile in world units.</param>
    /// <param name="radius">The number of tiles to retain from the center tile in each direction.</param>
    /// <param name="load">Loads a tile by global tile indices and local-space translation.</param>
    public OutdoorTileStream(float tileSize, int radius, Func<long, long, Vector3, IDisposable> load)
    {
        if (!float.IsFinite(tileSize) || tileSize <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(tileSize));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(radius);

        _tileSize = tileSize;
        _radius = radius;
        _load = load ?? throw new ArgumentNullException(nameof(load));
    }

    /// <summary>Gets the number of currently resident tiles.</summary>
    public int ResidentCount => _tiles.Count;

    /// <summary>Updates the resident square for the camera's current local position and origin.</summary>
    public void Update(Vector3 localCamera, WorldOrigin origin)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        double globalX = origin.X + localCamera.X;
        double globalZ = origin.Z + localCamera.Z;
        long centerX = GetTileIndex(globalX, _tileSize);
        long centerZ = GetTileIndex(globalZ, _tileSize);
        if (centerX < long.MinValue + _radius || centerX > long.MaxValue - _radius ||
            centerZ < long.MinValue + _radius || centerZ > long.MaxValue - _radius)
        {
            throw new ArgumentOutOfRangeException(nameof(localCamera), "The camera's tile range exceeds signed 64-bit indices.");
        }

        long minX = centerX - _radius;
        long maxX = centerX + _radius;
        long minZ = centerZ - _radius;
        long maxZ = centerZ + _radius;

        _departures.Clear();
        foreach ((long X, long Z) key in _tiles.Keys)
        {
            if (key.X < minX || key.X > maxX || key.Z < minZ || key.Z > maxZ)
            {
                _departures.Add(key);
            }
        }

        foreach ((long X, long Z) key in _departures)
        {
            if (_tiles.Remove(key, out IDisposable? tile))
            {
                tile.Dispose();
            }
        }

        double tileSize = _tileSize;
        for (long x = minX; ; x++)
        {
            for (long z = minZ; ; z++)
            {
                if (!_tiles.ContainsKey((x, z)))
                {
                    Vector3 translation = new(
                        (float)(x * tileSize - origin.X),
                        (float)-origin.Y,
                        (float)(z * tileSize - origin.Z));
                    _tiles.Add((x, z), _load(x, z, translation));
                }

                if (z == maxZ)
                {
                    break;
                }
            }

            if (x == maxX)
            {
                break;
            }
        }
    }

    /// <summary>Disposes all resident tiles.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (IDisposable tile in _tiles.Values)
        {
            tile.Dispose();
        }

        _tiles.Clear();
        _departures.Clear();
    }

    private static long GetTileIndex(double globalCoordinate, float tileSize)
    {
        double index = System.Math.Floor(globalCoordinate / tileSize);
        if (!double.IsFinite(index) || index < -9_223_372_036_854_775_808d || index >= 9_223_372_036_854_775_808d)
        {
            throw new ArgumentOutOfRangeException(nameof(globalCoordinate), "The camera's tile index exceeds signed 64-bit indices.");
        }

        return (long)index;
    }
}
