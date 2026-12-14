using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aibou.Networking;

/// <summary>
/// Provides an allocation-free, unbounded uniform 2D XZ spatial hash grid using flat intrusive linked-list arrays (<c>cellHead[]</c>, <c>next[]</c>, <c>prev[]</c>) with a configurable power-of-two bucket count and O(moved) cell updates.
/// </summary>
public sealed class SpatialInterestGrid
{
    /// <summary>
    /// The default number of hash buckets (2^16 = 65,536).
    /// </summary>
    public const int DefaultBucketCount = 1 << 16;

    /// <summary>
    /// The minimum supported number of hash buckets (16).
    /// </summary>
    public const int MinBucketCount = 16;

    private readonly int _bucketMask;
    private readonly float _invCellSize;
    private readonly int[] _cellHead;
    private readonly int[] _next;
    private readonly int[] _prev;
    private readonly int[] _objectBucket;
    private readonly int[] _objectCellX;
    private readonly int[] _objectCellZ;
    private readonly float[] _posX;
    private readonly float[] _posZ;
    private readonly bool[] _present;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpatialInterestGrid"/> class.
    /// </summary>
    /// <param name="maxObjects">The maximum number of indexed objects supported.</param>
    /// <param name="cellSize">The uniform XZ cell edge length in world units. Defaults to 64 meters.</param>
    /// <param name="bucketCount">The hash bucket table size (clamped to at least <see cref="MinBucketCount"/> and rounded up to the next power of two). Defaults to <see cref="DefaultBucketCount"/> (65,536).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxObjects"/>, <paramref name="cellSize"/>, or <paramref name="bucketCount"/> is invalid.</exception>
    public SpatialInterestGrid(int maxObjects, float cellSize = 64f, int bucketCount = DefaultBucketCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxObjects);
        if (cellSize <= 0f || !float.IsFinite(cellSize))
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize), "cellSize must be finite and positive.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bucketCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bucketCount, 1 << 26);

        int effectiveBuckets = (int)BitOperations.RoundUpToPowerOf2((uint)System.Math.Max(MinBucketCount, bucketCount));
        BucketCount = effectiveBuckets;
        _bucketMask = effectiveBuckets - 1;

        MaxObjects = maxObjects;
        CellSize = cellSize;
        _invCellSize = 1f / cellSize;

        _cellHead = new int[effectiveBuckets];
        Array.Fill(_cellHead, -1);

        _next = new int[maxObjects];
        _prev = new int[maxObjects];
        _objectBucket = new int[maxObjects];
        Array.Fill(_next, -1);
        Array.Fill(_prev, -1);
        Array.Fill(_objectBucket, -1);

        _objectCellX = new int[maxObjects];
        _objectCellZ = new int[maxObjects];
        _posX = new float[maxObjects];
        _posZ = new float[maxObjects];
        _present = new bool[maxObjects];
    }

    /// <summary>
    /// Gets the number of power-of-two hash buckets allocated by this grid.
    /// </summary>
    public int BucketCount { get; }

    /// <summary>
    /// Gets the maximum number of indexed objects supported by this grid.
    /// </summary>
    public int MaxObjects { get; }

    /// <summary>
    /// Gets the uniform XZ cell size in world units.
    /// </summary>
    public float CellSize { get; }

    /// <summary>
    /// Gets the number of objects currently inserted in the grid.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Inserts or updates the XZ position of <paramref name="objectIndex"/>.
    /// Relinks hash buckets only when the object crosses into a new cell (O(moved) updates, 0 B allocated).
    /// </summary>
    /// <param name="objectIndex">The zero-based object index in <c>[0, MaxObjects)</c>.</param>
    /// <param name="x">The world X coordinate.</param>
    /// <param name="z">The world Z coordinate.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void UpdatePosition(int objectIndex, float x, float z)
    {
        if ((uint)objectIndex >= (uint)MaxObjects)
        {
            throw new ArgumentOutOfRangeException(nameof(objectIndex));
        }

        _posX[objectIndex] = x;
        _posZ[objectIndex] = z;

        int cx = (int)MathF.Floor(x * _invCellSize);
        int cz = (int)MathF.Floor(z * _invCellSize);

        if (_present[objectIndex])
        {
            if (_objectCellX[objectIndex] == cx && _objectCellZ[objectIndex] == cz)
            {
                return;
            }

            Unlink(objectIndex);
        }
        else
        {
            _present[objectIndex] = true;
            Count++;
        }

        int bucket = HashCell(cx, cz);
        _objectCellX[objectIndex] = cx;
        _objectCellZ[objectIndex] = cz;
        _objectBucket[objectIndex] = bucket;

        int head = _cellHead[bucket];
        _prev[objectIndex] = -1;
        _next[objectIndex] = head;
        if (head >= 0)
        {
            _prev[head] = objectIndex;
        }

        _cellHead[bucket] = objectIndex;
    }

    /// <summary>
    /// Removes <paramref name="objectIndex"/> from the grid if present.
    /// </summary>
    /// <param name="objectIndex">The zero-based object index to remove.</param>
    public void Remove(int objectIndex)
    {
        if ((uint)objectIndex >= (uint)MaxObjects || !_present[objectIndex])
        {
            return;
        }

        Unlink(objectIndex);
        _present[objectIndex] = false;
        _objectBucket[objectIndex] = -1;
        Count--;
    }

    /// <summary>
    /// Attempts to retrieve the stored XZ position of <paramref name="objectIndex"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetPosition(int objectIndex, out float x, out float z)
    {
        if ((uint)objectIndex < (uint)MaxObjects && _present[objectIndex])
        {
            x = _posX[objectIndex];
            z = _posZ[objectIndex];
            return true;
        }

        x = 0f;
        z = 0f;
        return false;
    }

    /// <summary>
    /// Queries all objects whose XZ position lies within <paramref name="radius"/> of (<paramref name="x"/>, <paramref name="z"/>), writing matching object indices into <paramref name="results"/> without allocating.
    /// </summary>
    /// <param name="x">The query center X coordinate.</param>
    /// <param name="z">The query center Z coordinate.</param>
    /// <param name="radius">The inclusive query radius in world units.</param>
    /// <param name="results">The destination span receiving matching object indices.</param>
    /// <returns>The number of matching object indices written to <paramref name="results"/>.</returns>
    public int QueryRadius(float x, float z, float radius, Span<int> results)
    {
        if (radius < 0f || !float.IsFinite(radius) || results.IsEmpty || Count == 0)
        {
            return 0;
        }

        const long MaxSpan = 256;
        double dMinCx = Math.Floor(((double)x - radius) * _invCellSize);
        double dMaxCx = Math.Floor(((double)x + radius) * _invCellSize);
        double dMinCz = Math.Floor(((double)z - radius) * _invCellSize);
        double dMaxCz = Math.Floor(((double)z + radius) * _invCellSize);

        long centerCx = (long)Math.Clamp(Math.Floor((double)x * _invCellSize), int.MinValue + MaxSpan, int.MaxValue - MaxSpan);
        long centerCz = (long)Math.Clamp(Math.Floor((double)z * _invCellSize), int.MinValue + MaxSpan, int.MaxValue - MaxSpan);

        long minCxL = (long)Math.Clamp(dMinCx, centerCx - (MaxSpan / 2), centerCx + (MaxSpan / 2));
        long maxCxL = (long)Math.Clamp(dMaxCx, centerCx - (MaxSpan / 2), centerCx + (MaxSpan / 2));
        long minCzL = (long)Math.Clamp(dMinCz, centerCz - (MaxSpan / 2), centerCz + (MaxSpan / 2));
        long maxCzL = (long)Math.Clamp(dMaxCz, centerCz - (MaxSpan / 2), centerCz + (MaxSpan / 2));

        int minCx = (int)minCxL;
        int maxCx = (int)maxCxL;
        int minCz = (int)minCzL;
        int maxCz = (int)maxCzL;

        float radiusSq = radius * radius;
        int written = 0;
        int maxResults = results.Length;

        for (int cz = minCz; cz <= maxCz; cz++)
        {
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                int bucket = HashCell(cx, cz);
                int obj = _cellHead[bucket];
                while (obj >= 0)
                {
                    if (_objectCellX[obj] == cx && _objectCellZ[obj] == cz)
                    {
                        float dx = _posX[obj] - x;
                        float dz = _posZ[obj] - z;
                        if ((dx * dx) + (dz * dz) <= radiusSq)
                        {
                            results[written++] = obj;
                            if (written == maxResults)
                            {
                                return written;
                            }
                        }
                    }

                    obj = _next[obj];
                }
            }
        }

        return written;
    }

    /// <summary>
    /// Removes all objects from the grid.
    /// </summary>
    public void Clear()
    {
        if (Count == 0)
        {
            return;
        }

        for (int i = 0; i < MaxObjects; i++)
        {
            if (_present[i])
            {
                int bucket = _objectBucket[i];
                if (bucket >= 0)
                {
                    _cellHead[bucket] = -1;
                }

                _present[i] = false;
                _next[i] = -1;
                _prev[i] = -1;
                _objectBucket[i] = -1;
            }
        }

        Count = 0;
    }

    /// <summary>
    /// Shifts all tracked object XZ positions by (<paramref name="deltaX"/>, <paramref name="deltaZ"/>) and re-buckets moved objects with zero allocations.
    /// </summary>
    public void ShiftOrigin(float deltaX, float deltaZ)
    {
        if ((deltaX == 0f && deltaZ == 0f) || Count == 0)
        {
            return;
        }

        for (int i = 0; i < MaxObjects; i++)
        {
            if (_present[i])
            {
                UpdatePosition(i, _posX[i] + deltaX, _posZ[i] + deltaZ);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Unlink(int objectIndex)
    {
        int prev = _prev[objectIndex];
        int next = _next[objectIndex];
        if (prev >= 0)
        {
            _next[prev] = next;
        }
        else
        {
            int bucket = _objectBucket[objectIndex];
            if (bucket >= 0)
            {
                _cellHead[bucket] = next;
            }
        }

        if (next >= 0)
        {
            _prev[next] = prev;
        }

        _prev[objectIndex] = -1;
        _next[objectIndex] = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int HashCell(int cx, int cz) =>
        unchecked(((cx * 73856093) ^ (cz * 19349663)) & _bucketMask);
}
