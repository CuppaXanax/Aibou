using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RadianceProbeCacheTests
{
    [Fact]
    public void Gather_ReusesProbeAndRefinesAtMostOncePerFrame()
    {
        using var world = CreateWorld(
            [CreateTriangle(1u, 0u, 1u, new Vector3(0f, 0f, 0f),
                new Vector3(2f, 0f, 0f), new Vector3(0f, 2f, 0f))],
            [new PathMaterial(1u, new Vector3(0.5f, 0.25f, 1f))],
            new Vector3(2f, 4f, 3f));
        RayHit hit = TraceReceiver(world, new Vector3(0.25f, 0.25f, 1f));
        var cache = new RadianceProbeCache(capacity: 2, spacing: 1f, raysPerProbe: 2);

        cache.BeginFrame(revision: 4, frame: 1);
        Vector3 first = cache.Gather(world, in hit);
        Vector3 second = cache.Gather(world, in hit);

        Assert.Equal(new Vector3(1f, 1f, 3f), first);
        Assert.Equal(first, second);
        Assert.Equal(1, cache.Updates);
        Assert.Equal(1, cache.Hits);

        cache.BeginFrame(revision: 4, frame: 2);
        Assert.Equal(first, cache.Gather(world, in hit));
        Assert.Equal(2, cache.Updates);
        Assert.Equal(2, cache.Hits);
    }

    [Fact]
    public void BeginFrame_RevisionChangeInvalidatesCachedProbes()
    {
        using var world = CreateWorld(
            [CreateTriangle(1u, 0u, 1u, Vector3.Zero, new Vector3(2f, 0f, 0f), new Vector3(0f, 2f, 0f))],
            [new PathMaterial(1u, Vector3.One)],
            Vector3.One);
        RayHit hit = TraceReceiver(world, new Vector3(0.25f, 0.25f, 1f));
        var cache = new RadianceProbeCache(capacity: 2, spacing: 1f, raysPerProbe: 4);

        cache.BeginFrame(revision: 10, frame: 1);
        cache.Gather(world, in hit);
        cache.BeginFrame(revision: 11, frame: 2);
        cache.Gather(world, in hit);

        Assert.Equal(2, cache.Updates);
        Assert.Equal(0, cache.Hits);
    }

    [Fact]
    public void Gather_RejectsSpatialReuseAcrossOccludedSurfaceGap()
    {
        using var world = CreateWorld(
            [
                CreateTriangle(1u, 0u, 1u, new Vector3(-2f, -2f, 0f),
                    new Vector3(2f, -2f, 0f), new Vector3(0f, 2f, 0f)),
                CreateTriangle(2u, 0u, 2u, new Vector3(0f, -2f, 0f),
                    new Vector3(0f, 2f, 0f), new Vector3(0f, 0f, 2f))
            ],
            [new PathMaterial(1u, Vector3.One), new PathMaterial(2u, Vector3.Zero)],
            Vector3.One);
        RayHit left = TraceReceiver(world, new Vector3(-0.4f, 0f, 1f));
        RayHit right = TraceReceiver(world, new Vector3(0.4f, 0f, 1f));
        var cache = new RadianceProbeCache(capacity: 4, spacing: 1f, raysPerProbe: 2);

        cache.BeginFrame(revision: 1, frame: 1);
        cache.Gather(world, in left);
        cache.Gather(world, in right);

        Assert.Equal(2, cache.Updates);
        Assert.Equal(0, cache.Hits);
    }

    [Fact]
    public void Gather_LimitsNewAndRefinedProbesToCapacityPerFrame()
    {
        using var world = CreateWorld(
            [CreateTriangle(1u, 0u, 1u, new Vector3(-5f, -1f, 0f),
                new Vector3(5f, -1f, 0f), new Vector3(0f, 5f, 0f))],
            [new PathMaterial(1u, Vector3.One)],
            Vector3.One);
        RayHit first = TraceReceiver(world, new Vector3(-2f, 0f, 1f));
        RayHit second = TraceReceiver(world, new Vector3(2f, 0f, 1f));
        var cache = new RadianceProbeCache(capacity: 1, spacing: 0.5f, raysPerProbe: 4);

        cache.BeginFrame(revision: 1, frame: 1);
        cache.Gather(world, in first);
        Assert.Equal(Vector3.Zero, cache.Gather(world, in second));
        Assert.Equal(1, cache.Updates);

        cache.BeginFrame(revision: 1, frame: 2);
        cache.Gather(world, in second);
        Assert.Equal(2, cache.Updates);
    }

    [Fact]
    public void Gather_DoesNotAddSecondaryEmitterEmissionAgain()
    {
        using var world = CreateWorld(
            [
                CreateTriangle(1u, 0u, 1u, Vector3.Zero,
                    new Vector3(2f, 0f, 0f), new Vector3(0f, 2f, 0f)),
                CreateTriangle(2u, 0u, 2u, new Vector3(-1_000_000f, -1_000_000f, 1f),
                    new Vector3(0f, 1_000_000f, 1f), new Vector3(1_000_000f, -1_000_000f, 1f))
            ],
            [
                new PathMaterial(1u, Vector3.One),
                new PathMaterial(2u, Vector3.Zero, Emission: new Vector3(8f))
            ],
            Vector3.Zero);
        RayHit receiver = TraceReceiver(world, new Vector3(0.25f, 0.25f, 0.5f));
        var cache = new RadianceProbeCache(capacity: 1, spacing: 1f, raysPerProbe: 32);

        cache.BeginFrame(revision: 1, frame: 1);

        Assert.Equal(Vector3.Zero, cache.Gather(world, in receiver));
    }

    [Fact]
    public void Gather_DoesNotAllocateAfterConstruction()
    {
        using var world = CreateWorld(
            [CreateTriangle(1u, 0u, 1u, Vector3.Zero, new Vector3(2f, 0f, 0f), new Vector3(0f, 2f, 0f))],
            [new PathMaterial(1u, Vector3.One)],
            Vector3.One);
        RayHit hit = TraceReceiver(world, new Vector3(0.25f, 0.25f, 1f));
        var cache = new RadianceProbeCache(capacity: 4, spacing: 1f, raysPerProbe: 1);

        cache.BeginFrame(revision: 1, frame: 0);
        cache.Gather(world, in hit);
        for (ulong frame = 1; frame <= 16; frame++)
        {
            cache.BeginFrame(revision: 1, frame);
            cache.Gather(world, in hit);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (ulong frame = 17; frame <= 144; frame++)
        {
            cache.BeginFrame(revision: 1, frame);
            cache.Gather(world, in hit);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static DynamicWorld CreateWorld(
        RayTriangle[] triangles,
        PathMaterial[] materials,
        Vector3 environment) =>
        new(new PathScene(triangles, materials, environment), Array.Empty<PointLight>(), Array.Empty<SpotLight>());

    private static RayHit TraceReceiver(DynamicWorld world, Vector3 position)
    {
        var ray = new RaySegment(position, -Vector3.UnitZ, 0f, 10f);
        Assert.True(world.Rays.Trace(in ray, out RayHit hit));
        return hit;
    }

    private static RayTriangle CreateTriangle(
        uint instanceId,
        uint primitiveIndex,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c)
    {
        static RayVertex Vertex(Vector3 position) =>
            new(position, Vector3.UnitZ, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);

        return new RayTriangle(
            instanceId,
            primitiveIndex,
            Vertex(a),
            Vertex(b),
            Vertex(c),
            new RaySurface(materialId, TwoSided: true));
    }
}
