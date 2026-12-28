using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.PathTracing.Shaders.Modules;

namespace Aibou.Rendering.Dynamic;

internal sealed class RadianceProbeCache
{
    private const float NormalThreshold = 0.9f;
    private const float PlaneThreshold = 0.15f;
    private const float DistanceThreshold = 1.5f;
    private const int MaximumUpdatesPerProbe = 32;
    private const int EvictionScanWindow = 32;

    private readonly Probe[] _probes;
    private readonly int[] _buckets;
    private readonly int _raysPerProbe;
    private readonly float _spacing;
    private readonly float _surfaceBias;
    private ulong _revision;
    private ulong _frame;
    private Vector3 _cameraPosition;
    private bool _hasCameraPosition;
    private int _nextProbe;
    private int _activeCount;
    private int _evictCursor;
    private int _frameUpdates;
    private bool _hasFrame;

    internal RadianceProbeCache(int capacity, float spacing, int raysPerProbe)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        if (!(spacing > 0f) || !float.IsFinite(spacing))
        {
            throw new ArgumentOutOfRangeException(nameof(spacing));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(raysPerProbe);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, 1 << 29);

        _probes = new Probe[capacity];
        int bucketCount = 1;
        while (bucketCount < capacity * 2)
        {
            bucketCount <<= 1;
        }

        _buckets = new int[bucketCount];
        Array.Fill(_buckets, -1);
        _spacing = spacing;
        _surfaceBias = MathF.Max(1e-4f, spacing * 1e-4f);
        _raysPerProbe = raysPerProbe;
    }

    /// <summary>Gets the lifetime number of probe updates; frame and revision changes do not reset it.</summary>
    internal int Updates { get; private set; }

    /// <summary>Gets the lifetime number of reused-probe gathers; frame and revision changes do not reset it.</summary>
    internal int Hits { get; private set; }

    /// <summary>Gets the lifetime number of secondary hits that reused cached probe irradiance for multi-bounce feedback.</summary>
    internal int MultiBounceHits { get; private set; }

    /// <summary>Gets the number of currently resident probes in the streaming cache.</summary>
    internal int ActiveProbes => _activeCount;

    /// <summary>Gets the lifetime number of probes evicted due to streaming capacity pressure.</summary>
    internal int Evictions { get; private set; }

    /// <summary>Gets the lifetime number of probe hits served by cascade 0 (fine).</summary>
    internal int Cascade0Hits { get; private set; }

    /// <summary>Gets the lifetime number of probe hits served by cascade 1 (medium).</summary>
    internal int Cascade1Hits { get; private set; }

    /// <summary>Gets the lifetime number of probe hits served by cascade 2 (coarse).</summary>
    internal int Cascade2Hits { get; private set; }

    internal void BeginFrame(ulong revision, ulong frame) =>
        BeginFrameCore(revision, frame, Vector3.Zero, hasCamera: false);

    internal void BeginFrame(ulong revision, ulong frame, Vector3 cameraPosition) =>
        BeginFrameCore(revision, frame, cameraPosition, hasCamera: IsFinite(cameraPosition));

    private void BeginFrameCore(ulong revision, ulong frame, Vector3 cameraPosition, bool hasCamera)
    {
        if (!_hasFrame || revision != _revision)
        {
            Array.Fill(_buckets, -1);
            Array.Clear(_probes, 0, _probes.Length);
            _nextProbe = 0;
            _activeCount = 0;
            _evictCursor = 0;
            _frameUpdates = 0;
        }
        else if (frame != _frame)
        {
            _frameUpdates = 0;
        }

        _revision = revision;
        _frame = frame;
        _cameraPosition = cameraPosition;
        _hasCameraPosition = hasCamera;
        _hasFrame = true;
    }

    internal void ShiftOrigin(Vector3 localShiftDelta)
    {
        if (localShiftDelta == Vector3.Zero || _activeCount == 0)
        {
            return;
        }

        if (_hasCameraPosition)
        {
            _cameraPosition += localShiftDelta;
        }

        Array.Fill(_buckets, -1);
        for (int i = 0; i < _probes.Length; i++)
        {
            ref Probe probe = ref _probes[i];
            if (!probe.Active)
            {
                continue;
            }

            probe.Position += localShiftDelta;
            probe.Cell = ToCell(probe.Position, probe.Level);
            probe.Bucket = Bucket(probe.Cell);
            probe.Next = _buckets[probe.Bucket];
            _buckets[probe.Bucket] = i;
        }
    }

    internal Vector3 Gather(DynamicWorld world, in RayHit hit)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!_hasFrame)
        {
            throw new InvalidOperationException("BeginFrame must be called before gathering radiance.");
        }

        if (!IsFinite(hit.Position) || !TryNormalize(hit.Normal, out Vector3 normal))
        {
            return Vector3.Zero;
        }

        byte level = SelectCascadeLevel(hit.Position);
        Cell cell = ToCell(hit.Position, level);
        int probeIndex = FindVisibleProbe(world, cell, level, hit.Position, normal);
        bool reused = probeIndex >= 0;
        if (!reused)
        {
            if (_frameUpdates >= _probes.Length)
            {
                return Vector3.Zero;
            }

            probeIndex = AllocateProbe();
            Probe probe = new()
            {
                Active = true,
                Level = level,
                Cell = cell,
                Position = hit.Position,
                Normal = normal,
                InstanceId = hit.InstanceId,
                PrimitiveIndex = hit.PrimitiveIndex,
                Bucket = Bucket(cell),
                LastUpdatedFrame = _frame,
                LastUsedFrame = _frame
            };
            probe.Irradiance = TraceUpdate(world, in probe);
            probe.UpdateCount = 1;
            AddToBucket(probeIndex, ref probe);
            _probes[probeIndex] = probe;
            RecordUpdate();
        }
        else
        {
            Probe probe = _probes[probeIndex];
            probe.LastUsedFrame = _frame;
            if (probe.LastUpdatedFrame != _frame &&
                probe.UpdateCount < MaximumUpdatesPerProbe &&
                _frameUpdates < _probes.Length)
            {
                probe.LastUpdatedFrame = _frame;
                Vector3 sample = TraceUpdate(world, in probe);
                probe.Irradiance += (sample - probe.Irradiance) / (probe.UpdateCount + 1);
                probe.UpdateCount++;
                RecordUpdate();
            }

            _probes[probeIndex] = probe;
            Hits = Hits == int.MaxValue ? Hits : Hits + 1;
            if (level == 0)
            {
                Cascade0Hits = Cascade0Hits == int.MaxValue ? Cascade0Hits : Cascade0Hits + 1;
            }
            else if (level == 1)
            {
                Cascade1Hits = Cascade1Hits == int.MaxValue ? Cascade1Hits : Cascade1Hits + 1;
            }
            else
            {
                Cascade2Hits = Cascade2Hits == int.MaxValue ? Cascade2Hits : Cascade2Hits + 1;
            }
        }

        PathMaterial material = world.Material(in hit);
        Vector3 albedo = material.BaseColor * new Vector3(hit.Color.X, hit.Color.Y, hit.Color.Z);
        albedo *= 1f - material.Metallic;
        return albedo * _probes[probeIndex].Irradiance;
    }

    private int FindVisibleProbe(DynamicWorld world, Cell cell, byte level, Vector3 position, Vector3 normal)
    {
        int best = -1;
        float bestDistanceSquared = float.PositiveInfinity;
        float levelSpacing = CascadeSpacing(level);
        float maxDistanceSquared = levelSpacing * levelSpacing * DistanceThreshold * DistanceThreshold;

        for (int z = -1; z <= 1; z++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int x = -1; x <= 1; x++)
                {
                    var nearbyCell = new Cell(cell.X + x, cell.Y + y, cell.Z + z, level);
                    int probeIndex = _buckets[Bucket(nearbyCell)];
                    while (probeIndex >= 0)
                    {
                        ref Probe probe = ref _probes[probeIndex];
                        if (probe.Active && probe.Cell.Equals(nearbyCell))
                        {
                            Vector3 delta = position - probe.Position;
                            float distanceSquared = delta.LengthSquared();
                            if (distanceSquared <= maxDistanceSquared &&
                                distanceSquared < bestDistanceSquared &&
                                Vector3.Dot(normal, probe.Normal) >= NormalThreshold &&
                                MathF.Abs(Vector3.Dot(delta, probe.Normal)) <= levelSpacing * PlaneThreshold &&
                                IsVisible(world.Rays, in probe, position, normal))
                            {
                                best = probeIndex;
                                bestDistanceSquared = distanceSquared;
                            }
                        }

                        probeIndex = probe.Next;
                    }
                }
            }
        }

        return best;
    }

    private bool IsVisible(CoverageRayScene rays, in Probe probe, Vector3 position, Vector3 normal)
    {
        Vector3 from = probe.Position + probe.Normal * _surfaceBias;
        Vector3 to = position + normal * _surfaceBias;
        Vector3 delta = to - from;
        float distanceSquared = delta.LengthSquared();
        if (distanceSquared <= _surfaceBias * _surfaceBias * 4f)
        {
            return true;
        }

        float distance = MathF.Sqrt(distanceSquared);
        if (distance <= 2f * _surfaceBias)
        {
            return true;
        }

        var ray = new RaySegment(from, delta / distance, 0f, distance - _surfaceBias);
        return !rays.Occluded(in ray);
    }

    private Vector3 TraceUpdate(DynamicWorld world, in Probe probe)
    {
        Vector3 average = Vector3.Zero;
        for (int rayIndex = 0; rayIndex < _raysPerProbe; rayIndex++)
        {
            Vector3 sample = TraceSample(world, in probe, rayIndex);
            average += (sample - average) / (rayIndex + 1);
        }

        return average;
    }

    private Vector3 TraceSample(DynamicWorld world, in Probe probe, int rayIndex)
    {
        Vector3 normal = probe.Normal;
        uint seed = PathRandom.Mix(
            CellHash(probe.Cell) ^
            PathRandom.Mix(probe.InstanceId) ^
            PathRandom.Mix(probe.PrimitiveIndex) ^
            unchecked((uint)probe.UpdateCount * 0x9e3779b9u) ^
            PathRandom.Mix(unchecked((uint)rayIndex) ^ 0x68bc21ebu) ^
            (uint)_frame ^
            (uint)(_frame >> 32));
        float u = PathRandom.Value(seed, 0);
        float v = PathRandom.Value(seed, 1);
        float radius = MathF.Sqrt(u);
        float angle = 2f * MathF.PI * v;
        float z = MathF.Sqrt(MathF.Max(0f, 1f - u));
        Vector3 axis = MathF.Abs(normal.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        Vector3 tangent = Vector3.Cross(axis, normal);
        if (!TryNormalize(tangent, out tangent))
        {
            return Vector3.Zero;
        }

        Vector3 bitangent = Vector3.Cross(normal, tangent);
        Vector3 direction = tangent * (radius * MathF.Cos(angle)) +
                            bitangent * (radius * MathF.Sin(angle)) +
                            normal * z;
        if (!TryNormalize(direction, out direction))
        {
            return Vector3.Zero;
        }

        var ray = new RaySegment(
            probe.Position + normal * _surfaceBias,
            direction,
            _surfaceBias,
            float.MaxValue);
        if (!world.Rays.Trace(in ray, out RayHit secondaryHit))
        {
            return world.Scene.Environment;
        }

        Vector3 radiance = world.Lights.Direct(
            world.Rays,
            in secondaryHit,
            -direction,
            PathRandom.Mix(seed ^ 0xa511e9b3u),
            1);

        if (TrySampleMultiBounce(world, in secondaryHit, out Vector3 bouncedIrradiance))
        {
            PathMaterial secondaryMaterial = world.Material(in secondaryHit);
            Vector3 secondaryAlbedo = secondaryMaterial.BaseColor *
                new Vector3(secondaryHit.Color.X, secondaryHit.Color.Y, secondaryHit.Color.Z);
            secondaryAlbedo = Vector3.Clamp(secondaryAlbedo * (1f - secondaryMaterial.Metallic), Vector3.Zero, new Vector3(0.95f));
            radiance += secondaryAlbedo * bouncedIrradiance;
            MultiBounceHits = MultiBounceHits == int.MaxValue ? MultiBounceHits : MultiBounceHits + 1;
        }

        return IsFinite(radiance) ? Vector3.Max(radiance, Vector3.Zero) : Vector3.Zero;
    }

    private bool TrySampleMultiBounce(DynamicWorld world, in RayHit hit, out Vector3 irradiance)
    {
        irradiance = Vector3.Zero;
        if (!IsFinite(hit.Position) || !TryNormalize(hit.Normal, out Vector3 normal))
        {
            return false;
        }

        byte level = SelectCascadeLevel(hit.Position);
        Cell cell = ToCell(hit.Position, level);
        int probeIndex = FindVisibleProbe(world, cell, level, hit.Position, normal);
        if (probeIndex < 0)
        {
            return false;
        }

        Vector3 cached = _probes[probeIndex].Irradiance;
        if (!IsFinite(cached) || cached == Vector3.Zero)
        {
            return false;
        }

        irradiance = Vector3.Max(cached, Vector3.Zero);
        return true;
    }

    private int AllocateProbe()
    {
        if (_activeCount < _probes.Length)
        {
            int fresh = _nextProbe++;
            _activeCount++;
            return fresh;
        }

        int victim = _evictCursor;
        int scanCount = Math.Min(_probes.Length, EvictionScanWindow);
        float worstScore = float.NegativeInfinity;
        for (int i = 0; i < scanCount; i++)
        {
            int candidate = (_evictCursor + i) % _probes.Length;
            ref readonly Probe probe = ref _probes[candidate];
            if (!probe.Active)
            {
                _activeCount++;
                _evictCursor = (candidate + 1) % _probes.Length;
                return candidate;
            }

            float age = _frame >= probe.LastUsedFrame ? (float)(_frame - probe.LastUsedFrame) : 0f;
            float distance = _hasCameraPosition ? Vector3.Distance(probe.Position, _cameraPosition) : 0f;
            float score = age * 4f + distance;
            if (score > worstScore)
            {
                worstScore = score;
                victim = candidate;
            }
        }

        _evictCursor = (victim + 1) % _probes.Length;
        if (_probes[victim].Active)
        {
            RemoveFromBucket(victim);
            Evictions = Evictions == int.MaxValue ? Evictions : Evictions + 1;
        }

        return victim;
    }

    private void AddToBucket(int index, ref Probe probe)
    {
        probe.Next = _buckets[probe.Bucket];
        _buckets[probe.Bucket] = index;
    }

    private void RemoveFromBucket(int index)
    {
        Probe probe = _probes[index];
        int current = _buckets[probe.Bucket];
        int previous = -1;
        while (current >= 0)
        {
            if (current == index)
            {
                if (previous < 0)
                {
                    _buckets[probe.Bucket] = _probes[current].Next;
                }
                else
                {
                    Probe previousProbe = _probes[previous];
                    previousProbe.Next = _probes[current].Next;
                    _probes[previous] = previousProbe;
                }

                return;
            }

            previous = current;
            current = _probes[current].Next;
        }
    }

    private void RecordUpdate()
    {
        _frameUpdates++;
        Updates = Updates == int.MaxValue ? Updates : Updates + 1;
    }

    private byte SelectCascadeLevel(Vector3 position)
    {
        if (!_hasCameraPosition)
        {
            return 0;
        }

        float dist = Vector3.Distance(position, _cameraPosition);
        if (dist <= _spacing * 40f)
        {
            return 0;
        }

        return dist <= _spacing * 120f ? (byte)1 : (byte)2;
    }

    private float CascadeSpacing(byte level) => level switch
    {
        0 => _spacing,
        1 => _spacing * 2f,
        _ => _spacing * 4f
    };

    private Cell ToCell(Vector3 position, byte level)
    {
        double spacing = CascadeSpacing(level);
        double x = Math.Floor(position.X / spacing);
        double y = Math.Floor(position.Y / spacing);
        double z = Math.Floor(position.Z / spacing);
        const double coordinateLimit = 9.0e18;
        if (x < -coordinateLimit || x > coordinateLimit ||
            y < -coordinateLimit || y > coordinateLimit ||
            z < -coordinateLimit || z > coordinateLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "Position is outside the probe grid range.");
        }

        return new Cell((long)x, (long)y, (long)z, level);
    }

    private int Bucket(Cell cell) => (int)(CellHash(cell) & (uint)(_buckets.Length - 1));

    private static uint CellHash(Cell cell)
    {
        ulong hash = 14695981039346656037ul;
        hash = (hash ^ unchecked((ulong)cell.X)) * 1099511628211ul;
        hash = (hash ^ unchecked((ulong)cell.Y)) * 1099511628211ul;
        hash = (hash ^ unchecked((ulong)cell.Z)) * 1099511628211ul;
        hash = (hash ^ cell.Level) * 1099511628211ul;
        return PathRandom.Mix((uint)hash ^ (uint)(hash >> 32));
    }

    private static bool TryNormalize(Vector3 value, out Vector3 normalized)
    {
        float lengthSquared = value.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-20f)
        {
            normalized = default;
            return false;
        }

        normalized = value / MathF.Sqrt(lengthSquared);
        return IsFinite(normalized);
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private readonly record struct Cell(long X, long Y, long Z, byte Level);

    private struct Probe
    {
        internal bool Active;
        internal byte Level;
        internal Cell Cell;
        internal Vector3 Position;
        internal Vector3 Normal;
        internal Vector3 Irradiance;
        internal uint InstanceId;
        internal uint PrimitiveIndex;
        internal int UpdateCount;
        internal int Bucket;
        internal int Next;
        internal ulong LastUpdatedFrame;
        internal ulong LastUsedFrame;
    }
}
