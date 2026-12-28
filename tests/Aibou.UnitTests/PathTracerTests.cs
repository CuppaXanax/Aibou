using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathTracerTests
{
    [Fact]
    public void ContinuingLayerAveragesMatchesOneContinuousSampleSequence()
    {
        using var tracer = new PathTracer(CreateScene(2), new PathCamera(CameraState.CreateDefault(8, 8)), 8, 8);
        var expected = new PathLayers[30];
        var resumed = new PathLayers[30];
        tracer.RenderTile(1, 2, 6, 5, 19, 1, 1, 1, expected);
        tracer.RenderTile(1, 2, 6, 5, 5, 1, 1, 1, resumed);
        tracer.AccumulateTile(1, 2, 6, 5, 5, 19, 1, 1, 1, resumed);
        Assert.Equal(expected, resumed);
        Assert.Throws<ArgumentOutOfRangeException>(() => tracer.AccumulateTile(1, 2, 6, 5, 5, 5, 1, 1, 1, resumed));
    }

    [Fact]
    public void LayerTilesUseFilmCoordinatesAndSeparateFirstHitCoverageFromLight()
    {
        using var tracer = new PathTracer(CreateScene(2), new PathCamera(CameraState.CreateDefault(8, 8)), 8, 8);
        var film = tracer.CreateFilm();
        for (int i = 0; i < 8; i++)
        {
            tracer.RenderSample(film);
        }

        var pixels = new PathLayers[64];
        Parallel.For(0, 8, y => tracer.RenderTile(0, y, 8, 1, 8, 1, 1, 1, pixels.AsSpan(y * 8, 8)));
        Assert.Contains(pixels, p => p.Mask > 0 && p.Mask < 1 && p.Depth > 0);
        for (int i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            Assert.InRange(Vector3.Distance(film.Pixels[i], p.Beauty), 0, 1e-6f);
            Assert.Equal(p.Beauty, p.LightGroup);
            Assert.Equal(Vector3.Zero, p.OtherLights);
            Assert.Equal(p.Mask * 2, p.Beauty.X);
        }
        tracer.RenderTile(2, 2, 4, 4, 8, 2, 2, 3, pixels);
        Assert.Contains(pixels[..16], p => p.Mask == 0 && p.OtherLights.X > 0 && p.LightGroup == Vector3.Zero);
        Assert.Throws<ArgumentException>(() => tracer.RenderTile(7, 0, 2, 1, 1, 1, 1, 1, pixels));
    }

    [Fact]
    public void ResumeKeepsPerPixelSequencesAndRejectsChangedTransport()
    {
        var camera = new PathCamera(CameraState.CreateDefault(8, 8));
        var scene = CreateScene(2f);
        using var tracer = new PathTracer(scene, camera, 8, 8);
        PathFilm film = tracer.CreateFilm();
        tracer.RenderSample(film);
        using var checkpoint = new MemoryStream();
        film.Save(checkpoint);
        checkpoint.Position = 0;
        using var restarted = new PathTracer(CreateScene(2f), camera, 8, 8);
        PathFilm resumed = PathFilm.Load(checkpoint, restarted.Fingerprint);
        for (int i = 0; i < 8; i++)
        {
            tracer.RenderSample(film);
            restarted.RenderSample(resumed);
        }

        Assert.True(film.Pixels.SequenceEqual(resumed.Pixels));
        Assert.Contains(film.Pixels.ToArray(), pixel => pixel.X > 0f && pixel.X < 2f);
        using var changed = new PathTracer(CreateScene(3f), camera, 8, 8);
        Assert.Throws<ArgumentException>(() => changed.RenderSample(resumed));
        using var moved = new PathTracer(scene, camera with { ShutterTranslation = Vector3.UnitX }, 8, 8);
        Assert.Throws<ArgumentException>(() => moved.RenderSample(resumed));
        using var reseeded = new PathTracer(scene, camera, 8, 8, seed: 42);
        Assert.Throws<ArgumentException>(() => reseeded.RenderSample(resumed));
    }

    [Fact]
    public void AdaptiveSamplingStopsConstantPixelsAndFixedSamplingCanContinueWithoutAllocations()
    {
        var scene = new PathScene([], [], new Vector3(3f, 2f, 1f));
        using var tracer = new PathTracer(scene, new PathCamera(CameraState.CreateDefault()), 4, 3);
        PathFilm film = tracer.CreateFilm();
        Assert.Equal(12, tracer.RenderSample(film, 2, 8, 0.01f));
        Assert.Equal(12, tracer.RenderSample(film, 2, 8, 0.01f));
        Assert.Equal(0, tracer.RenderSample(film, 2, 8, 0.01f));
        tracer.RenderSample(film);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int active = tracer.RenderSample(film);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(12, active);
        Assert.Equal(4, film.SampleCount(0));
        Assert.Equal(scene.Environment, film.Pixels[0]);
    }

    [Fact]
    public void ProgressiveFilmAccumulatesAndResumesDenoiserAovs()
    {
        using var tracer = new PathTracer(CreateScene(2f), new PathCamera(CameraState.CreateDefault(8, 8)), 8, 8);
        PathFilm film = tracer.CreateFilm();
        for (int i = 0; i < 5; i++)
        {
            tracer.RenderSample(film);
        }

        Assert.Contains(film.Depth.ToArray(), depth => depth > 0f);
        Assert.Contains(film.WorldNormal.ToArray(), normal => normal.LengthSquared() > 0.5f);
        Assert.Contains(film.Direct.ToArray(), direct => direct.X > 0f);
        for (int i = 0; i < film.Pixels.Length; i++)
        {
            Assert.InRange(Vector3.Distance(film.Pixels[i], film.Direct[i] + film.Indirect[i]), 0f, 1e-5f);
        }

        using var checkpoint = new MemoryStream();
        film.Save(checkpoint);
        checkpoint.Position = 0;
        PathFilm resumed = PathFilm.Load(checkpoint, film.Fingerprint);
        Assert.True(film.Albedo.SequenceEqual(resumed.Albedo));
        Assert.True(film.WorldNormal.SequenceEqual(resumed.WorldNormal));
        Assert.True(film.Direct.SequenceEqual(resumed.Direct));
        Assert.True(film.Indirect.SequenceEqual(resumed.Indirect));
        Assert.True(film.Depth.SequenceEqual(resumed.Depth));
    }

    [Fact]
    public void CpuPathTracer_TransmitsThroughGlassAndAppliesBeerLambertAbsorption()
    {
        RayTriangle[] glassShell =
        [
            GlassPlane(0f, downward: false, primitive: 0),
            GlassPlane(-1f, downward: true, primitive: 1)
        ];
        var glass = new PathMaterial(1, Vector3.One, Roughness: 0.04f)
        {
            Transmission = 1f,
            IndexOfRefraction = 1.5f,
            Absorption = new Vector3(2f, 1f, 0.2f)
        };
        var scene = new PathScene(glassShell, [glass], Vector3.One);
        using var tracer = new PathTracer(scene, new PathCamera(CameraState.CreateDefault(4, 4)), 4, 4, maxBounces: 8);
        PathFilm film = tracer.CreateFilm();
        for (int i = 0; i < 64; i++)
        {
            tracer.RenderSample(film);
        }

        Vector3 average = film.Pixels[5];
        Assert.True(average.X < average.Y && average.Y < average.Z, $"Expected Beer-Lambert tinting, got {average}.");
    }

    [Fact]
    public void ShaderArchiveRequiresExplicitHardwareProfile()
    {
        var options = new RendererOptions { UseDefault3DPasses = false };
        bool Includes(bool rt, bool sm66) => RendererBuiltInShaderRequests.ForRenderer(options,
            new RendererShaderTier("test", rayTracing: rt, shaderModel66: sm66),
            RHIShaderTarget.Hlsl6_6)
            .Any(request => request.EntryPoint == "PathTraceCS");
        Assert.False(Includes(true, true));
        options.EnablePathTracing = true;
        options.AddPathTracing();
        Assert.False(Includes(false, true));
        Assert.False(Includes(true, false));
        Assert.True(Includes(true, true));
        ShaderCompileRequest pathTraceRequest = RendererBuiltInShaderRequests.ForRenderer(
            options,
            new RendererShaderTier("test", rayTracing: true, shaderModel66: true),
            RHIShaderTarget.Hlsl6_6)
            .Single(request => request.Name == "AibouPathTraceCS");
        Assert.Equal("1", pathTraceRequest.Defines!["AIBOU_RAY_QUERY"]);
    }

    private static PathScene CreateScene(float emission)
    {
        static RayVertex Vertex(float x, float y) =>
            new(new Vector3(x, y, 0), Vector3.UnitZ, Vector4.UnitX, Vector2.Zero, Vector4.One);
        var triangle = new RayTriangle(1, 0, Vertex(-1, -1), Vertex(1, -1), Vertex(0, 1), new RaySurface(1));
        return new PathScene([triangle], [new PathMaterial(1, Vector3.Zero, Emission: new Vector3(emission))], Vector3.Zero);
    }

    private static RayTriangle GlassPlane(float z, bool downward, uint primitive)
    {
        Vector3 normal = downward ? -Vector3.UnitZ : Vector3.UnitZ;
        Vector3 a = new(-100f, -100f, z);
        Vector3 b = new(100f, -100f, z);
        Vector3 c = new(0f, 100f, z);
        if (downward)
        {
            (b, c) = (c, b);
        }
        var tangent = new Vector4(Vector3.UnitX, 1f);
        var triangle = new RayTriangle(1, primitive,
            new RayVertex(a, normal, tangent, Vector2.Zero, Vector4.One),
            new RayVertex(b, normal, tangent, Vector2.Zero, Vector4.One),
            new RayVertex(c, normal, tangent, Vector2.Zero, Vector4.One),
            new RaySurface(1, TwoSided: true));
        return triangle;
    }
}
