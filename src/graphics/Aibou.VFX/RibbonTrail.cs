using System.Numerics;
using Aibou.Animation.Curves;

namespace Aibou.VFX;

/// <summary>
/// Preallocated ring-buffer ribbon and trail generator that ages anchor points and builds
/// camera-facing quad-strip meshes with width and color curves at zero steady-state allocations.
/// </summary>
public sealed class RibbonTrail
{
    private readonly TrailPoint[] _points;
    private int _head;
    private int _count;

    /// <summary>
    /// Initializes a new <see cref="RibbonTrail"/> with a fixed ring capacity.
    /// </summary>
    /// <param name="capacity">Maximum number of anchor points retained in the ring buffer (minimum 2).</param>
    /// <param name="lifetimeSeconds">Maximum age in seconds before an anchor point is pruned.</param>
    /// <param name="baseWidth">Base trail width in world units.</param>
    public RibbonTrail(int capacity = 64, float lifetimeSeconds = 1f, float baseWidth = 0.25f)
    {
        _points = new TrailPoint[Math.Max(2, capacity)];
        LifetimeSeconds = MathF.Max(1e-4f, lifetimeSeconds);
        BaseWidth = MathF.Max(0f, baseWidth);
    }

    /// <summary>Gets the maximum number of anchor points stored in this ribbon ring buffer.</summary>
    public int Capacity => _points.Length;

    /// <summary>Gets the number of active anchor points currently in the trail.</summary>
    public int PointCount => _count;

    /// <summary>Gets or sets the lifetime in seconds of each anchor point before pruning.</summary>
    public float LifetimeSeconds { get; set; }

    /// <summary>Gets or sets the base width of the ribbon in world units.</summary>
    public float BaseWidth { get; set; }

    /// <summary>World-space distance represented by one longitudinal UV unit; non-positive uses normalized UVs.</summary>
    public float UvTileLength { get; set; }

    /// <summary>Multiplies vertex alpha by one minus normalized point age.</summary>
    public bool FadeAlphaOverLifetime { get; set; }

    /// <summary>Gets or sets the default RGBA color used when <see cref="ColorOverLifetime"/> is <see langword="null"/>.</summary>
    public Vector4 BaseColor { get; set; } = Vector4.One;

    /// <summary>Gets or sets an optional width multiplier curve evaluated over normalized anchor age <c>[0, 1]</c>.</summary>
    public FloatCurve? WidthOverLifetime { get; set; }

    /// <summary>Gets or sets an optional RGBA color curve evaluated over normalized anchor age <c>[0, 1]</c>.</summary>
    public Vector4Curve? ColorOverLifetime { get; set; }

    /// <summary>
    /// Appends a new trail anchor point to the ring buffer, overwriting the oldest point when full.
    /// </summary>
    /// <param name="position">World-space anchor position.</param>
    /// <param name="ageSeconds">Initial anchor age in seconds.</param>
    public void PushPoint(Vector3 position, float ageSeconds = 0f)
    {
        if (_count < _points.Length)
        {
            int tail = (_head + _count) % _points.Length;
            _points[tail] = new TrailPoint(position, ageSeconds);
            _count++;
        }
        else
        {
            _points[_head] = new TrailPoint(position, ageSeconds);
            _head = (_head + 1) % _points.Length;
        }
    }

    /// <summary>
    /// Advances anchor point ages by <paramref name="deltaTime"/> seconds and prunes expired points with zero allocations.
    /// </summary>
    /// <param name="deltaTime">Elapsed time step in seconds.</param>
    public void Update(float deltaTime)
    {
        if (deltaTime <= 0f || !float.IsFinite(deltaTime) || _count == 0)
        {
            return;
        }

        float maxAge = LifetimeSeconds;
        int cap = _points.Length;

        for (int i = 0; i < _count; i++)
        {
            int idx = (_head + i) % cap;
            _points[idx].Age += deltaTime;
        }

        // Fast path: prune expired oldest points from the head.
        while (_count > 0 && _points[_head].Age >= maxAge)
        {
            _head = (_head + 1) % cap;
            _count--;
        }

        // Secondary pass in case points were pushed with non-monotonic initial ages.
        int writeOffset = 0;
        for (int i = 0; i < _count; i++)
        {
            int readIdx = (_head + i) % cap;
            if (_points[readIdx].Age < maxAge)
            {
                if (writeOffset != i)
                {
                    int writeIdx = (_head + writeOffset) % cap;
                    _points[writeIdx] = _points[readIdx];
                }

                writeOffset++;
            }
        }

        _count = writeOffset;
    }

    /// <summary>Removes all anchor points from the trail.</summary>
    public void Clear()
    {
        _head = 0;
        _count = 0;
    }

    /// <summary>
    /// Generates camera-facing ribbon vertices and triangle indices into caller-provided spans with zero allocations.
    /// </summary>
    /// <param name="cameraPosition">Camera world position used to orient the ribbon strip.</param>
    /// <param name="outVertices">Destination span receiving two vertices per trail anchor point.</param>
    /// <param name="outIndices">Destination span receiving six triangle indices per quad segment.</param>
    /// <param name="vertexCount">Total number of vertices written to <paramref name="outVertices"/>.</param>
    /// <param name="indexCount">Total number of indices written to <paramref name="outIndices"/>.</param>
    /// <param name="segmentStep">Number of source points skipped between rendered ribbon vertices.</param>
    public void BuildMesh(
        Vector3 cameraPosition,
        Span<RibbonVertex> outVertices,
        Span<uint> outIndices,
        out int vertexCount,
        out int indexCount,
        int segmentStep = 1)
    {
        segmentStep = Math.Max(1, segmentStep);
        int n = _count < 2 ? _count : ((_count - 2) / segmentStep) + 2;
        int maxPointsByVerts = outVertices.Length / 2;
        int maxPointsByIndices = (outIndices.Length / 6) + 1;
        n = Math.Min(n, Math.Min(maxPointsByVerts, maxPointsByIndices));

        if (n < 2)
        {
            vertexCount = 0;
            indexCount = 0;
            return;
        }

        int cap = _points.Length;
        float invLifetime = LifetimeSeconds > 1e-6f ? 1f / LifetimeSeconds : 0f;
        float invSegments = 1f / (n - 1);
        float distanceAlong = 0f;
        FloatCurve? widthCurve = WidthOverLifetime;
        Vector4Curve? colorCurve = ColorOverLifetime;

        for (int i = 0; i < n; i++)
        {
            int sourceOffset = Math.Min(i * segmentStep, _count - 1);
            TrailPoint current = _points[(_head + sourceOffset) % cap];
            Vector3 pCurr = current.Position;
            Vector3 pPrev = i > 0 ? _points[(_head + Math.Max(0, sourceOffset - segmentStep)) % cap].Position : pCurr;
            Vector3 pNext = i < n - 1
                ? _points[(_head + Math.Min(sourceOffset + segmentStep, _count - 1)) % cap].Position
                : pCurr;

            Vector3 tangent = pNext - pPrev;
            float tangentLenSq = tangent.LengthSquared();
            tangent = tangentLenSq > 1e-10f ? tangent / MathF.Sqrt(tangentLenSq) : Vector3.UnitZ;

            Vector3 toCamera = cameraPosition - pCurr;
            float toCamLenSq = toCamera.LengthSquared();
            toCamera = toCamLenSq > 1e-10f ? toCamera / MathF.Sqrt(toCamLenSq) : Vector3.UnitY;

            Vector3 side = Vector3.Cross(tangent, toCamera);
            float sideLenSq = side.LengthSquared();
            if (sideLenSq <= 1e-10f)
            {
                Vector3 fallbackUp = MathF.Abs(tangent.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitX;
                side = Vector3.Cross(tangent, fallbackUp);
                sideLenSq = side.LengthSquared();
            }

            side = sideLenSq > 1e-10f ? side / MathF.Sqrt(sideLenSq) : Vector3.UnitX;

            if (i > 0 && i < n - 1)
            {
                Vector3 prevTangent = pCurr - pPrev;
                Vector3 nextTangent = pNext - pCurr;
                Vector3 prevSide = Vector3.Cross(prevTangent, toCamera);
                Vector3 nextSide = Vector3.Cross(nextTangent, toCamera);
                if (prevSide.LengthSquared() > 1e-10f && nextSide.LengthSquared() > 1e-10f)
                {
                    prevSide = Vector3.Normalize(prevSide);
                    nextSide = Vector3.Normalize(nextSide);
                    Vector3 miter = prevSide + nextSide;
                    if (miter.LengthSquared() > 1e-8f)
                    {
                        miter = Vector3.Normalize(miter);
                        float denominator = MathF.Abs(Vector3.Dot(miter, nextSide));
                        float scale = denominator > 0.25f ? MathF.Min(1f / denominator, 2f) : 2f;
                        side = miter * scale;
                    }
                }
            }

            Vector3 normal = Vector3.Cross(side, tangent);
            float normalLenSq = normal.LengthSquared();
            normal = normalLenSq > 1e-10f ? normal / MathF.Sqrt(normalLenSq) : toCamera;
            if (Vector3.Dot(normal, toCamera) < 0f)
            {
                normal = -normal;
            }

            float normalizedAge = Math.Clamp(current.Age * invLifetime, 0f, 1f);
            float width = BaseWidth * (widthCurve is not null ? widthCurve.Evaluate(normalizedAge) : 1f);
            Vector4 color = colorCurve is not null ? colorCurve.Evaluate(normalizedAge) : BaseColor;
            if (FadeAlphaOverLifetime)
            {
                color.W *= 1f - normalizedAge;
            }
            if (i > 0)
            {
                distanceAlong += Vector3.Distance(pPrev, pCurr);
            }
            float u = UvTileLength > 1e-6f ? distanceAlong / UvTileLength : i * invSegments;
            Vector3 halfOffset = side * (width * 0.5f);

            int baseVert = i * 2;
            outVertices[baseVert] = new RibbonVertex
            {
                Position = pCurr - halfOffset,
                Normal = normal,
                Uv = new Vector2(u, 0f),
                Color = color,
            };
            outVertices[baseVert + 1] = new RibbonVertex
            {
                Position = pCurr + halfOffset,
                Normal = normal,
                Uv = new Vector2(u, 1f),
                Color = color,
            };
        }

        int segments = n - 1;
        for (int s = 0; s < segments; s++)
        {
            uint v0 = (uint)(s * 2);
            uint v1 = v0 + 1u;
            uint v2 = v0 + 2u;
            uint v3 = v0 + 3u;

            int baseIdx = s * 6;
            outIndices[baseIdx] = v0;
            outIndices[baseIdx + 1] = v1;
            outIndices[baseIdx + 2] = v2;
            outIndices[baseIdx + 3] = v1;
            outIndices[baseIdx + 4] = v3;
            outIndices[baseIdx + 5] = v2;
        }

        vertexCount = n * 2;
        indexCount = segments * 6;
    }

    private struct TrailPoint(Vector3 position, float age)
    {
        public Vector3 Position = position;
        public float Age = age;
    }
}
