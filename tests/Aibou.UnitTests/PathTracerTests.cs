using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathTracerTests
{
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
    public void ShaderArchiveRequiresExplicitHardwareProfile()
    {
        var options = new RendererOptions { UseDefault3DPasses = false };
        bool Includes(bool rt, bool sm66) => RendererBuiltInShaderRequests.ForRenderer(options,
            new RendererShaderTier("test", rayTracing: rt, shaderModel66: sm66), RhiShaderTarget.Hlsl6_6)
            .Any(request => request.EntryPoint == "PathTraceCS");
        Assert.False(Includes(true, true));
        options.EnablePathTracing = true;
        Assert.False(Includes(false, true));
        Assert.False(Includes(true, false));
        Assert.True(Includes(true, true));
    }

    private static PathScene CreateScene(float emission)
    {
        static RayVertex Vertex(float x, float y) =>
            new(new Vector3(x, y, 0), Vector3.UnitZ, Vector4.UnitX, Vector2.Zero, Vector4.One);
        var triangle = new RayTriangle(1, 0, Vertex(-1, -1), Vertex(1, -1), Vertex(0, 1), new RaySurface(1));
        return new PathScene([triangle], [new PathMaterial(1, Vector3.Zero, Emission: new Vector3(emission))], Vector3.Zero);
    }
}
