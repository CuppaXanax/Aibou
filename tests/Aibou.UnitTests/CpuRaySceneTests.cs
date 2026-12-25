using System.Numerics;
using Aibou.Rendering.Rays;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CpuRaySceneTests
{
    [Fact]
    public void TraceAndOccluded_ReturnNearestCoveredHitAndRespectRayBounds()
    {
        RayTriangle[] triangles =
        [
            CreateTriangle(1u, 0u, z: 1f, centerX: 0f, centerY: 0f),
            CreateTriangle(2u, 0u, z: 3f, centerX: 0f, centerY: 0f)
        ];
        using var scene = new CpuRayScene(triangles);
        var ray = new RaySegment(new Vector3(0.25f, 0.25f, 5f), -Vector3.UnitZ, 0f, 10f);

        Assert.True(scene.Trace(in ray, out RayHit hit));
        Assert.Equal(2u, hit.InstanceId);
        Assert.Equal(2f, hit.Distance);
        Assert.Equal(new Vector2(0.25f), hit.Barycentrics);
        Assert.True(scene.Occluded(in ray));

        var clippedRay = ray with { MaxDistance = 1f };
        Assert.False(scene.Trace(in clippedRay, out _));
        Assert.False(scene.Occluded(in clippedRay));
    }

    [Fact]
    public void Trace_ContinuesPastAlphaRejectedNearTriangle()
    {
        RayTriangle[] triangles =
        [
            CreateTriangle(10u, 0u, z: 4f, centerX: 0f, centerY: 0f, alpha: 0f, cutoff: 0.5f),
            CreateTriangle(20u, 0u, z: 2f, centerX: 0f, centerY: 0f),
            CreateTriangle(30u, 0u, z: 1f, centerX: 4f, centerY: 0f),
            CreateTriangle(40u, 0u, z: 1f, centerX: 8f, centerY: 0f),
            CreateTriangle(50u, 0u, z: 1f, centerX: 12f, centerY: 0f),
            CreateTriangle(60u, 0u, z: 1f, centerX: 16f, centerY: 0f)
        ];
        using var scene = new CpuRayScene(triangles);
        var ray = new RaySegment(new Vector3(0.25f, 0.25f, 5f), -Vector3.UnitZ, 0f, 10f);

        Assert.True(scene.Trace(in ray, out RayHit hit));
        Assert.Equal(20u, hit.InstanceId);
        Assert.Equal(3f, hit.Distance);
        Assert.True(scene.Occluded(in ray));
    }

    [Fact]
    public void Refit_UpdatesBoundsAndMaterialWithoutChangingPrimitiveIdentity()
    {
        RayTriangle[] triangles = [CreateTriangle(4u, 7u, z: 1f, centerX: 0f, centerY: 0f)];
        using var scene = new CpuRayScene(triangles);
        var oldRay = new RaySegment(new Vector3(0.25f, 0.25f, 4f), -Vector3.UnitZ, 0f, 8f);
        Assert.True(scene.Trace(in oldRay, out _));

        RayTriangle moved = triangles[0] with
        {
            A = WithPosition(triangles[0].A, new Vector3(9f, 0f, 2f)),
            B = WithPosition(triangles[0].B, new Vector3(10f, 0f, 2f)),
            C = WithPosition(triangles[0].C, new Vector3(9f, 1f, 2f)),
            Surface = triangles[0].Surface with { MaterialId = 88u }
        };
        scene.Refit([moved]);

        Assert.False(scene.Trace(in oldRay, out _));
        var movedRay = new RaySegment(new Vector3(9.25f, 0.25f, 4f), -Vector3.UnitZ, 0f, 8f);
        Assert.True(scene.Trace(in movedRay, out RayHit hit));
        Assert.Equal(4u, hit.InstanceId);
        Assert.Equal(7u, hit.PrimitiveIndex);
        Assert.Equal(88u, hit.MaterialId);
        Assert.Equal(2f, hit.Distance);
        Assert.Throws<ArgumentException>(() => scene.Refit([moved with { PrimitiveIndex = 8u }]));
    }

    [Fact]
    public void Trace_MatchesBruteForceForDeterministicRandomScenesAndRays()
    {
        var random = new Random(0x5EED);
        RayTriangle[] triangles = new RayTriangle[73];
        for (int i = 0; i < triangles.Length; i++)
        {
            float centerX = NextRange(random, -8f, 8f);
            float centerY = NextRange(random, -8f, 8f);
            float z = NextRange(random, -3f, 7f);
            float scale = NextRange(random, 0.15f, 1.25f);
            triangles[i] = CreateTriangle((uint)(i + 1), (uint)i, z, centerX, centerY, scale: scale);
        }

        using var scene = new CpuRayScene(triangles);
        for (int rayIndex = 0; rayIndex < 160; rayIndex++)
        {
            float x;
            float y;
            if (rayIndex < triangles.Length)
            {
                RayTriangle triangle = triangles[rayIndex];
                x = (triangle.A.Position.X + triangle.B.Position.X + triangle.C.Position.X) / 3f;
                y = (triangle.A.Position.Y + triangle.B.Position.Y + triangle.C.Position.Y) / 3f;
            }
            else
            {
                x = NextRange(random, -10f, 10f);
                y = NextRange(random, -10f, 10f);
            }

            float minDistance = NextRange(random, 0f, 1f);
            float maxDistance = NextRange(random, 5f, 15f);
            var ray = new RaySegment(new Vector3(x, y, 12f), -Vector3.UnitZ, minDistance, maxDistance);
            bool expectedFound = BruteForceTrace(triangles, in ray, out RayHit expected);
            bool actualFound = scene.Trace(in ray, out RayHit actual);

            Assert.Equal(expectedFound, actualFound);
            Assert.Equal(expectedFound, scene.Occluded(in ray));
            if (expectedFound)
            {
                Assert.Equal(expected.InstanceId, actual.InstanceId);
                Assert.Equal(expected.PrimitiveIndex, actual.PrimitiveIndex);
                Assert.Equal(expected.MaterialId, actual.MaterialId);
                Assert.Equal(expected.Distance, actual.Distance, 4);
                Assert.Equal(expected.Barycentrics.X, actual.Barycentrics.X, 4);
                Assert.Equal(expected.Barycentrics.Y, actual.Barycentrics.Y, 4);
            }
        }
    }

    [Fact]
    public void TraceAndOccluded_DoNotAllocateAfterWarmup()
    {
        RayTriangle[] triangles =
        [
            CreateTriangle(1u, 0u, z: 1f, centerX: 0f, centerY: 0f),
            CreateTriangle(2u, 0u, z: 2f, centerX: 0f, centerY: 0f),
            CreateTriangle(3u, 0u, z: 3f, centerX: 0f, centerY: 0f),
            CreateTriangle(4u, 0u, z: 4f, centerX: 0f, centerY: 0f),
            CreateTriangle(5u, 0u, z: 5f, centerX: 0f, centerY: 0f)
        ];
        using var scene = new CpuRayScene(triangles);
        var ray = new RaySegment(new Vector3(0.25f, 0.25f, 8f), -Vector3.UnitZ, 0f, 10f);
        for (int i = 0; i < 32; i++)
        {
            scene.Trace(in ray, out _);
            scene.Occluded(in ray);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        int hits = 0;
        for (int i = 0; i < 256; i++)
        {
            if (scene.Trace(in ray, out _))
            {
                hits++;
            }

            if (scene.Occluded(in ray))
            {
                hits++;
            }
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(512, hits);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void ConstructorAndQueries_RejectInvalidInput()
    {
        RayTriangle valid = CreateTriangle(1u, 0u, z: 1f, centerX: 0f, centerY: 0f);
        RayTriangle invalid = valid with { A = WithPosition(valid.A, new Vector3(float.NaN, 0f, 1f)) };
        Assert.Throws<ArgumentException>(() => new CpuRayScene([invalid]));

        using var scene = new CpuRayScene([valid]);
        var invalidRay = new RaySegment(Vector3.Zero, Vector3.UnitX * 2f, 0f, 10f);
        Assert.Throws<ArgumentException>(() => scene.Trace(in invalidRay, out _));
        Assert.Throws<ArgumentException>(() => scene.Occluded(in invalidRay));
    }

    private static bool BruteForceTrace(ReadOnlySpan<RayTriangle> triangles, in RaySegment ray, out RayHit hit)
    {
        bool found = false;
        float closest = ray.MaxDistance;
        hit = default;
        for (int i = 0; i < triangles.Length; i++)
        {
            RayTriangle triangle = triangles[i];
            if (!TryIntersectVertical(in triangle, in ray, closest, out float distance, out Vector2 barycentrics)
                || !RayHitResolver.TryResolve(in triangle, in ray, distance, barycentrics, out RayHit candidate))
            {
                continue;
            }

            if (!found || distance < closest)
            {
                found = true;
                closest = distance;
                hit = candidate;
            }
        }

        return found;
    }

    private static bool TryIntersectVertical(
        in RayTriangle triangle,
        in RaySegment ray,
        float maxDistance,
        out float distance,
        out Vector2 barycentrics)
    {
        distance = 0f;
        barycentrics = default;
        if (ray.Direction.X != 0f || ray.Direction.Y != 0f || ray.Direction.Z != -1f)
        {
            throw new InvalidOperationException("This brute-force fixture expects vertical downward rays.");
        }

        Vector3 a = triangle.A.Position;
        Vector3 b = triangle.B.Position;
        Vector3 c = triangle.C.Position;
        double denominator = ((double)b.X - a.X) * ((double)c.Y - a.Y)
            - ((double)b.Y - a.Y) * ((double)c.X - a.X);
        if (denominator == 0d)
        {
            return false;
        }

        double px = ray.Origin.X;
        double py = ray.Origin.Y;
        double weightB = ((px - a.X) * ((double)c.Y - a.Y) - (py - a.Y) * ((double)c.X - a.X)) / denominator;
        double weightC = (((double)b.X - a.X) * (py - a.Y) - ((double)b.Y - a.Y) * (px - a.X)) / denominator;
        if (weightB < 0d || weightC < 0d || weightB + weightC > 1d)
        {
            return false;
        }

        double t = (double)ray.Origin.Z - a.Z
            - weightB * ((double)b.Z - a.Z)
            - weightC * ((double)c.Z - a.Z);
        if (t < ray.MinDistance || t > Math.Min(ray.MaxDistance, maxDistance))
        {
            return false;
        }

        distance = (float)t;
        barycentrics = new Vector2((float)weightB, (float)weightC);
        return true;
    }

    private static RayTriangle CreateTriangle(
        uint instanceId,
        uint primitiveIndex,
        float z,
        float centerX,
        float centerY,
        float scale = 1f,
        float alpha = 1f,
        float cutoff = 0f)
    {
        RayVertex a = CreateVertex(new Vector3(centerX, centerY, z), Vector2.Zero);
        RayVertex b = CreateVertex(new Vector3(centerX + scale, centerY, z), Vector2.UnitX);
        RayVertex c = CreateVertex(new Vector3(centerX, centerY + scale, z), Vector2.UnitY);
        return new RayTriangle(instanceId, primitiveIndex, a, b, c, new RaySurface(instanceId + 100u, alpha, cutoff, true));
    }

    private static RayVertex CreateVertex(Vector3 position, Vector2 texCoord) =>
        new(position, Vector3.UnitZ, new Vector4(1f, 0f, 0f, 1f), texCoord, Vector4.One);

    private static RayVertex WithPosition(RayVertex vertex, Vector3 position) => vertex with { Position = position };

    private static float NextRange(Random random, float min, float max) =>
        min + ((float)random.NextDouble() * (max - min));
}
