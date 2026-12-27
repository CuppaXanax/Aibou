using System.Buffers;
using System.Numerics;

namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>Composable deterministic point-cloud graph. Build once and reuse with pooled point buffers.</summary>
public sealed class PCGGraph
{
    private delegate void Stage(PCGPointBuffer points, PCGTileContext tile, uint seed);
    private delegate bool PointFilter(ref PCGPoint point);
    private readonly List<Stage> _stages = [];
    private float _maximumSampleBoundsRadius;
    private float _pruneMargin;

    /// <summary>Creates an immutable-seed graph builder.</summary>
    public PCGGraph(uint seed) => Seed = seed;
    /// <summary>Graph seed used to derive stable tile and point seeds.</summary>
    public uint Seed { get; }

    /// <summary>Adds regular or jittered heightfield sampling with optional candidate density and bounds.</summary>
    public PCGGraph SampleTerrain(float spacing, PCGSamplingMode mode = PCGSamplingMode.Jittered,
        float density = 1f, float boundsRadius = 0f)
    {
        if (!float.IsFinite(spacing) || spacing <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(spacing));
        }

        if (!float.IsFinite(density) || density < 0f || density > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(density));
        }

        if (!float.IsFinite(boundsRadius) || boundsRadius < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(boundsRadius));
        }

        _maximumSampleBoundsRadius = Math.Max(_maximumSampleBoundsRadius, boundsRadius);
        _stages.Add((points, tile, seed) =>
        {
            double maxX = tile.X + tile.Size;
            double maxZ = tile.Z + tile.Size;
            long minCellX = checked((long)Math.Floor(tile.X / spacing));
            long minCellZ = checked((long)Math.Floor(tile.Z / spacing));
            long maxCellX = checked((long)Math.Floor(maxX / spacing));
            long maxCellZ = checked((long)Math.Floor(maxZ / spacing));
            long sideX = checked(maxCellX - minCellX + 1);
            long sideZ = checked(maxCellZ - minCellZ + 1);
            long candidateCapacity = checked(sideX * sideZ);
            points.EnsureCapacity(checked(points.Count +
                checked((int)Math.Min(candidateCapacity, int.MaxValue))));
            for (long iz = minCellZ; iz <= maxCellZ; iz++)
            {
                for (long ix = minCellX; ix <= maxCellX; ix++)
                {
                    uint pointSeed = unchecked((uint)OutdoorFoliage.SeedFor(
                        ix * (double)spacing, iz * (double)spacing, seed));
                    float jx = mode == PCGSamplingMode.Jittered ? Unit(pointSeed) : 0.5f;
                    float jz = mode == PCGSamplingMode.Jittered ? Unit(Hash(pointSeed, 17, 31)) : 0.5f;
                    float accept = Unit(Hash(pointSeed, 43, 71));
                    if (accept >= density)
                    {
                        continue;
                    }

                    double px = ix * (double)spacing + jx * spacing;
                    double pz = iz * (double)spacing + jz * spacing;
                    if (px < tile.X || px >= maxX || pz < tile.Z || pz >= maxZ)
                    {
                        continue;
                    }

                    PCGPoint point = tile.SamplePoint(px, pz, pointSeed);
                    point.Density = density;
                    point.BoundsRadius = boundsRadius;
                    points.WritableSpan[points.Count++] = point;
                }
            }
        });
        return this;
    }

    /// <summary>Adds samples along a polyline or Catmull-Rom spline inside this tile.</summary>
    public PCGGraph SampleSpline(PCGSpline spline, float spacing, PCGLayerMask layers = PCGLayerMask.Road,
        float boundsRadius = 0f)
    {
        ArgumentNullException.ThrowIfNull(spline);
        if (!float.IsFinite(spacing) || spacing <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(spacing));
        }

        if (!float.IsFinite(boundsRadius) || boundsRadius < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(boundsRadius));
        }

        _maximumSampleBoundsRadius = Math.Max(_maximumSampleBoundsRadius, boundsRadius);
        _stages.Add((points, tile, seed) =>
        {
            int count = Math.Max(1, (int)Math.Ceiling(spline.Length / spacing));
            points.EnsureCapacity(checked(points.Count + count + 1));
            for (int i = 0; i <= count; i++)
            {
                Vector3 location = spline.Sample(spline.Length * i / count);
                if (location.X < tile.X || location.X >= tile.X + tile.Size ||
                    location.Z < tile.Z || location.Z >= tile.Z + tile.Size)
                {
                    continue;
                }

                uint pointSeed = unchecked((uint)OutdoorFoliage.SeedFor(location.X, location.Z, seed ^ (uint)i));
                PCGPoint point = tile.SamplePoint(location.X, location.Z, pointSeed);
                Vector3 position = point.Position;
                position.Y = location.Y;
                point.Position = position;
                point.Layers = layers;
                point.BoundsRadius = boundsRadius;
                points.WritableSpan[points.Count++] = point;
            }
        });
        return this;
    }

    /// <summary>Rejects points within a spline corridor and fades density across its outer falloff.</summary>
    public PCGGraph ExcludeSpline(PCGSpline spline, float radius, float falloff = 0f)
    {
        ArgumentNullException.ThrowIfNull(spline);
        if (!float.IsFinite(radius) || radius < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(radius));
        }

        if (!float.IsFinite(falloff) || falloff < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(falloff));
        }

        _stages.Add((points, tile, seed) =>
        {
            Filter(points, (ref PCGPoint point) =>
            {
                float distance = spline.Distance(tile.X + point.Position.X, tile.Z + point.Position.Z);
                point.DistanceField = distance - radius;
                if (distance <= radius)
                {
                    return false;
                }

                if (falloff > 0f)
                {
                    float t = Math.Clamp((distance - radius) / falloff, 0f, 1f);
                    float fade = t * t * (3f - 2f * t);
                    point.Density *= fade;
                    return Unit(Hash(point.Seed ^ seed, 23, 29)) < point.Density;
                }
                return true;
            });
        });
        return this;
    }

    /// <summary>Rejects submerged points and fades placement density across the shoreline.</summary>
    public PCGGraph ExcludeWater(float maxDepth = 0.05f, float shorelineFalloff = 0f)
    {
        if (!float.IsFinite(maxDepth) || !float.IsFinite(shorelineFalloff) || maxDepth < 0f || shorelineFalloff < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth));
        }

        _stages.Add((points, tile, seed) =>
        {
            if (tile.WaterDepth is null)
            {
                return;
            }

            Filter(points, (ref PCGPoint point) =>
            {
                float depth = tile.WaterDepth(tile.X + point.Position.X, tile.Z + point.Position.Z);
                point.DistanceField = depth - maxDepth;
                if (depth <= maxDepth)
                {
                    return true;
                }

                if (shorelineFalloff <= 0f || depth >= maxDepth + shorelineFalloff)
                {
                    return false;
                }

                float t = (depth - maxDepth) / shorelineFalloff;
                float fade = 1f - t * t * (3f - 2f * t);
                point.Density *= fade;
                return Unit(Hash(point.Seed ^ seed, 31, 37)) < point.Density;
            });
        });
        return this;
    }

    /// <summary>Retains points whose normalized terrain slope is in the inclusive range.</summary>
    public PCGGraph FilterBySlope(float minimum, float maximum)
    {
        ValidateInterval(minimum, maximum);
        _stages.Add((points, _, _) => Filter(points, (ref PCGPoint p) => 1f - p.Normal.Y >= minimum && 1f - p.Normal.Y <= maximum));
        return this;
    }

    /// <summary>Retains points whose sampled altitude is in the inclusive range.</summary>
    public PCGGraph FilterByAltitude(float minimum, float maximum)
    {
        ValidateInterval(minimum, maximum);
        _stages.Add((points, _, _) => Filter(points, (ref PCGPoint p) => p.Position.Y >= minimum && p.Position.Y <= maximum));
        return this;
    }

    /// <summary>Retains points having any requested biome layer.</summary>
    public PCGGraph FilterByBiome(PCGLayerMask layers)
    {
        _stages.Add((points, _, _) => Filter(points, (ref PCGPoint p) => (p.Layers & layers) != 0));
        return this;
    }

    /// <summary>Applies seeded world-space fractal gradient noise to point density and stable acceptance.</summary>
    public PCGGraph NoiseDensity(float frequency, float amplitude = 0.5f, int octaves = 4)
    {
        if (!float.IsFinite(frequency) || frequency <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(frequency));
        }

        if (!float.IsFinite(amplitude) || amplitude < 0f || amplitude > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(amplitude));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(octaves);
        _stages.Add((points, tile, seed) =>
        {
            Filter(points, (ref PCGPoint p) =>
            {
                double worldX = p.HasWorldPosition ? p.WorldX : tile.X + p.Position.X;
                double worldZ = p.HasWorldPosition ? p.WorldZ : tile.Z + p.Position.Z;
                float n = FractalNoise(worldX * frequency, worldZ * frequency, seed, octaves);
                p.Density *= Math.Clamp(1f - amplitude + (n * 0.5f + 0.5f) * amplitude * 2f, 0f, 1f);
                return Unit(Hash(p.Seed, 19, 97)) < p.Density;
            });
        });
        return this;
    }

    /// <summary>Deterministically removes nearby points using a spatial hash and optional bounds radii.</summary>
    public PCGGraph PruneOverlap(float minimumDistance, bool boundsAware = true)
    {
        if (!float.IsFinite(minimumDistance) || minimumDistance < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDistance));
        }

        float halo = boundsAware ? Math.Max(minimumDistance, _maximumSampleBoundsRadius * 2f) : minimumDistance;
        _pruneMargin = Math.Max(_pruneMargin, halo);
        _stages.Add((points, _, _) =>
        {
            points.Span.Sort(PCGPointSeedComparer.Instance);
            Prune(points, minimumDistance, boundsAware);
        });
        return this;
    }

    /// <summary>Removes points whose bounds overlap a higher-priority point buffer.</summary>
    public PCGGraph Difference(PCGPointBuffer higherPriority, float padding = 0f)
    {
        ArgumentNullException.ThrowIfNull(higherPriority);
        if (!float.IsFinite(padding) || padding < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(padding));
        }

        _stages.Add((points, _, _) => Filter(points, (ref PCGPoint point) =>
        {
            foreach (ref readonly PCGPoint blocker in higherPriority.Span)
            {
                float distance = Vector3.Distance(point.Position, blocker.Position);
                if (distance < point.BoundsRadius + blocker.BoundsRadius + padding)
                {
                    return false;
                }
            }
            return true;
        }));
        return this;
    }

    /// <summary>Applies normal alignment, deterministic rotational and scale jitter, and a normal offset.</summary>
    public PCGGraph TransformPoints(bool alignToNormal = true, float normalOffset = 0f,
        float yawJitter = MathF.Tau, float pitchJitter = 0f, float minimumScale = 1f, float maximumScale = 1f)
    {
        if (!float.IsFinite(normalOffset) || !float.IsFinite(yawJitter) || !float.IsFinite(pitchJitter) ||
            !float.IsFinite(minimumScale) || !float.IsFinite(maximumScale) || minimumScale <= 0f || maximumScale < minimumScale)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumScale));
        }

        _stages.Add((points, _, _) =>
        {
            for (int i = 0; i < points.Count; i++)
            {
                ref PCGPoint point = ref points.At(i);
                float yaw = Unit(Hash(point.Seed, 101, 7)) * yawJitter;
                float pitch = (Unit(Hash(point.Seed, 103, 11)) * 2f - 1f) * pitchJitter;
                point.Rotation = alignToNormal
                    ? ToEuler(AlignAndJitter(point.Normal, yaw, pitch))
                    : new Vector3(pitch, yaw, 0f);
                float scale = float.Lerp(minimumScale, maximumScale, Unit(Hash(point.Seed, 107, 13)));
                point.Scale *= new Vector3(scale);
                point.Position += point.Normal * normalOffset;
            }
        });
        return this;
    }

    /// <summary>Clears and fills an optional reusable output buffer with graph results.</summary>
    public PCGPointBuffer Execute(in PCGTileContext tile, PCGPointBuffer? destination = null)
    {
        PCGPointBuffer result = destination ?? new PCGPointBuffer();
        result.Clear();
        float margin = _pruneMargin;
        PCGTileContext executionTile = margin > 0f
            ? new PCGTileContext(tile.X - margin, tile.Z - margin, tile.Size + margin * 2f,
                tile.Height, tile.Normal, tile.Biomes, tile.WaterDepth, tile.RenderTranslation)
            : tile;
        foreach (Stage stage in _stages)
        {
            stage(result, executionTile, Seed);
        }

        if (margin > 0f)
        {
            CropToOwnedTile(result, tile, executionTile);
        }

        return result;
    }

    /// <summary>Retains points satisfying a predicate.</summary>
    public PCGGraph Where(Func<PCGPoint, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        _stages.Add((points, _, _) => Filter(points, (ref PCGPoint point) => predicate(point)));
        return this;
    }

    /// <summary>Retains points satisfying a predicate evaluated with the tile context.</summary>
    public PCGGraph Where(Func<PCGPoint, PCGTileContext, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        _stages.Add((points, tile, _) => Filter(points, (ref PCGPoint point) => predicate(point, tile)));
        return this;
    }

    /// <summary>Transforms each point.</summary>
    public PCGGraph Select(Func<PCGPoint, PCGPoint> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        _stages.Add((points, _, _) =>
        {
            for (int i = 0; i < points.Count; i++)
            {
                points.At(i) = selector(points.At(i));
            }
        });
        return this;
    }

    /// <summary>Transforms each point with access to the tile context.</summary>
    public PCGGraph Select(Func<PCGPoint, PCGTileContext, PCGPoint> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        _stages.Add((points, tile, _) =>
        {
            for (int i = 0; i < points.Count; i++)
            {
                points.At(i) = selector(points.At(i), tile);
            }
        });
        return this;
    }

    /// <summary>Adds a reusable custom point-processing operator.</summary>
    public PCGGraph AddOperator(IPCGOperator op)
    {
        ArgumentNullException.ThrowIfNull(op);
        _stages.Add((points, tile, _) => op.Execute(points, in tile));
        return this;
    }

    /// <summary>Adds a custom stage action to this graph.</summary>
    public PCGGraph Process(Action<PCGPointBuffer, PCGTileContext> stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        _stages.Add((points, tile, _) => stage(points, tile));
        return this;
    }

    private static void CropToOwnedTile(PCGPointBuffer points,
        in PCGTileContext tile, in PCGTileContext executionTile)
    {
        double maxX = tile.X + tile.Size;
        double maxZ = tile.Z + tile.Size;
        int write = 0;
        for (int read = 0; read < points.Count; read++)
        {
            PCGPoint point = points.At(read);
            double worldX = point.HasWorldPosition
                ? point.WorldX
                : executionTile.X + point.Position.X;
            double worldZ = point.HasWorldPosition
                ? point.WorldZ
                : executionTile.Z + point.Position.Z;
            if (worldX < tile.X || worldX >= maxX || worldZ < tile.Z || worldZ >= maxZ)
            {
                continue;
            }

            Vector3 position = point.Position;
            position.X = (float)(worldX - tile.X);
            position.Z = (float)(worldZ - tile.Z);
            point.Position = position;
            point.SetWorldPosition(worldX, worldZ);
            points.At(write++) = point;
        }
        points.Count = write;
    }

    private static void Filter(PCGPointBuffer points, PointFilter predicate)
    {
        int write = 0;
        for (int read = 0; read < points.Count; read++)
        {
            PCGPoint point = points.At(read);
            if (!predicate(ref point))
            {
                continue;
            }

            points.At(write++) = point;
        }
        points.Count = write;
    }

    private static void Prune(PCGPointBuffer points, float minimumDistance, bool boundsAware)
    {
        int count = points.Count;
        if (count < 2)
        {
            return;
        }

        float maximumRadius = 0f;
        if (boundsAware)
        {
            for (int i = 0; i < count; i++)
            {
                float radius = points.At(i).BoundsRadius;
                if (!float.IsFinite(radius) || radius < 0f)
                {
                    throw new InvalidOperationException("Point bounds radii must be finite and nonnegative.");
                }
                maximumRadius = Math.Max(maximumRadius, radius);
            }
        }

        int tableSize = 1;
        while (tableSize < count * 2L && tableSize < 1 << 29)
        {
            tableSize <<= 1;
        }

        int[] heads = ArrayPool<int>.Shared.Rent(tableSize);
        int[] next = ArrayPool<int>.Shared.Rent(count);
        int[] cellX = ArrayPool<int>.Shared.Rent(count);
        int[] cellZ = ArrayPool<int>.Shared.Rent(count);
        Array.Fill(heads, -1, 0, tableSize);
        int kept = 0;
        float cellSize = Math.Max(Math.Max(minimumDistance, maximumRadius * 2f), 0.001f);
        try
        {
            int originalCount = points.Count;
            for (int read = 0; read < originalCount; read++)
            {
                PCGPoint candidate = points.At(read);
                int cx = (int)MathF.Floor(candidate.Position.X / cellSize);
                int cz = (int)MathF.Floor(candidate.Position.Z / cellSize);
                bool overlap = false;
                int reach = 1;
                for (int dz = -reach; dz <= reach && !overlap; dz++)
                {
                    for (int dx = -reach; dx <= reach && !overlap; dx++)
                    {
                            int bucket = HashCell(cx + dx, cz + dz) & (tableSize - 1);
                            for (int previous = heads[bucket]; previous >= 0; previous = next[previous])
                            {
                                if (cellX[previous] != cx + dx || cellZ[previous] != cz + dz)
                                {
                                    continue;
                                }

                            PCGPoint accepted = points.At(previous);
                                float required = boundsAware
                                    ? Math.Max(minimumDistance, candidate.BoundsRadius + accepted.BoundsRadius)
                                    : minimumDistance;
                                if (Vector2.DistanceSquared(new(candidate.Position.X, candidate.Position.Z),
                                        new(accepted.Position.X, accepted.Position.Z)) < required * required)
                                {
                                    overlap = true;
                                    break;
                                }
                        }
                    }
                }

                if (overlap)
                {
                    continue;
                }

                points.At(kept) = candidate;
                cellX[kept] = cx;
                cellZ[kept] = cz;
                int ownBucket = HashCell(cx, cz) & (tableSize - 1);
                next[kept] = heads[ownBucket];
                heads[ownBucket] = kept;
                kept++;
            }
            points.Count = kept;
        }
        finally
        {
            ArrayPool<int>.Shared.Return(heads);
            ArrayPool<int>.Shared.Return(next);
            ArrayPool<int>.Shared.Return(cellX);
            ArrayPool<int>.Shared.Return(cellZ);
        }
    }

    private static void ValidateInterval(float min, float max)
    {
        if (!float.IsFinite(min) || !float.IsFinite(max) || min > max)
        {
            throw new ArgumentOutOfRangeException(nameof(min));
        }
    }

    internal static uint Hash(uint seed, int x, int z)
    {
        uint h = seed ^ unchecked((uint)x * 0x9E3779B9u) ^ unchecked((uint)z * 0x85EBCA6Bu);
        h ^= h >> 16;
        h *= 0x7FEB352Du;
        h ^= h >> 15;
        h *= 0x846CA68Bu;
        h ^= h >> 16;
        return h;
    }

    private static int HashCell(int x, int z) =>
        unchecked((int)((uint)x * 0x8DA6B343u ^ (uint)z * 0xD8163841u));
    private static float Unit(uint value) => (value >> 8) * (1f / 16777216f);

    private readonly struct PCGPointSeedComparer : IComparer<PCGPoint>
    {
        public static PCGPointSeedComparer Instance => default;

        public int Compare(PCGPoint left, PCGPoint right)
        {
            int seed = left.Seed.CompareTo(right.Seed);
            if (seed != 0)
            {
                return seed;
            }

            int x = left.Position.X.CompareTo(right.Position.X);
            return x != 0 ? x : left.Position.Z.CompareTo(right.Position.Z);
        }
    }

    private static Quaternion AlignAndJitter(Vector3 normal, float yaw, float pitch)
    {
        float upDot = Math.Clamp(normal.Y, -1f, 1f);
        Vector3 axis = Vector3.Cross(Vector3.UnitY, normal);
        float axisLength = axis.Length();
        Quaternion align = axisLength > 1e-6f
            ? Quaternion.CreateFromAxisAngle(axis / axisLength, MathF.Acos(upDot))
            : upDot < 0f ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI) : Quaternion.Identity;
        Quaternion aroundNormal = Quaternion.CreateFromAxisAngle(normal, yaw);
        Vector3 tangent = Vector3.Cross(normal, Vector3.UnitY);
        float tangentLength = tangent.Length();
        if (tangentLength <= 1e-6f)
        {
            tangent = Vector3.UnitX;
        }
        else
        {
            tangent /= tangentLength;
        }
        Quaternion tilt = Quaternion.CreateFromAxisAngle(tangent, pitch);
        return Quaternion.Normalize(aroundNormal * tilt * align);
    }

    private static Vector3 ToEuler(Quaternion rotation)
    {
        float pitch = MathF.Asin(Math.Clamp(2f * (rotation.W * rotation.X - rotation.Y * rotation.Z), -1f, 1f));
        float yaw = MathF.Atan2(
            2f * (rotation.W * rotation.Y + rotation.X * rotation.Z),
            1f - 2f * (rotation.X * rotation.X + rotation.Y * rotation.Y));
        float roll = MathF.Atan2(
            2f * (rotation.W * rotation.Z + rotation.X * rotation.Y),
            1f - 2f * (rotation.X * rotation.X + rotation.Z * rotation.Z));
        return new Vector3(pitch, yaw, roll);
    }

    private static float FractalNoise(double x, double z, uint seed, int octaves)
    {
        float total = 0f, weight = 0f, amplitude = 1f;
        double frequency = 1d;
        for (int i = 0; i < octaves; i++)
        {
            total += GradientNoise(x * frequency, z * frequency,
                seed + (uint)i * 0x9E3779B9u) * amplitude;
            weight += amplitude;
            amplitude *= 0.5f;
            frequency *= 2f;
        }
        return total / weight;
    }

    private static float GradientNoise(double x, double z, uint seed)
    {
        long ix = checked((long)Math.Floor(x));
        long iz = checked((long)Math.Floor(z));
        float fx = (float)(x - ix), fz = (float)(z - iz);
        float u = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        float v = fz * fz * fz * (fz * (fz * 6f - 15f) + 10f);
        float a = Dot(ix, iz, fx, fz);
        float b = Dot(ix + 1, iz, fx - 1f, fz);
        float c = Dot(ix, iz + 1, fx, fz - 1f);
        float d = Dot(ix + 1, iz + 1, fx - 1f, fz - 1f);
        return float.Lerp(float.Lerp(a, b, u), float.Lerp(c, d, u), v) * 1.41421356f;

        float Dot(long gx, long gz, float dx, float dz)
        {
            uint hash = HashLattice(seed, gx, gz);
            return (hash & 7u) switch
            {
                0 => dx + dz,
                1 => dx - dz,
                2 => -dx + dz,
                3 => -dx - dz,
                4 => dx,
                5 => -dx,
                6 => dz,
                _ => -dz
            } * 0.70710678f;
        }
    }

    private static uint HashLattice(uint seed, long x, long z)
    {
        uint xLow = unchecked((uint)x), zLow = unchecked((uint)z);
        uint hash = Hash(seed ^ unchecked((uint)(x >> 32) * 0x9E3779B9u),
            unchecked((int)xLow), unchecked((int)zLow));
        return Hash(hash, unchecked((int)(z >> 32)), unchecked((int)xLow));
    }
}
