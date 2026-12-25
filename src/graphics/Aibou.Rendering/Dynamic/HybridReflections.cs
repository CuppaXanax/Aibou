using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;

namespace Aibou.Rendering.Dynamic;

internal sealed class HybridReflections
{
    private const float SurfaceBias = 0.001f;
    private const float MaximumRayDistance = 10000f;
    private const int MaximumMarchSteps = 96;
    private const int MinimumContinuousNeighbors = 3;
    private static readonly (int X, int Y)[] NeighborOffsets = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    private readonly int _width;
    private readonly int _height;
    private Matrix4x4 _view;
    private Matrix4x4 _viewProjection;
    private bool _frameReady;

    internal HybridReflections(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        _width = width;
        _height = height;
        _ = checked(width * height);
    }

    internal int ScreenHits { get; private set; }
    internal int TracedHits { get; private set; }
    internal int PlanarHits { get; private set; }
    internal int Misses { get; private set; }

    internal Vector3 Sample(
        DynamicWorld world,
        in RayHit hit,
        Vector3 view,
        ReadOnlySpan<RayHit> hits,
        ReadOnlySpan<Vector3> shaded,
        uint seed,
        bool planar)
    {
        Vector3 normal = NormalizeOrZero(hit.Normal);
        view = NormalizeOrZero(view);
        if (normal == Vector3.Zero || view == Vector3.Zero)
        {
            return world.Scene.Environment;
        }

        if (Vector3.Dot(normal, view) < 0f)
        {
            normal = -normal;
        }

        return Sample(world, hit, view, Vector3.Reflect(-view, normal), hits, shaded, seed, planar);
    }

    internal void BeginFrame(in CameraState camera)
    {
        float aspect = (float)_width / _height;
        _view = Matrix4x4.CreateLookAt(camera.Position, camera.Target, camera.Up);
        _viewProjection = _view * camera.CreateProjectionMatrix(aspect);
        if (!Matrix4x4.Invert(_viewProjection, out _))
        {
            throw new ArgumentException("Camera view-projection matrix must be invertible.", nameof(camera));
        }

        ScreenHits = 0;
        TracedHits = 0;
        PlanarHits = 0;
        Misses = 0;
        _frameReady = true;
    }

    internal Vector3 Sample(
        DynamicWorld world,
        in RayHit hit,
        Vector3 view,
        Vector3 direction,
        ReadOnlySpan<RayHit> hits,
        ReadOnlySpan<Vector3> shaded,
        uint seed,
        bool planar)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!_frameReady)
        {
            throw new InvalidOperationException("BeginFrame must be called before sampling reflections.");
        }
        if (hits.Length != shaded.Length)
        {
            throw new ArgumentException("Current-frame hits and shaded colors must have matching lengths.");
        }

        if (!TryGetReflectionRay(in hit, direction, out RaySegment ray))
        {
            Misses++;
            return world.Scene.Environment;
        }

        if (!planar &&
            hits.Length == checked(_width * _height) &&
            TryScreenTrace(in hit, in ray, hits, shaded, out Vector3 screenColor))
        {
            ScreenHits++;
            return screenColor;
        }

        if (world.Rays.Trace(in ray, out RayHit reflectedHit))
        {
            Vector3 radiance = world.Shade(in reflectedHit, -ray.Direction, seed, samples: 1);
            if (IsFinite(radiance))
            {
                if (planar)
                {
                    PlanarHits++;
                }
                else
                {
                    TracedHits++;
                }

                return radiance;
            }
        }

        Misses++;
        return world.Scene.Environment;
    }

    private bool TryScreenTrace(
        in RayHit source,
        in RaySegment ray,
        ReadOnlySpan<RayHit> hits,
        ReadOnlySpan<Vector3> shaded,
        out Vector3 color)
    {
        color = default;
        float distance = 0.03f;
        float previousDistance = distance;
        for (int step = 0; step < MaximumMarchSteps && distance < MaximumRayDistance; step++)
        {
            Vector3 position = ray.Origin + (ray.Direction * distance);
            if (!TryProject(position, out int x, out int y, out float rayDepth))
            {
                distance *= 1.18f;
                continue;
            }

            int pixel = (y * _width) + x;
            RayHit candidate = hits[pixel];
            if (candidate.Distance > 0f && float.IsFinite(candidate.Distance) && IsFinite(candidate.Position))
            {
                float sceneDepth = -Vector3.Transform(candidate.Position, _view).Z;
                float tolerance = MathF.Max(0.025f, sceneDepth * 0.0125f);
                float depthDelta = rayDepth - sceneDepth;

                if (depthDelta >= -tolerance && depthDelta <= tolerance * 2f)
                {
                    if (distance > previousDistance + 0.01f &&
                        IsScreenCandidateContinuous(x, y, candidate, hits) &&
                        !(candidate.InstanceId == source.InstanceId && candidate.PrimitiveIndex == source.PrimitiveIndex) &&
                        IsFinite(shaded[pixel]))
                    {
                        color = shaded[pixel];
                        return true;
                    }
                }
                else if (depthDelta > tolerance * 2f)
                {
                    // The visible surface is in front of the reflected ray; farther screen pixels are occluded.
                    return false;
                }
            }

            previousDistance = distance;
            distance += MathF.Max(0.035f, distance * 0.12f);
        }

        return false;
    }

    private bool IsScreenCandidateContinuous(int x, int y, in RayHit center, ReadOnlySpan<RayHit> hits)
    {
        float centerDepth = -Vector3.Transform(center.Position, _view).Z;
        Vector3 centerNormal = NormalizeOrZero(center.Normal);
        int consistentNeighbors = 0;
        int examinedNeighbors = 0;
        foreach ((int offsetX, int offsetY) in NeighborOffsets)
        {
            int neighborX = x + offsetX;
            int neighborY = y + offsetY;
            if ((uint)neighborX >= (uint)_width || (uint)neighborY >= (uint)_height)
            {
                continue;
            }

            examinedNeighbors++;
            RayHit neighbor = hits[(neighborY * _width) + neighborX];
            if (!(neighbor.Distance > 0f) || !IsFinite(neighbor.Position))
            {
                continue;
            }

            float neighborDepth = -Vector3.Transform(neighbor.Position, _view).Z;
            Vector3 neighborNormal = NormalizeOrZero(neighbor.Normal);
            float depthTolerance = MathF.Max(0.04f, centerDepth * 0.025f);
            if (MathF.Abs(neighborDepth - centerDepth) <= depthTolerance &&
                Vector3.Dot(centerNormal, neighborNormal) >= 0.75f)
            {
                consistentNeighbors++;
            }
        }

        return examinedNeighbors > 0 && consistentNeighbors >= Math.Min(MinimumContinuousNeighbors, examinedNeighbors);
    }

    private bool TryProject(Vector3 position, out int x, out int y, out float depth)
    {
        Vector4 clip = Vector4.Transform(new Vector4(position, 1f), _viewProjection);
        if (!IsFinite(clip) || clip.W <= 1e-6f)
        {
            x = y = 0;
            depth = 0f;
            return false;
        }

        float inverseW = 1f / clip.W;
        float ndcX = clip.X * inverseW;
        float ndcY = clip.Y * inverseW;
        float ndcZ = clip.Z * inverseW;
        if (ndcX < -1f || ndcX >= 1f || ndcY <= -1f || ndcY > 1f || ndcZ < 0f || ndcZ > 1f)
        {
            x = y = 0;
            depth = 0f;
            return false;
        }

        x = (int)((ndcX * 0.5f + 0.5f) * _width);
        y = (int)((0.5f - ndcY * 0.5f) * _height);
        depth = -Vector3.Transform(position, _view).Z;
        return (uint)x < (uint)_width && (uint)y < (uint)_height && depth > 0f && float.IsFinite(depth);
    }

    private static bool TryGetReflectionRay(in RayHit hit, Vector3 direction, out RaySegment ray)
    {
        ray = default;
        Vector3 normal = NormalizeOrZero(hit.Normal);
        if (normal == Vector3.Zero)
        {
            normal = NormalizeOrZero(hit.GeometricNormal);
        }

        direction = NormalizeOrZero(direction);
        if (normal == Vector3.Zero || direction == Vector3.Zero || !IsFinite(hit.Position))
        {
            return false;
        }

        if (Vector3.Dot(normal, direction) <= 0f)
        {
            return false;
        }

        Vector3 origin = hit.Position + normal * (Vector3.Dot(direction, normal) >= 0f ? SurfaceBias : -SurfaceBias);
        ray = new RaySegment(origin, direction, 0f, MaximumRayDistance);
        return true;
    }

    private static Vector3 NormalizeOrZero(Vector3 value)
    {
        float lengthSquared = value.LengthSquared();
        return float.IsFinite(lengthSquared) && lengthSquared > 1e-12f
            ? value / MathF.Sqrt(lengthSquared)
            : Vector3.Zero;
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool IsFinite(Vector4 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
}
