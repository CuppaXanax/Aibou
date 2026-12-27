using System.Buffers;
using System.Numerics;

namespace Aibou.Rendering.Outdoors.Pcg;

/// <summary>Composable deterministic point-cloud graph. Build once and reuse with pooled point buffers.</summary>
public sealed class PcgGraph
{
    private delegate void Sampler(PcgPointBuffer points, PcgTileContext tile, uint seed);
    private delegate void Operator(PcgPointBuffer points, PcgTileContext tile, uint seed);
    private delegate bool PointFilter(ref PcgPoint point);
    private readonly List<Sampler> _samplers = [];
    private readonly List<Operator> _operators = [];

    /// <summary>Creates an immutable-seed graph builder.</summary>
    public PcgGraph(uint seed) => Seed = seed;
    /// <summary>Graph seed used to derive stable tile and point seeds.</summary>
    public uint Seed { get; }

    /// <summary>Adds regular or jittered heightfield sampling with optional candidate density and bounds.</summary>
    public PcgGraph SampleTerrain(float spacing, PcgSamplingMode mode = PcgSamplingMode.Jittered,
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

        _samplers.Add((points, tile, seed) =>
        {
            int side = checked((int)Math.Ceiling(tile.Size / spacing));
            points.EnsureCapacity(checked(points.Count + side * side));
            for (int iz = 0; iz < side; iz++)
            {
                for (int ix = 0; ix < side; ix++)
                {
                    uint pointSeed = unchecked((uint)OutdoorFoliage.SeedFor(
                        tile.X + ix * (double)spacing, tile.Z + iz * (double)spacing, seed));
                    float jx = mode == PcgSamplingMode.Jittered ? Unit(pointSeed) : 0.5f;
                    float jz = mode == PcgSamplingMode.Jittered ? Unit(Hash(pointSeed, 17, 31)) : 0.5f;
                    float accept = Unit(Hash(pointSeed, 43, 71));
                    if (accept >= density)
                    {
                        continue;
                    }

                    float extentX = Math.Min(spacing, tile.Size - ix * spacing);
                    float extentZ = Math.Min(spacing, tile.Size - iz * spacing);
                    double px = tile.X + ix * (double)spacing + jx * extentX;
                    double pz = tile.Z + iz * (double)spacing + jz * extentZ;
                    PcgPoint point = tile.SamplePoint(px, pz, pointSeed);
                    point.Density = density;
                    point.BoundsRadius = boundsRadius;
                    points.WritableSpan[points.Count++] = point;
                }
            }
        });
        return this;
    }

    /// <summary>Adds samples along a polyline or Catmull-Rom spline inside this tile.</summary>
    public PcgGraph SampleSpline(PcgSpline spline, float spacing, PcgLayerMask layers = PcgLayerMask.Road,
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

        _samplers.Add((points, tile, seed) =>
        {
            int count = Math.Max(1, (int)Math.Ceiling(spline.Length / spacing));
            points.EnsureCapacity(checked(points.Count + count + 1));
            for (int i = 0; i <= count; i++)
            {
                Vector3 location = spline.Sample(spline.Length * i / count);
                if (location.X < tile.X || location.X > tile.X + tile.Size ||
                    location.Z < tile.Z || location.Z > tile.Z + tile.Size)
                {
                    continue;
                }

                uint pointSeed = unchecked((uint)OutdoorFoliage.SeedFor(location.X, location.Z, seed ^ (uint)i));
                PcgPoint point = tile.SamplePoint(location.X, location.Z, pointSeed);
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
    public PcgGraph ExcludeSpline(PcgSpline spline, float radius, float falloff = 0f)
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

        _operators.Add((points, tile, seed) =>
        {
            Filter(points, (ref PcgPoint point) =>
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
    public PcgGraph ExcludeWater(float maxDepth = 0.05f, float shorelineFalloff = 0f)
    {
        if (!float.IsFinite(maxDepth) || !float.IsFinite(shorelineFalloff) || maxDepth < 0f || shorelineFalloff < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth));
        }

        _operators.Add((points, tile, seed) =>
        {
            if (tile.WaterDepth is null)
            {
                return;
            }

            Filter(points, (ref PcgPoint point) =>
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
    public PcgGraph FilterBySlope(float minimum, float maximum)
    {
        ValidateInterval(minimum, maximum);
        _operators.Add((points, _, _) => Filter(points, (ref PcgPoint p) => 1f - p.Normal.Y >= minimum && 1f - p.Normal.Y <= maximum));
        return this;
    }

    /// <summary>Retains points whose sampled altitude is in the inclusive range.</summary>
    public PcgGraph FilterByAltitude(float minimum, float maximum)
    {
        ValidateInterval(minimum, maximum);
        _operators.Add((points, _, _) => Filter(points, (ref PcgPoint p) => p.Position.Y >= minimum && p.Position.Y <= maximum));
        return this;
    }

    /// <summary>Retains points having any requested biome layer.</summary>
    public PcgGraph FilterByBiome(PcgLayerMask layers)
    {
        _operators.Add((points, _, _) => Filter(points, (ref PcgPoint p) => (p.Layers & layers) != 0));
        return this;
    }

    /// <summary>Applies seeded fractal value noise to point density and stable acceptance.</summary>
    public PcgGraph NoiseDensity(float frequency, float amplitude = 0.5f, int octaves = 4)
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
        _operators.Add((points, _, seed) =>
        {
            Filter(points, (ref PcgPoint p) =>
            {
                float n = FractalNoise(p.Position.X * frequency, p.Position.Z * frequency, seed ^ p.Seed, octaves);
                p.Density *= Math.Clamp(1f - amplitude + (n * 0.5f + 0.5f) * amplitude * 2f, 0f, 1f);
                return Unit(Hash(p.Seed, 19, 97)) < p.Density;
            });
        });
        return this;
    }

    /// <summary>Deterministically removes nearby points using a spatial hash and optional bounds radii.</summary>
    public PcgGraph PruneOverlap(float minimumDistance, bool boundsAware = true)
    {
        if (!float.IsFinite(minimumDistance) || minimumDistance < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDistance));
        }

        _operators.Add((points, _, _) => Prune(points, minimumDistance, boundsAware));
        return this;
    }

    /// <summary>Removes points whose bounds overlap a higher-priority point buffer.</summary>
    public PcgGraph Difference(PcgPointBuffer higherPriority, float padding = 0f)
    {
        ArgumentNullException.ThrowIfNull(higherPriority);
        if (!float.IsFinite(padding) || padding < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(padding));
        }

        _operators.Add((points, _, _) => Filter(points, (ref PcgPoint point) =>
        {
            foreach (ref readonly PcgPoint blocker in higherPriority.Span)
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
    public PcgGraph TransformPoints(bool alignToNormal = true, float normalOffset = 0f,
        float yawJitter = MathF.Tau, float pitchJitter = 0f, float minimumScale = 1f, float maximumScale = 1f)
    {
        if (!float.IsFinite(normalOffset) || !float.IsFinite(yawJitter) || !float.IsFinite(pitchJitter) ||
            !float.IsFinite(minimumScale) || !float.IsFinite(maximumScale) || minimumScale <= 0f || maximumScale < minimumScale)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumScale));
        }

        _operators.Add((points, _, _) =>
        {
            for (int i = 0; i < points.Count; i++)
            {
                ref PcgPoint point = ref points.At(i);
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
    public PcgPointBuffer Execute(in PcgTileContext tile, PcgPointBuffer? destination = null)
    {
        PcgPointBuffer result = destination ?? new PcgPointBuffer();
        result.Clear();
        foreach (Sampler sampler in _samplers)
        {
            sampler(result, tile, Seed);
        }

        foreach (Operator op in _operators)
        {
            op(result, tile, Seed);
        }

        return result;
    }

    private static void Filter(PcgPointBuffer points, PointFilter predicate)
    {
        int write = 0;
        for (int read = 0; read < points.Count; read++)
        {
            PcgPoint point = points.At(read);
            if (!predicate(ref point))
            {
                continue;
            }

            points.At(write++) = point;
        }
        points.Count = write;
    }

    private static void Prune(PcgPointBuffer points, float minimumDistance, bool boundsAware)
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
                PcgPoint candidate = points.At(read);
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

                            PcgPoint accepted = points.At(previous);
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

    private static float FractalNoise(float x, float z, uint seed, int octaves)
    {
        float total = 0f, weight = 0f, amplitude = 1f, frequency = 1f;
        for (int i = 0; i < octaves; i++)
        {
            total += ValueNoise(x * frequency, z * frequency, seed + (uint)i * 0x9E3779B9u) * amplitude;
            weight += amplitude;
            amplitude *= 0.5f;
            frequency *= 2f;
        }
        return total / weight;
    }

    private static float ValueNoise(float x, float z, uint seed)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float fx = x - ix, fz = z - iz;
        fx *= fx * (3f - 2f * fx);
        fz *= fz * (3f - 2f * fz);
        float a = Lattice(ix, iz), b = Lattice(ix + 1, iz), c = Lattice(ix, iz + 1), d = Lattice(ix + 1, iz + 1);
        return float.Lerp(float.Lerp(a, b, fx), float.Lerp(c, d, fx), fz);

        float Lattice(int x, int z) => Unit(Hash(seed, x, z)) * 2f - 1f;
    }
}
