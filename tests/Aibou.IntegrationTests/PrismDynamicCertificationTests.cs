using System.Diagnostics;
using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;
using Xunit.Abstractions;
using static Aibou.IntegrationTests.DynamicLightingReferenceTests;

namespace Aibou.IntegrationTests;

public sealed class PrismDynamicCertificationTests(ITestOutputHelper output)
{
    private const int Width = 48;
    private const int Height = 36;
    private const uint FloorMaterial = 1;
    private const uint WallMaterial = 2;
    private const uint PropMaterial = 3;
    private const uint DoorMaterial = 4;
    internal const uint PanelMaterial = 5;

    [Fact]
    public void DenseRoomTracksReflectionsIndirectEditsAndSteadyStateWithoutCuts()
    {
        CameraState camera = PrismGpuFixture.CreateCamera((uint)Width, (uint)Height, Vector3.Zero, distance: 6f);
        using var renderer = new DynamicLightingRenderer(
            Width, Height, lightSamples: 16, probeRays: 32, probeCapacity: 8192, probeSpacing: 0.18f);
        Vector3[]? previous = null;
        double steadyStateDelta = 0d;
        double steadyIndirect = 0d;
        int steadyPlanarHits = 0;
        int steadyTracedHits = 0;
        int steadyScreenHits = 0;

        PathScene initial = CreateDenseRoom();
        renderer.SetScene(initial, surfaces: [new DynamicSurface(PanelMaterial, Planar: true)]);
        for (int frame = 0; frame < 5; frame++)
        {
            renderer.Render(camera);
            Vector3[] current = renderer.Pixels.ToArray();
            if (previous is not null)
            {
                double relativeRms = RelativeFrameChange(previous, current);
                output.WriteLine($"steady frame {frame}: relative RGB RMS={relativeRms:P2}.");
                if (frame >= 3)
                {
                    Assert.True(relativeRms < 0.10d,
                        $"Static dense-room temporal instability was {relativeRms:P2} relative RGB RMS.");
                    steadyStateDelta = relativeRms;
                }
            }

            previous = current;
            steadyIndirect = MeanLuminance(renderer.Indirect);
            steadyPlanarHits = renderer.PlanarHits;
            steadyTracedHits = renderer.TracedHits;
            steadyScreenHits = renderer.ScreenHits;
        }

        double reflectionCoverage = steadyPlanarHits / (double)(Width * Height);
        Assert.True(renderer.HistoryAccepted > 0, "The static sequence did not reuse valid reflection history.");
        Assert.True(steadyPlanarHits >= 12,
            $"The glossy panel produced only {steadyPlanarHits} planar reflection hits.");
        Assert.True(steadyIndirect > 1e-5d, $"The settled scene had no measurable indirect light ({steadyIndirect:G5}).");
        Vector3[] steadyPixels = renderer.Pixels.ToArray();
        output.WriteLine(
            $"steady dense room: {initial.Triangles.Length} triangles; planar reflection coverage=" +
            $"{steadyPlanarHits}/{Width * Height} ({reflectionCoverage:P2}); " +
            $"traced/screen reflection hits={steadyTracedHits}/{steadyScreenHits}; " +
            $"mean indirect Y={steadyIndirect:F6}; history accepted/rejected=" +
            $"{renderer.HistoryAccepted}/{renderer.HistoryRejected}; settled RMS delta={steadyStateDelta:P2}.");

        using (var tracer = new PathTracer(
            initial, new PathCamera(camera), Width, Height, maxBounces: 4, seed: 0xD1A6_2026))
        {
            PathFilm film = tracer.CreateFilm();
            for (int sample = 0; sample < 64; sample++)
            {
                tracer.RenderSample(film);
            }

            var metrics = Compare(steadyPixels, film.Pixels);
            Assert.True(metrics.ReferenceEnergy > 1e-5f);
            Assert.True(float.IsFinite(metrics.RelativeRgbRms));
            output.WriteLine(
                $"64-spp film: mean Y dynamic/reference={metrics.RenderedEnergy:F5}/{metrics.ReferenceEnergy:F5}, " +
                $"relative energy error={metrics.RelativeEnergyError:P2}, relative RGB RMS={metrics.RelativeRgbRms:P2}.");
        }
        CheckTransport("rest", initial, camera, renderer);

        PathScene edited = CreateDenseRoom(lightX: 1.25f, roomRadiance: 1200f, reflectedRadiance: 1400f);
        renderer.SetScene(edited, surfaces: [new DynamicSurface(PanelMaterial, Planar: true)]);
        for (int frame = 0; frame < 4; frame++)
        {
            renderer.Render(camera);
            if (frame == 0)
            {
                Assert.True(RelativeFrameChange(steadyPixels, renderer.Pixels) > .01f);
                Assert.True(Math.Abs(MeanLuminance(renderer.Indirect) - steadyIndirect) > .02 * steadyIndirect);
            }
        }
        var closedReference = CheckTransport("relit", edited, camera, renderer);
        Vector3[] editedPixels = renderer.Pixels.ToArray();
        double editedIndirect = MeanLuminance(renderer.Indirect);
        double editImageDelta = RelativeFrameChange(steadyPixels, editedPixels);
        double indirectResponse = Math.Abs(editedIndirect - steadyIndirect) / Math.Max(steadyIndirect, 1e-20d);
        Assert.True(editImageDelta > 0.01d,
            $"Moving/intensifying the emitters did not measurably change the image ({editImageDelta:P2}).");
        Assert.True(indirectResponse > 0.02d,
            $"Changing the emitters changed mean indirect Y by only {indirectResponse:P2}.");
        output.WriteLine(
            $"light/emission edit: image relative RGB RMS delta={editImageDelta:P2}; " +
            $"mean indirect Y={steadyIndirect:F6}->{editedIndirect:F6} ({indirectResponse:P2}); " +
            $"probe updates/hits={renderer.ProbeUpdates}/{renderer.ProbeHits}.");

        PathScene openDoor = CreateDenseRoom(
            lightX: 1.25f, roomRadiance: 1200f, reflectedRadiance: 1400f, doorOpen: true);
        renderer.SetScene(openDoor, surfaces: [new DynamicSurface(PanelMaterial, Planar: true)]);
        for (int frame = 0; frame < 3; frame++)
        {
            renderer.Render(camera);
        }
        var openReference = CheckTransport("open", openDoor, camera, renderer);
        // A change anywhere in the frame can be just noise on the bright mirror.
        double response = 0, expected = 0;
        for (int i = 0; i < openReference.Length; i++)
        {
            Vector3 delta = openReference[i] - closedReference[i];
            response += Vector3.Dot(renderer.Pixels[i] - editedPixels[i], delta);
            expected += delta.LengthSquared();
        }
        output.WriteLine($"Door response projected onto Reference change: {response / expected:P2}.");
        Assert.True(response > .25 * expected && expected > 0);
        double doorImageDelta = RelativeFrameChange(editedPixels, renderer.Pixels);
        Assert.True(doorImageDelta > 0.005d,
            $"Sliding the door did not measurably change the dense-room image ({doorImageDelta:P2}).");
        output.WriteLine($"door open: relative RGB RMS delta={doorImageDelta:P2}.");

        PathScene dark = CreateDenseRoom(
            roomRadiance: 0f, reflectedRadiance: 0f, environment: Vector3.Zero);
        renderer.SetScene(dark, surfaces: [new DynamicSurface(PanelMaterial, Planar: true)]);
        renderer.Render(camera);
        double leakedIndirect = MeanLuminance(renderer.Indirect);
        Assert.True(renderer.HistoryRejected > 0, "Lighting edit did not reject stale screen history.");
        Assert.True(leakedIndirect <= 1e-6d,
            $"Previously lit probes leaked mean indirect Y={leakedIndirect:G6} into the dark scene.");
        output.WriteLine(
            $"lights/emission off: leaked mean indirect Y={leakedIndirect:G6}; " +
            $"history accepted/rejected={renderer.HistoryAccepted}/{renderer.HistoryRejected}.");

        renderer.SetScene(edited, surfaces: [new DynamicSurface(PanelMaterial, Planar: true)]);
        for (int frame = 0; frame < 4; frame++)
        {
            renderer.Render(camera);
        }

        double recoveredIndirect = MeanLuminance(renderer.Indirect);
        Assert.True(recoveredIndirect > 1e-5d,
            $"Indirect lighting did not recover after restoring emitters ({recoveredIndirect:G5}).");
        output.WriteLine(
            $"emitters restored: mean indirect Y={recoveredIndirect:F6}; " +
            $"planar/traced/screen reflection hits={renderer.PlanarHits}/{renderer.TracedHits}/{renderer.ScreenHits}.");
    }

    private Vector3[] CheckTransport(string state, PathScene scene, CameraState camera, DynamicLightingRenderer renderer)
    {
        var timer = Stopwatch.StartNew();
        var reference = RenderCenteredReference(scene, camera, 4, Width, Height);
        double referenceMs = timer.Elapsed.TotalMilliseconds;
        var direct = RenderCenteredReference(scene, camera, 1, Width, Height);
        var metrics = Compare(renderer.Pixels, reference);
        var rays = new PathCamera(camera).Prepare(Width, Height);
        using var geometry = new CpuRayScene(scene.Triangles);
        double mirrorError = 0, restError = 0, restSignal = 0, bounce = 0, probe = 0;
        int covered = 0, reflected = 0, diffuse = 0, referenceBright = 0, dynamicBright = 0;
        for (int i = 0; i < reference.Length; i++)
        {
            var ray = rays.Generate(i % Width, i / Width, .5f, .5f, .5f, .5f, .5f);
            if (!geometry.Trace(ray, out var hit))
            {
                continue;
            }
            double error = Vector3.DistanceSquared(renderer.Pixels[i], reference[i]);
            if (hit.MaterialId == PanelMaterial)
            {
                mirrorError += error;
                covered++;
                referenceBright += reference[i].X > 100 ? 1 : 0;
                dynamicBright += renderer.Pixels[i].X > 100 ? 1 : 0;
                if (reference[i].X > 100 && renderer.Pixels[i].X > 100)
                {
                    reflected++;
                }
                continue;
            }
            restError += error;
            restSignal += reference[i].LengthSquared();
            bounce += Vector3.Dot(reference[i] - direct[i], new(.2126f, .7152f, .0722f));
            probe += Vector3.Dot(renderer.Indirect[i], new(.2126f, .7152f, .0722f));
            diffuse++;
        }
        output.WriteLine($"{state}: matched energy error={metrics.RelativeEnergyError:P2}, RGB RMS={metrics.RelativeRgbRms:P2}, " +
            $"non-panel RMS={Math.Sqrt(restError / restSignal):P2}, panel share of error={mirrorError / (mirrorError + restError):P2}, " +
            $"bright dynamic/reference/common/panel={dynamicBright}/{referenceBright}/{reflected}/{covered}, " +
            $"indirect Y dynamic/reference={probe / diffuse:F4}/{bounce / diffuse:F4}, centered reference={referenceMs:F1}ms");
        Assert.True(reflected > 0 && reflected >= .25 * referenceBright);
        Assert.InRange(probe / bounce, .5, 1.5);
        Assert.InRange(metrics.RelativeEnergyError, 0f, .3f);
        Assert.InRange(metrics.RelativeRgbRms, 0f, .55f);
        Assert.True(restError < restSignal * .45 * .45);
        return reference;
    }

    internal static PathScene CreateDenseRoom(
        float lightX = -1.25f,
        float roomRadiance = 650f,
        float reflectedRadiance = 800f,
        bool doorOpen = false,
        Vector3? environment = null)
    {
        var triangles = new List<RayTriangle>();
        uint floorPrimitive = 0;
        AddQuad(triangles, 1, FloorMaterial,
            new(-5f, -1.5f, 4f), new(5f, -1.5f, 4f), new(5f, -1.5f, -3.2f), new(-5f, -1.5f, -3.2f),
            Vector3.UnitY, ref floorPrimitive);

        uint roomPrimitive = 0;
        AddQuad(triangles, 2, WallMaterial,
            new(-5f, -1.5f, -3.2f), new(5f, -1.5f, -3.2f), new(5f, 4f, -3.2f), new(-5f, 4f, -3.2f),
            Vector3.UnitZ, ref roomPrimitive);
        AddQuad(triangles, 2, WallMaterial,
            new(-5f, -1.5f, 4f), new(-5f, -1.5f, -3.2f), new(-5f, 4f, -3.2f), new(-5f, 4f, 4f),
            Vector3.UnitX, ref roomPrimitive);
        AddQuad(triangles, 2, WallMaterial,
            new(5f, -1.5f, -3.2f), new(5f, -1.5f, 4f), new(5f, 4f, 4f), new(5f, 4f, -3.2f),
            -Vector3.UnitX, ref roomPrimitive);

        uint panelPrimitive = 0;
        AddQuad(triangles, 3, PanelMaterial,
            new(-3.5f, -0.2f, -3.1f), new(-0.5f, -0.2f, -3.1f),
            new(-0.5f, 2.2f, -3.1f), new(-3.5f, 2.2f, -3.1f),
            Vector3.UnitZ, ref panelPrimitive);

        uint doorPrimitive = 0;
        float doorLeft = doorOpen ? 2.2f : 0.15f;
        AddQuad(triangles, 4, DoorMaterial,
            new(doorLeft, -1.45f, -3f), new(doorLeft + 1.25f, -1.45f, -3f),
            new(doorLeft + 1.25f, 1.25f, -3f), new(doorLeft, 1.25f, -3f),
            Vector3.UnitZ, ref doorPrimitive);

        for (int z = 0; z < 4; z++)
        {
            for (int x = 0; x < 6; x++)
            {
                uint instanceId = checked((uint)(100 + (z * 6) + x));
                float centerX = -3.25f + (x * 1.3f);
                float centerZ = 2.6f - (z * 1.45f);
                float halfExtent = 0.22f + (0.035f * ((x + z) % 3));
                float height = 0.45f + (0.12f * ((x * 2 + z) % 4));
                AddBox(triangles, instanceId, centerX, centerZ, halfExtent, height);
            }
        }

        PathMaterial[] materials =
        [
            new(FloorMaterial, new(0.62f, 0.66f, 0.68f), Roughness: 0.9f),
            new(WallMaterial, new(0.48f, 0.54f, 0.6f), Roughness: 0.88f),
            new(PropMaterial, new(0.66f, 0.34f, 0.14f), Roughness: 0.56f),
            new(DoorMaterial, new(0.32f, 0.38f, 0.44f), Roughness: 0.82f),
            new(PanelMaterial, new(0.8f, 0.86f, 0.92f), Metallic: 1f, Roughness: 0.14f)
        ];

        AreaLight roomLight = AreaLight.CreateRectangle(
            new Vector3(lightX, 2.8f, 0.4f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.5f),
            2.4f, 1.5f, 12f, roomRadiance, Vector3.One, sampleCount: 16);
        roomLight.TwoSided = true;
        AreaLight reflectedPanel = AreaLight.CreateRectangle(
            new Vector3(-3.6f, 1.65f, 8f),
            Quaternion.Identity,
            2.2f, 1.5f, 12f, reflectedRadiance, new Vector3(1f, 0.78f, 0.55f), sampleCount: 8);
        reflectedPanel.TwoSided = true;
        return PathSceneFactory.Create(
            triangles.ToArray(),
            materials,
            [roomLight, reflectedPanel],
            environment ?? new Vector3(0.008f, 0.01f, 0.012f));
    }

    private static void AddBox(
        List<RayTriangle> triangles,
        uint instanceId,
        float x,
        float z,
        float halfExtent,
        float height)
    {
        float x0 = x - halfExtent;
        float x1 = x + halfExtent;
        float z0 = z - halfExtent;
        float z1 = z + halfExtent;
        uint primitive = 0;
        AddQuad(triangles, instanceId, PropMaterial,
            new(x0, -1.5f, z0), new(x1, -1.5f, z0), new(x1, -1.5f + height, z0), new(x0, -1.5f + height, z0),
            -Vector3.UnitZ, ref primitive);
        AddQuad(triangles, instanceId, PropMaterial,
            new(x1, -1.5f, z1), new(x0, -1.5f, z1), new(x0, -1.5f + height, z1), new(x1, -1.5f + height, z1),
            Vector3.UnitZ, ref primitive);
        AddQuad(triangles, instanceId, PropMaterial,
            new(x0, -1.5f, z0), new(x0, -1.5f, z1), new(x0, -1.5f + height, z1), new(x0, -1.5f + height, z0),
            -Vector3.UnitX, ref primitive);
        AddQuad(triangles, instanceId, PropMaterial,
            new(x1, -1.5f, z1), new(x1, -1.5f, z0), new(x1, -1.5f + height, z0), new(x1, -1.5f + height, z1),
            Vector3.UnitX, ref primitive);
        AddQuad(triangles, instanceId, PropMaterial,
            new(x0, -1.5f + height, z0), new(x0, -1.5f + height, z1),
            new(x1, -1.5f + height, z1), new(x1, -1.5f + height, z0),
            Vector3.UnitY, ref primitive);
    }

    private static void AddQuad(
        List<RayTriangle> triangles,
        uint instanceId,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal,
        ref uint primitive)
    {
        RayVertex va = Vertex(a, normal);
        RayVertex vb = Vertex(b, normal);
        RayVertex vc = Vertex(c, normal);
        RayVertex vd = Vertex(d, normal);
        triangles.Add(new RayTriangle(instanceId, primitive++, va, vb, vc, new RaySurface(materialId, TwoSided: true)));
        triangles.Add(new RayTriangle(instanceId, primitive++, va, vc, vd, new RaySurface(materialId, TwoSided: true)));
    }

    private static RayVertex Vertex(Vector3 position, Vector3 normal) =>
        new(position, normal, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);
}
