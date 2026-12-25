using System.Numerics;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicTransmissionTests
{
    [Fact]
    public void Resolve_CompositesStackedOrdinaryTransparency()
    {
        const uint frontId = 1;
        const uint backId = 2;
        Vector3 frontRadiance = new(1f, 0f, 0f);
        Vector3 backEmission = new(0f, 2f, 0f);
        Vector3 environment = new(0f, 0f, 4f);
        RayTriangle[] triangles =
        [
            .. CreatePlane(frontId, 1u, z: 0f),
            .. CreatePlane(backId, 2u, z: -1f)
        ];
        PathMaterial[] materials =
        [
            new(frontId, Vector3.Zero),
            new(backId, Vector3.Zero, Emission: backEmission)
        ];
        DynamicSurface[] surfaces =
        [
            new(frontId, Opacity: 0.5f),
            new(backId, Opacity: 0.25f)
        ];
        using var world = CreateWorld(triangles, materials, surfaces, environment);
        RayHit hit = TracePrimary(world);

        Vector3 actual = DynamicTransmission.Resolve(
            world, in hit, Vector3.UnitZ, frontRadiance, seed: 7u, maxLayers: 4);
        Vector3 expected = (frontRadiance * 0.5f)
            + ((backEmission * 0.25f + environment * 0.75f) * 0.5f);

        AssertVectorClose(expected, actual);
    }

    [Fact]
    public void Resolve_AbsorbsColoredLightBetweenFrontAndTwoSidedRearExit()
    {
        const uint glassId = 10;
        const uint blockerId = 11;
        Vector3 environment = Vector3.One;
        Vector3 absorption = new(0.5f, 1f, 1.5f);
        RayTriangle[] triangles =
        [
            .. CreatePlane(glassId, 10u, z: 0f),
            .. CreatePlane(glassId, 11u, z: -2f, reverseWinding: true),
            .. CreatePlane(blockerId, 12u, z: 2f)
        ];
        PathMaterial[] materials =
        [
            new(glassId, Vector3.Zero),
            new(blockerId, Vector3.Zero)
        ];
        DynamicSurface[] surfaces =
        [
            new(glassId, Opacity: 0f, IndexOfRefraction: 1.5f, Absorption: absorption),
            new(blockerId)
        ];
        using var world = CreateWorld(triangles, materials, surfaces, environment);
        RayHit hit = TracePrimary(world);

        Vector3 actual = DynamicTransmission.Resolve(
            world, in hit, Vector3.UnitZ, Vector3.Zero, seed: 11u, maxLayers: 2);
        Vector3 expected = 0.96f * new Vector3(
            MathF.Exp(-absorption.X * 2f),
            MathF.Exp(-absorption.Y * 2f),
            MathF.Exp(-absorption.Z * 2f));

        AssertVectorClose(expected, actual, tolerance: 0.001f);
    }

    [Fact]
    public void Resolve_OpaqueLayerBlocksBackgroundAfterTransparentPrimary()
    {
        const uint glassId = 20;
        const uint blockerId = 21;
        Vector3 blockerEmission = new(2f, 3f, 4f);
        RayTriangle[] triangles =
        [
            .. CreatePlane(glassId, 20u, z: 0f),
            .. CreatePlane(blockerId, 21u, z: -1f)
        ];
        PathMaterial[] materials =
        [
            new(glassId, Vector3.Zero),
            new(blockerId, Vector3.Zero, Emission: blockerEmission)
        ];
        DynamicSurface[] surfaces =
        [
            new(glassId, Opacity: 0f),
            new(blockerId)
        ];
        using var world = CreateWorld(triangles, materials, surfaces, new Vector3(50f));
        RayHit hit = TracePrimary(world);

        Vector3 actual = DynamicTransmission.Resolve(
            world, in hit, Vector3.UnitZ, new Vector3(8f), seed: 17u, maxLayers: 4);

        AssertVectorClose(blockerEmission, actual);
    }

    [Fact]
    public void ObliqueGlassBendsRayOntoNarrowEmitterMissedByOrdinaryTransparency()
    {
        // sin(theta) = 0.6 in air, 0.4 in glass: at z=-2 the ray lands at x=0.873 instead of 1.5.
        static RayVertex Vertex(float x, float y) =>
            new(new Vector3(x, y, -2f), Vector3.UnitZ, Vector4.UnitX, Vector2.Zero, Vector4.One);
        RayTriangle[] triangles =
        [
            .. CreatePlane(1, 1, 0f),
            new RayTriangle(2, 0, Vertex(0.75f, -0.1f), Vertex(1f, -0.1f), Vertex(0.875f, 0.1f), new RaySurface(2))
        ];
        PathMaterial[] materials = [new(1, Vector3.Zero), new(2, Vector3.Zero, Emission: Vector3.UnitX)];
        var ray = new RaySegment(new Vector3(-0.75f, 0f, 1f), new Vector3(0.6f, 0f, -0.8f), 0f, 10f);
        Vector3 Sample(float ior)
        {
            using var world = CreateWorld(triangles, materials, [new DynamicSurface(1, 0f, ior)], Vector3.Zero);
            Assert.True(world.Rays.Trace(ray, out RayHit hit));
            return DynamicTransmission.Resolve(world, hit, -ray.Direction, Vector3.Zero, 7, 4);
        }

        Assert.Equal(Vector3.Zero, Sample(1f));
        AssertVectorClose(new Vector3(0.9596928f, 0f, 0f), Sample(1.5f));
    }

    [Fact]
    public void Resolve_TotalInternalReflectionReturnsSurfaceReflection()
    {
        const uint glassId = 30;
        const uint emitterId = 31;
        Vector3 reflectedEmission = new(0.4f, 0.7f, 1.2f);
        RayTriangle[] triangles =
        [
            .. CreatePlane(glassId, 30u, z: 0f),
            .. CreatePlane(emitterId, 31u, z: -2f, reverseWinding: true)
        ];
        PathMaterial[] materials =
        [
            new(glassId, Vector3.Zero),
            new(emitterId, Vector3.Zero, Emission: reflectedEmission)
        ];
        DynamicSurface[] surfaces =
        [
            new(glassId, Opacity: 0f, IndexOfRefraction: 1.5f),
            new(emitterId)
        ];
        using var world = CreateWorld(triangles, materials, surfaces, new Vector3(100f));
        Vector3 incident = Vector3.Normalize(new Vector3(0.9f, 0f, MathF.Sqrt(0.19f)));
        var primary = new RaySegment(new Vector3(-1.9f, 0f, -1f), incident, 0f, 10f);
        Assert.True(world.Rays.Trace(in primary, out RayHit hit));
        Vector3 actual = DynamicTransmission.Resolve(
            world, in hit, -incident, Vector3.Zero, seed: 23u, maxLayers: 4);

        AssertVectorClose(reflectedEmission, actual);
    }

    [Fact]
    public void Resolve_IorOneUsesOpacityToBlendAgainstBackground()
    {
        const uint surfaceId = 40;
        Vector3 surfaceRadiance = new(1f, 2f, 3f);
        Vector3 environment = new(5f, 4f, 2f);
        RayTriangle[] triangles = [.. CreatePlane(surfaceId, 40u, z: 0f)];
        PathMaterial[] materials = [new(surfaceId, Vector3.Zero)];
        DynamicSurface[] surfaces = [new(surfaceId, Opacity: 0.25f, IndexOfRefraction: 1f)];
        using var world = CreateWorld(triangles, materials, surfaces, environment);
        RayHit hit = TracePrimary(world);

        Vector3 actual = DynamicTransmission.Resolve(
            world, in hit, Vector3.UnitZ, surfaceRadiance, seed: 29u, maxLayers: 2);
        Vector3 expected = (surfaceRadiance * 0.25f) + (environment * 0.75f);

        AssertVectorClose(expected, actual);
    }

    private static DynamicWorld CreateWorld(
        RayTriangle[] triangles,
        PathMaterial[] materials,
        DynamicSurface[] surfaces,
        Vector3 environment)
    {
        var scene = new PathScene(triangles, materials, environment);
        return new DynamicWorld(scene, [], [], surfaces);
    }

    private static RayHit TracePrimary(DynamicWorld world)
    {
        var ray = new RaySegment(new Vector3(0.2f, 0.1f, 1f), -Vector3.UnitZ, 0f, 10f);
        Assert.True(world.Rays.Trace(in ray, out RayHit hit));
        return hit;
    }

    private static RayTriangle[] CreatePlane(uint materialId, uint instanceId, float z, bool reverseWinding = false)
    {
        Vector3 a = new(-20f, -20f, z);
        Vector3 b = new(20f, -20f, z);
        Vector3 c = new(20f, 20f, z);
        Vector3 d = new(-20f, 20f, z);
        Vector3 normal = reverseWinding ? -Vector3.UnitZ : Vector3.UnitZ;

        RayVertex Vertex(Vector3 position) => new(
            position,
            normal,
            new Vector4(1f, 0f, 0f, 1f),
            Vector2.Zero,
            Vector4.One);

        RayVertex va = Vertex(a);
        RayVertex vb = Vertex(b);
        RayVertex vc = Vertex(c);
        RayVertex vd = Vertex(d);
        var surface = new RaySurface(materialId, TwoSided: true);
        return reverseWinding
            ?
            [
                new RayTriangle(instanceId, 0u, va, vc, vb, surface),
                new RayTriangle(instanceId, 1u, va, vd, vc, surface)
            ]
            :
            [
                new RayTriangle(instanceId, 0u, va, vb, vc, surface),
                new RayTriangle(instanceId, 1u, va, vc, vd, surface)
            ];
    }

    private static void AssertVectorClose(Vector3 expected, Vector3 actual, float tolerance = 1e-5f)
    {
        Assert.InRange(MathF.Abs(expected.X - actual.X), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Y - actual.Y), 0f, tolerance);
        Assert.InRange(MathF.Abs(expected.Z - actual.Z), 0f, tolerance);
    }
}
