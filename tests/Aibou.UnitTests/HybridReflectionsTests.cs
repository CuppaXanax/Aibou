using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class HybridReflectionsTests
{
    private const int Width = 32;
    private const int Height = 32;

    [Fact]
    public void Sample_UsesContinuousScreenSpaceHitBeforeTracing()
    {
        Vector3 expected = new(2f, 3f, 4f);
        using DynamicWorld world = CreateWorld(emission: new Vector3(9f));
        var reflections = new HybridReflections(Width, Height);
        CameraState camera = CreateCamera();
        reflections.BeginFrame(in camera);

        RayHit[] hits = CreateScreenHits();
        Vector3[] shaded = new Vector3[hits.Length];
        for (int y = 13; y <= 19; y++)
        {
            for (int x = 9; x <= 15; x++)
            {
                shaded[(y * Width) + x] = expected;
            }
        }

        Vector3 result = reflections.Sample(
            world,
            CreateSourceHit(),
            -Vector3.UnitZ,
            hits,
            shaded,
            seed: 7u,
            planar: false);

        Assert.Equal(expected, result);
        Assert.Equal(1, reflections.ScreenHits);
        Assert.Equal(0, reflections.TracedHits);
        Assert.Equal(0, reflections.Misses);
    }

    [Fact]
    public void Sample_RejectsThinScreenEdgeAndFallsBackToRayTrace()
    {
        Vector3 emission = new(5f, 2f, 1f);
        using DynamicWorld world = CreateWorld(emission);
        var reflections = new HybridReflections(Width, Height);
        CameraState camera = CreateCamera();
        reflections.BeginFrame(in camera);

        RayHit[] hits = new RayHit[Width * Height];
        Vector3[] shaded = new Vector3[hits.Length];
        int pixel = (Height / 2 * Width) + 14;
        hits[pixel] = CreateTargetHit(new Vector3(-(((14.5f / Width) * 2f) - 1f), 1f - ((16.5f / Height) * 2f), 1f));
        shaded[pixel] = Vector3.One;

        Vector3 result = reflections.Sample(
            world,
            CreateSourceHit(),
            -Vector3.UnitZ,
            hits,
            shaded,
            seed: 8u,
            planar: false);

        Assert.Equal(emission, result);
        Assert.Equal(0, reflections.ScreenHits);
        Assert.Equal(1, reflections.TracedHits);
    }

    [Fact]
    public void Sample_OrthographicPlanarReflectionUsesExactTraceAndPreservesParallax()
    {
        Vector3 emission = new(6f, 4f, 2f);
        using DynamicWorld world = CreateWorld(emission);
        var reflections = new HybridReflections(Width, Height);
        CameraState camera = CreateCamera();
        camera.ProjectionType = CameraProjectionType.Orthographic;
        camera.OrthographicHeight = 4f;
        reflections.BeginFrame(in camera);

        RayHit[] hits = CreateScreenHits();
        Vector3[] shaded = Enumerable.Repeat(new Vector3(90f), hits.Length).ToArray();
        Vector3 result = reflections.Sample(
            world,
            CreateSourceHit(),
            -Vector3.UnitZ,
            hits,
            shaded,
            seed: 9u,
            planar: true);

        Assert.Equal(emission, result);
        Assert.Equal(0, reflections.ScreenHits);
        Assert.Equal(1, reflections.PlanarHits);
        Assert.Equal(0, reflections.Misses);
    }

    [Fact]
    public void Sample_ReturnsEnvironmentAndCountsMissWhenTraceLeavesScene()
    {
        Vector3 environment = new(0.2f, 0.4f, 0.8f);
        using var world = new DynamicWorld(new PathScene([], [], environment), [], []);
        var reflections = new HybridReflections(Width, Height);
        CameraState camera = CreateCamera();
        reflections.BeginFrame(in camera);

        Vector3 result = reflections.Sample(
            world,
            CreateSourceHit(),
            -Vector3.UnitZ,
            ReadOnlySpan<RayHit>.Empty,
            ReadOnlySpan<Vector3>.Empty,
            seed: 10u,
            planar: false);

        Assert.Equal(environment, result);
        Assert.Equal(0, reflections.ScreenHits);
        Assert.Equal(0, reflections.TracedHits);
        Assert.Equal(1, reflections.Misses);
    }

    [Fact]
    public void BeginFrame_ResetsPathCounters()
    {
        using DynamicWorld world = CreateWorld(new Vector3(3f));
        var reflections = new HybridReflections(Width, Height);
        CameraState camera = CreateCamera();
        reflections.BeginFrame(in camera);
        reflections.Sample(
            world,
            CreateSourceHit(),
            -Vector3.UnitZ,
            ReadOnlySpan<RayHit>.Empty,
            ReadOnlySpan<Vector3>.Empty,
            seed: 11u,
            planar: false);
        Assert.Equal(1, reflections.TracedHits);

        reflections.BeginFrame(in camera);

        Assert.Equal(0, reflections.ScreenHits);
        Assert.Equal(0, reflections.TracedHits);
        Assert.Equal(0, reflections.PlanarHits);
        Assert.Equal(0, reflections.Misses);
    }

    private static DynamicWorld CreateWorld(Vector3 emission, Vector3? environment = null)
    {
        RayVertex Vertex(Vector3 position) =>
            new(position, Vector3.UnitX, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);

        RayTriangle target = new(
            2u,
            0u,
            Vertex(new Vector3(0.3f, -5f, 0.1f)),
            Vertex(new Vector3(0.3f, 5f, 0.1f)),
            Vertex(new Vector3(0.3f, 0f, 5f)),
            new RaySurface(2u, TwoSided: true));
        PathMaterial[] materials = [new PathMaterial(2u, Vector3.Zero, Emission: emission)];
        var scene = new PathScene([target], materials, environment ?? Vector3.Zero);
        return new DynamicWorld(scene, Array.Empty<PointLight>(), Array.Empty<SpotLight>());
    }

    private static CameraState CreateCamera() => new()
    {
        Position = Vector3.Zero,
        Target = Vector3.UnitZ,
        Up = Vector3.UnitY,
        FovYRadians = MathF.PI / 2f,
        NearPlane = 0.1f,
        FarPlane = 100f,
        ViewportWidth = Width,
        ViewportHeight = Height
    };

    private static RayHit[] CreateScreenHits()
    {
        RayHit[] hits = new RayHit[Width * Height];
        for (int y = 13; y <= 19; y++)
        {
            for (int x = 9; x <= 15; x++)
            {
                float screenX = -(((x + 0.5f) / Width * 2f) - 1f);
                float screenY = 1f - ((y + 0.5f) / Height * 2f);
                hits[(y * Width) + x] = CreateTargetHit(new Vector3(screenX, screenY, 1f));
            }
        }

        return hits;
    }

    private static RayHit CreateSourceHit() => new(
        1u, 0u, 1u, 1f, Vector2.Zero, new Vector3(0f, 0f, 1f),
        Vector3.Normalize(new Vector3(1f, 0f, -1f)),
        Vector3.Normalize(new Vector3(1f, 0f, -1f)),
        Vector4.Zero, Vector2.Zero, Vector4.One, true, 0f, 1f);

    private static RayHit CreateTargetHit(Vector3 position) => new(
        2u, 0u, 2u, 0.3f, Vector2.Zero, position,
        Vector3.UnitX, Vector3.UnitX, Vector4.Zero, Vector2.Zero, Vector4.One, true, 0f, 1f);
}
