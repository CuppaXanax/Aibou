using System.Diagnostics;
using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

public sealed class DynamicLightingReferenceTests(ITestOutputHelper output)
{
    private const int Width = 20;
    private const int Height = 16;
    private const int ReferenceSamples = 192;
    private const uint Seed = 0xD1A6_2026;

    [Fact]
    public void DynamicFramesTrackIndependentPathReferenceAcrossMotionAndEdits()
    {
        using var renderer = new DynamicLightingRenderer(Width, Height);
        CameraState camera = CreateCamera();
        PathScene initialScene = CreateScene();
        PathScene movedSoftboxScene = CreateScene(softboxX: 1.15f);
        PathScene emissiveScene = CreateScene(softboxX: 1.15f, emissiveStrength: 2.5f);
        PathScene openDoorScene = CreateScene(softboxX: 1.15f, emissiveStrength: 2.5f, doorOpen: true);
        PathScene closedDoorScene = CreateScene(softboxX: 1.15f, emissiveStrength: 2.5f, doorOpen: false);
        (string Name, PathScene Scene, CameraState Camera)[] frames =
        [
            ("initial", initialScene, camera),
            ("softbox motion", movedSoftboxScene, camera),
            ("camera motion", movedSoftboxScene, MoveCamera(camera)),
            ("emissive edit", emissiveScene, MoveCamera(camera)),
            ("door open", openDoorScene, MoveCamera(camera)),
            ("door closed", closedDoorScene, MoveCamera(camera))
        ];

        PathScene? publishedScene = null;
        Vector3[]? initialPixels = null;
        Vector3[]? openDoorPixels = null;
        Vector3[]? previousReference = null;
        Vector3[]? previousPixels = null;
        foreach ((string name, PathScene scene, CameraState frameCamera) in frames)
        {
            if (!ReferenceEquals(scene, publishedScene))
            {
                renderer.SetScene(scene);
                publishedScene = scene;
            }

            Stopwatch dynamicTimer = Stopwatch.StartNew();
            renderer.Render(frameCamera);
            dynamicTimer.Stop();

            Stopwatch referenceTimer = Stopwatch.StartNew();
            Vector3[] reference = RenderReference(scene, frameCamera, ReferenceSamples);
            referenceTimer.Stop();

            Metrics metrics = Compare(renderer.Pixels, reference);
            Vector3[] centered = RenderCenteredReference(scene, frameCamera);
            Metrics transport = Compare(renderer.Pixels, centered);
            output.WriteLine($"{name}: matched-ray energy error={transport.RelativeEnergyError:P2}, RGB RMS={transport.RelativeRgbRms:P2}.");
            Assert.InRange(transport.RelativeEnergyError, 0f, 0.06f);
            Assert.InRange(transport.RelativeRgbRms, 0f, 0.05f);
            if (previousReference is not null && previousPixels is not null)
            {
                float change = RelativeFrameChange(previousPixels, renderer.Pixels);
                float referenceChange = RelativeFrameChange(previousReference, centered);
                output.WriteLine($"Frame change R5/R4={change:P2}/{referenceChange:P2}.");
                Assert.InRange(MathF.Abs(change - referenceChange), 0f, 0.025f);
            }
            previousReference = centered;
            previousPixels = renderer.Pixels.ToArray();
            Assert.True(metrics.ReferenceEnergy > 1e-3f, $"{name}: reference scene unexpectedly has no illumination.");
            Assert.True(
                metrics.RelativeEnergyError < 0.30f,
                $"{name}: dynamic/reference energy error {metrics.RelativeEnergyError:P2} is excessive.");
            Assert.True(
                metrics.RelativeRgbRms < 0.45f,
                $"{name}: dynamic/reference RGB RMS error {metrics.RelativeRgbRms:P2} is excessive.");
            Assert.All(renderer.Pixels.ToArray(), pixel => Assert.True(IsFinite(pixel), $"{name}: non-finite radiance {pixel}."));
            if (name == "initial")
            {
                initialPixels = renderer.Pixels.ToArray();
            }
            else if (name == "softbox motion")
            {
                float change = RelativeFrameChange(initialPixels!, renderer.Pixels);
                Assert.True(change > 0.01f, $"Softbox motion did not measurably change the image ({change:P2}).");
            }
            else if (name == "camera motion")
            {
                Assert.True(renderer.HistoryAccepted > 0, "Camera-only motion discarded all reusable history.");
            }
            else if (name == "door open")
            {
                openDoorPixels = renderer.Pixels.ToArray();
            }
            else if (name == "door closed")
            {
                float change = RelativeFrameChange(openDoorPixels!, renderer.Pixels);
                Assert.True(change > 0.005f, $"Opening/closing the door did not measurably change the image ({change:P2}).");
            }

            output.WriteLine(
                $"{name}: {Width}x{Height}, dynamic={dynamicTimer.Elapsed.TotalMilliseconds:F2} ms, " +
                $"reference={ReferenceSamples} spp {referenceTimer.Elapsed.TotalMilliseconds:F1} ms, " +
                $"reference energy={metrics.ReferenceEnergy:F5}, dynamic energy={metrics.RenderedEnergy:F5}, " +
                $"energy error={metrics.RelativeEnergyError:P2}, RGB RMS={metrics.RelativeRgbRms:P2}, " +
                $"probes updated/hit={renderer.ProbeUpdates}/{renderer.ProbeHits}, " +
                $"history accepted/rejected={renderer.HistoryAccepted}/{renderer.HistoryRejected}.");
        }
    }

    [Fact]
    public void DirectAndIndirectComponentsBothMatchTheirPathTracingEvidence()
    {
        PathScene scene = CreateScene(emissiveStrength: 0f);
        CameraState camera = CreateCamera();
        using var renderer = new DynamicLightingRenderer(Width, Height, lightSamples: 12, probeRays: 32);
        renderer.SetScene(scene);
        renderer.Render(camera, cut: true);

        Vector3[] oneBounce = RenderCenteredReference(scene, camera, maxBounces: 1);
        Vector3[] multipleBounces = RenderCenteredReference(scene, camera, maxBounces: 4);
        ReadOnlySpan<Vector3> total = renderer.Pixels;
        ReadOnlySpan<Vector3> indirect = renderer.Indirect;
        Assert.Equal(Width * Height, total.Length);
        Assert.Equal(total.Length, indirect.Length);

        Vector3[] direct = new Vector3[total.Length];
        Vector3[] referenceIndirect = new Vector3[total.Length];
        for (int i = 0; i < total.Length; i++)
        {
            direct[i] = Vector3.Max(Vector3.Zero, total[i] - indirect[i]);
            referenceIndirect[i] = Vector3.Max(Vector3.Zero, multipleBounces[i] - oneBounce[i]);
        }

        float directEnergy = MeanLuminance(direct);
        float indirectEnergy = MeanLuminance(indirect);
        float referenceDirectEnergy = MeanLuminance(oneBounce);
        float referenceIndirectEnergyValue = MeanLuminance(referenceIndirect);
        Assert.True(referenceDirectEnergy > 1e-3f, "Path reference did not observe direct emitter illumination.");
        Assert.True(referenceIndirectEnergyValue > 1e-4f, "Path reference did not observe a bounced-light contribution.");
        Assert.True(directEnergy > 1e-3f, $"Dynamic direct component is missing ({directEnergy:G5}).");
        Assert.True(indirectEnergy > 1e-5f, $"Dynamic indirect component is missing ({indirectEnergy:G5}).");
        Assert.True(
            RelativeDifference(directEnergy, referenceDirectEnergy) < 0.03f,
            $"Direct energy mismatch: dynamic={directEnergy:G5}, path reference={referenceDirectEnergy:G5}.");
        Assert.True(
            RelativeDifference(indirectEnergy, referenceIndirectEnergyValue) < 0.4f,
            $"Indirect energy mismatch: dynamic={indirectEnergy:G5}, path reference={referenceIndirectEnergyValue:G5}.");

        output.WriteLine(
            $"Direct mean luminance dynamic/reference={directEnergy:F5}/{referenceDirectEnergy:F5}; " +
            $"indirect dynamic/path-difference={indirectEnergy:F5}/{referenceIndirectEnergyValue:F5}; " +
            $"probe hits={renderer.ProbeHits}.");
    }

    [Fact]
    public void DarkSceneRejectsStaleLightingAndStaticFramesReuseHistoryDeterministically()
    {
        using var renderer = new DynamicLightingRenderer(Width, Height);
        CameraState camera = CreateCamera();
        PathScene litScene = CreateScene();
        renderer.SetScene(litScene);
        renderer.Render(camera, cut: true);
        Assert.True(renderer.ProbeUpdates > 0, "The lit scene did not update any probes.");
        Assert.True(renderer.ProbeHits > 0, "The lit scene did not record any probe hits.");
        Vector3[] initialFrame = renderer.Pixels.ToArray();

        renderer.Render(camera);
        Assert.True(renderer.HistoryAccepted > 0, "A second static frame did not reuse valid history.");
        using var repeatRenderer = new DynamicLightingRenderer(Width, Height);
        repeatRenderer.SetScene(litScene);
        repeatRenderer.Render(camera, cut: true);
        float stabilityError = MaxPixelDifference(initialFrame, repeatRenderer.Pixels);
        Assert.True(stabilityError < 1e-5f, $"Identical deterministic frames differed by {stabilityError:G6}.");

        PathScene darkScene = CreateScene(lightsOn: false, environment: Vector3.Zero);
        renderer.SetScene(darkScene);
        renderer.Render(camera);
        float leakedEnergy = MeanLuminance(renderer.Pixels);
        Assert.Equal(0, renderer.HistoryAccepted);
        Assert.True(renderer.HistoryRejected > 0, "Lit-to-dark revision did not reject stale screen history.");
        Assert.True(leakedEnergy <= 1e-7f, $"Previous-frame lighting leaked into a dark scene: {leakedEnergy:G6}.");

        renderer.SetScene(litScene);
        renderer.Render(camera);
        renderer.Render(camera, cut: true);
        Assert.Equal(0, renderer.HistoryAccepted);

        output.WriteLine(
            $"Static-frame max delta={stabilityError:G6}; dark-scene leaked mean luminance={leakedEnergy:G6}; " +
            $"after cut history accepted/rejected={renderer.HistoryAccepted}/{renderer.HistoryRejected}.");
    }

    [Fact]
    public void DenseMultiEmitterSceneRemainsFiniteAccurateAndRepeatable()
    {
        PathScene scene = CreateScene(dense: true, multipleEmitters: true);
        CameraState camera = CreateCamera();
        using var renderer = new DynamicLightingRenderer(
            Width, Height, lightSamples: 16, probeRays: 32, probeCapacity: 8192, probeSpacing: 0.18f);
        renderer.SetScene(scene);

        Stopwatch dynamicTimer = Stopwatch.StartNew();
        renderer.Render(camera, cut: true);
        dynamicTimer.Stop();
        Vector3[] first = renderer.Pixels.ToArray();
        Stopwatch referenceTimer = Stopwatch.StartNew();
        Vector3[] reference = RenderReference(scene, camera, ReferenceSamples, maxBounces: 4);
        referenceTimer.Stop();
        Metrics metrics = Compare(first, reference);

        renderer.Render(camera);
        float repeatError = Compare(first, renderer.Pixels).RelativeRgbRms;
        Assert.True(renderer.ProbeUpdates > 0, "Dense scene did not update probes.");
        Assert.True(renderer.ProbeHits > 0, "Dense scene did not register probe hits.");
        Assert.All(first, pixel => Assert.True(IsFinite(pixel), $"Dense scene produced non-finite radiance {pixel}."));
        Assert.True(metrics.ReferenceEnergy > 1e-3f, "Dense reference image has no useful signal.");
        Assert.True(metrics.RelativeEnergyError < 0.35f, $"Dense-scene energy error {metrics.RelativeEnergyError:P2} is excessive.");
        Assert.True(metrics.RelativeRgbRms < 0.48f, $"Dense-scene RGB RMS error {metrics.RelativeRgbRms:P2} is excessive.");
        Assert.True(repeatError < 0.05f, $"Dense-scene static-frame RGB RMS changed by {repeatError:P2}.");

        output.WriteLine(
            $"Dense multi-emitter scene: {scene.Triangles.Length} triangles, dynamic={dynamicTimer.Elapsed.TotalMilliseconds:F2} ms, " +
            $"reference={ReferenceSamples} spp {referenceTimer.Elapsed.TotalMilliseconds:F1} ms, energy error={metrics.RelativeEnergyError:P2}, " +
            $"RGB RMS={metrics.RelativeRgbRms:P2}, static-frame RMS delta={repeatError:P2}, " +
            $"probes updated/hit={renderer.ProbeUpdates}/{renderer.ProbeHits}.");
    }

    [Fact]
    public void MirrorTracksAnOffscreenMovingPanelWithoutCountingItsEmissionTwice()
    {
        var camera = CameraState.CreateDefault(Width, Height);
        camera.Position = new Vector3(0, 0, 2);
        camera.Target = Vector3.Zero;
        using var renderer = new DynamicLightingRenderer(Width, Height);
        foreach (float x in new[] { -1.5f, 1.5f })
        {
            var triangles = new List<RayTriangle>();
            AddQuad(triangles, 1, new(-4, -4, 0), new(4, -4, 0), new(4, 4, 0), new(-4, 4, 0), Vector3.UnitZ);
            AddQuad(triangles, 2, new(x - 1, -1, 3), new(x - 1, 1, 3), new(x + 1, 1, 3), new(x + 1, -1, 3), -Vector3.UnitZ);
            var scene = new PathScene(triangles.ToArray(),
                [new PathMaterial(1, Vector3.One, Metallic: 1f, Roughness: 0.1f),
                 new PathMaterial(2, Vector3.Zero, Emission: new Vector3(4))], Vector3.Zero);
            renderer.SetScene(scene, surfaces: [new DynamicSurface(1, Planar: true)]);
            renderer.Render(camera);
            Vector3[] reference = RenderCenteredReference(scene, camera);
            int overlap = 0;
            int union = 0;
            for (int i = 0; i < reference.Length; i++)
            {
                bool expected = reference[i].X > 2f;
                bool actual = renderer.Pixels[i].X > 2f;
                if (expected || actual)
                {
                    union++;
                }
                if (expected && actual)
                {
                    overlap++;
                }
            }
            Metrics metrics = Compare(renderer.Pixels, reference);
            output.WriteLine($"Mirror x={x}: overlap={overlap}/{union}, planar hits={renderer.PlanarHits}, energy error={metrics.RelativeEnergyError:P2}.");
            Assert.True(renderer.PlanarHits > 0);
            Assert.InRange((float)overlap / union, 0.85f, 1f);
            Assert.InRange(metrics.RelativeEnergyError, 0f, 0.15f);
        }
    }

    private static PathScene CreateScene(
        float softboxX = 0f,
        float emissiveStrength = 0f,
        bool doorOpen = false,
        bool dense = false,
        bool multipleEmitters = false,
        bool lightsOn = true,
        Vector3? environment = null)
    {
        const uint floor = 1;
        const uint wall = 2;
        const uint objectMaterialId = 3;
        const uint door = 4;
        var triangles = new List<RayTriangle>();
        AddQuad(triangles, floor, new(-4f, 0f, 3f), new(4f, 0f, 3f), new(4f, 0f, -4f), new(-4f, 0f, -4f), Vector3.UnitY);
        AddQuad(triangles, wall, new(-4f, 0f, -4f), new(4f, 0f, -4f), new(4f, 4f, -4f), new(-4f, 4f, -4f), Vector3.UnitZ);
        AddQuad(triangles, wall, new(-4f, 0f, 3f), new(-4f, 0f, -4f), new(-4f, 4f, -4f), new(-4f, 4f, 3f), Vector3.UnitX);
        AddQuad(triangles, wall, new(4f, 0f, -4f), new(4f, 0f, 3f), new(4f, 4f, 3f), new(4f, 4f, -4f), -Vector3.UnitX);

        AddQuad(
            triangles,
            door,
            new(doorOpen ? 2.5f : -0.7f, 0f, -1.3f),
            new(doorOpen ? 3.5f : 0.7f, 0f, -1.3f),
            new(doorOpen ? 3.5f : 0.7f, 2.4f, -1.3f),
            new(doorOpen ? 2.5f : -0.7f, 2.4f, -1.3f),
            Vector3.UnitZ);

        AddQuad(
            triangles,
            objectMaterialId,
            new(-1.25f, 0f, -0.4f),
            new(-0.25f, 0f, -0.4f),
            new(-0.25f, 1.5f, -0.4f),
            new(-1.25f, 1.5f, -0.4f),
            Vector3.UnitZ);

        if (dense)
        {
            for (int z = 0; z < 3; z++)
            {
                for (int x = 0; x < 4; x++)
                {
                    float centerX = -2.7f + (x * 1.8f);
                    float centerZ = 1.5f - (z * 1.7f);
                    AddBox(triangles, objectMaterialId, centerX, centerZ, 0.22f + (0.03f * ((x + z) % 3)), 0.55f + (0.12f * ((x * 2 + z) % 4)));
                }
            }
        }

        PathMaterial[] materials =
        [
            new(floor, new(0.72f, 0.74f, 0.76f), Roughness: 0.82f),
            new(wall, new(0.62f, 0.67f, 0.72f), Roughness: 0.88f),
            new(objectMaterialId, new(0.75f, 0.32f, 0.12f), Roughness: 0.66f, Emission: new Vector3(emissiveStrength, emissiveStrength * 0.32f, emissiveStrength * 0.12f)),
            new(door, new(0.48f, 0.52f, 0.58f), Roughness: 0.9f)
        ];
        List<AreaLight> emitters =
        [
            AreaLight.CreateRectangle(
                new Vector3(softboxX, 3.35f, 0.4f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f),
                2.3f, 1.5f, 12f, lightsOn ? 750f : 0f, Vector3.One, sampleCount: 16)
        ];
        if (multipleEmitters)
        {
            emitters.Add(AreaLight.CreateRectangle(
                new Vector3(-2.65f, 2.9f, -1.5f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f),
                1.1f, 0.8f, 12f, lightsOn ? 420f : 0f, new Vector3(0.75f, 0.88f, 1f), sampleCount: 8));
            emitters.Add(AreaLight.CreateRectangle(
                new Vector3(2.6f, 2.8f, 1.1f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f),
                1f, 0.75f, 12f, lightsOn ? 360f : 0f, new Vector3(1f, 0.72f, 0.5f), sampleCount: 8));
        }

        return PathSceneFactory.Create(
            triangles.ToArray(),
            materials,
            emitters.ToArray(),
            environment ?? new Vector3(0.01f, 0.012f, 0.015f));
    }

    private static CameraState CreateCamera()
    {
        CameraState camera = CameraState.CreateDefault(Width, Height);
        camera.Position = new Vector3(0f, 1.75f, 5.7f);
        camera.Target = new Vector3(0f, 1f, -0.7f);
        camera.Up = Vector3.UnitY;
        camera.FovYRadians = MathF.PI / 3.1f;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 30f;
        camera.ViewportWidth = Width;
        camera.ViewportHeight = Height;
        return camera;
    }

    private static CameraState MoveCamera(CameraState camera)
    {
        camera.Position += new Vector3(0.28f, 0.08f, -0.16f);
        camera.Target += new Vector3(0.1f, 0f, -0.1f);
        return camera;
    }

    // Hold primary coverage fixed to separate lighting error from the film's subpixel integration.
    internal static Vector3[] RenderCenteredReference(PathScene scene, CameraState camera, int maxBounces = 4,
        int width = Width, int height = Height)
    {
        using var tracer = new CpuPathIntegrator(scene);
        var rays = new PathCamera(camera).Prepare(width, height);
        var pixels = new Vector3[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            var ray = rays.Generate(i % width, i / width, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f);
            for (int sample = 0; sample < ReferenceSamples; sample++)
            {
                uint seed = Seed ^ (uint)(i * ReferenceSamples + sample);
                pixels[i] += tracer.Trace(ray, seed, maxBounces);
            }
            pixels[i] /= ReferenceSamples;
        }
        return pixels;
    }

    private static Vector3[] RenderReference(PathScene scene, CameraState camera, int samples, int maxBounces = 4)
    {
        using var tracer = new PathTracer(scene, new PathCamera(camera), Width, Height, maxBounces, Seed);
        PathFilm film = tracer.CreateFilm();
        for (int sample = 0; sample < samples; sample++)
        {
            tracer.RenderSample(film);
        }

        return film.Pixels.ToArray();
    }

    private static void AddBox(List<RayTriangle> triangles, uint material, float x, float z, float halfExtent, float height)
    {
        float x0 = x - halfExtent;
        float x1 = x + halfExtent;
        float z0 = z - halfExtent;
        float z1 = z + halfExtent;
        AddQuad(triangles, material, new(x0, 0f, z0), new(x1, 0f, z0), new(x1, height, z0), new(x0, height, z0), Vector3.UnitZ);
        AddQuad(triangles, material, new(x1, 0f, z1), new(x0, 0f, z1), new(x0, height, z1), new(x1, height, z1), -Vector3.UnitZ);
        AddQuad(triangles, material, new(x0, 0f, z1), new(x0, 0f, z0), new(x0, height, z0), new(x0, height, z1), -Vector3.UnitX);
        AddQuad(triangles, material, new(x1, 0f, z0), new(x1, 0f, z1), new(x1, height, z1), new(x1, height, z0), Vector3.UnitX);
        AddQuad(triangles, material, new(x0, height, z0), new(x1, height, z0), new(x1, height, z1), new(x0, height, z1), Vector3.UnitY);
    }

    private static void AddQuad(List<RayTriangle> triangles, uint material, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        RayVertex va = Vertex(a, normal);
        RayVertex vb = Vertex(b, normal);
        RayVertex vc = Vertex(c, normal);
        RayVertex vd = Vertex(d, normal);
        triangles.Add(new RayTriangle(1, (uint)triangles.Count, va, vb, vc, new RaySurface(material, TwoSided: true)));
        triangles.Add(new RayTriangle(1, (uint)triangles.Count, va, vc, vd, new RaySurface(material, TwoSided: true)));
    }

    private static RayVertex Vertex(Vector3 position, Vector3 normal) =>
        new(position, normal, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);

    internal static Metrics Compare(ReadOnlySpan<Vector3> rendered, ReadOnlySpan<Vector3> reference)
    {
        Assert.Equal(reference.Length, rendered.Length);
        double squaredError = 0d;
        double squaredReference = 0d;
        double renderedEnergy = 0d;
        double referenceEnergy = 0d;
        for (int i = 0; i < rendered.Length; i++)
        {
            Vector3 difference = rendered[i] - reference[i];
            squaredError += difference.LengthSquared();
            squaredReference += reference[i].LengthSquared();
            renderedEnergy += Luminance(rendered[i]);
            referenceEnergy += Luminance(reference[i]);
        }

        double relativeRgbRms = Math.Sqrt(squaredError / Math.Max(squaredReference, 1e-20d));
        return new Metrics(
            (float)(renderedEnergy / rendered.Length),
            (float)(referenceEnergy / reference.Length),
            (float)(Math.Abs(renderedEnergy - referenceEnergy) / Math.Max(referenceEnergy, 1e-20d)),
            (float)relativeRgbRms);
    }

    internal static float MeanLuminance(ReadOnlySpan<Vector3> pixels)
    {
        double energy = 0d;
        foreach (Vector3 pixel in pixels)
        {
            energy += Luminance(pixel);
        }

        return (float)(energy / pixels.Length);
    }

    private static float RelativeDifference(float actual, float expected) =>
        MathF.Abs(actual - expected) / MathF.Max(expected, 1e-20f);

    internal static float RelativeFrameChange(ReadOnlySpan<Vector3> baseline, ReadOnlySpan<Vector3> changed)
    {
        Assert.Equal(baseline.Length, changed.Length);
        double squaredDifference = 0d;
        double squaredBaseline = 0d;
        for (int i = 0; i < baseline.Length; i++)
        {
            squaredDifference += Vector3.DistanceSquared(baseline[i], changed[i]);
            squaredBaseline += baseline[i].LengthSquared();
        }

        return (float)Math.Sqrt(squaredDifference / Math.Max(squaredBaseline, 1e-20d));
    }

    private static float MaxPixelDifference(ReadOnlySpan<Vector3> left, ReadOnlySpan<Vector3> right)
    {
        Assert.Equal(left.Length, right.Length);
        float max = 0f;
        for (int i = 0; i < left.Length; i++)
        {
            max = MathF.Max(max, Vector3.Distance(left[i], right[i]));
        }

        return max;
    }

    private static float Luminance(Vector3 color) =>
        (0.2126f * color.X) + (0.7152f * color.Y) + (0.0722f * color.Z);

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    internal readonly record struct Metrics(
        float RenderedEnergy,
        float ReferenceEnergy,
        float RelativeEnergyError,
        float RelativeRgbRms);
}
