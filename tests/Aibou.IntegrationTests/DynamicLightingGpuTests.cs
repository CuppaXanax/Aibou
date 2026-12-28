using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class DynamicLightingGpuTests(ITestOutputHelper output)
{
    private const uint Width = 64;
    private const uint Height = 64;
    private const uint ProductionWidth = 1920;
    private const uint ProductionHeight = 1080;
    private const ulong CameraBytes = 3UL * 17UL * 16UL; // Three frame slots, 17 float4 records each.
    private const ulong HistoryBytesPerPixel = 2UL * (8UL + 16UL); // Two color and geometry history sets.
    private const uint ReceiverMaterial = 1;
    private const uint ForegroundMaterial = 2;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void DefaultRendererReadsBackPerViewDynamicLightingAndLayeredOcclusion(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = CreateHost(backend);
        host.Start();

        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        RenderScene scene = renderer.Scene;
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
        scene.Camera = CreateCamera();
        CameraState originalCamera = scene.Camera;
        scene.SunLight.Intensity = 0f;
        scene.Sky.SkyIntensity = 0f;
        scene.Sky.IblIntensity = 0f;
        scene.Exposure = 1f;
        scene.VignetteStrength = 0f;

        AssetHandle<AibouMaterial> backdrop = content.RegisterMaterial(new AibouMaterial
        {
            Name = $"DynamicLightingBackdrop-{backend}",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.7f, 0.7f, 0.7f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.03f, 0.03f, 0.03f, 1f)
            }
        });
        var quad = MaterialShaderE2ETests.CreateVerticalQuad(2f, 2f);
        foreach (ref var vertex in quad.Vertices.AsSpan())
        {
            vertex.Color = Vector4.One;
        }
        AssetHandle<AibouMesh> receiverMesh = content.RegisterMesh(quad);
        scene.AddInstance(receiverMesh, backdrop, Matrix4x4.Identity);

        using var lighting = new DynamicLightingRenderer(32, 32);
        scene.PointLightCount = 1;
        scene.PointLights[0] = CreateLight(0.35f);
        lighting.BindScene(scene, content);
        scene.SetDynamicLighting(0, lighting);

        try
        {
            Assert.True(renderer.Options.EnableDynamicLighting);
            Assert.True(lighting.Width < renderer.Options.Width && lighting.Height < renderer.Options.Height);

            host.RunFrames(2);
            device.WaitIdle();
            ReadBackbuffer(device, out uint readbackWidth, out uint readbackHeight);
            Assert.Equal(Width, readbackWidth);
            Assert.Equal(Height, readbackHeight);
            Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "DynamicLightingPass");
            Assert.True(lighting.GpuHistoryAvailable,
                "The default graph did not retain a completed GPU history frame.");
            Assert.False(lighting.HistoryAcceptanceCountAvailable,
                "The GPU path must not report CPU-estimated accepted-pixel counts.");

            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            RaySceneSnapshot referenceSnapshot = new();
            referenceSnapshot.Extract(scene, content);
            PathScene referenceScene = PathSceneFactory.FromSnapshot(
                referenceSnapshot, content, [], Vector3.Zero);
            using (var oracle = new DynamicLightingRenderer(32, 32))
            {
                oracle.SetScene(referenceScene, [scene.PointLights[0]]);
                oracle.Render(scene.Camera, cut: true);
                ReadOnlySpan<Half> hdr = renderer.CapturedHdrRgba.Span;
                int gpuPixel = ((32 * (int)Width) + 32) * 4;
                Vector3 gpuRadiance = new(
                    (float)hdr[gpuPixel], (float)hdr[gpuPixel + 1], (float)hdr[gpuPixel + 2]);
                Vector3 cpuRadiance = oracle.Pixels[16 * 32 + 16];
                float relativeError = Vector3.Distance(gpuRadiance, cpuRadiance) /
                    MathF.Max(cpuRadiance.Length(), 0.1f);
                output.WriteLine(
                    $"{backend} matched center HDR: GPU={gpuRadiance}, CPU oracle={cpuRadiance}, " +
                    $"relative error={relativeError:P1}");
                Assert.True(relativeError < 0.5f,
                    $"The GPU result diverged from the CPU oracle by {relativeError:P1} at the matched receiver.");
            }

            host.RunFrames(122);
            device.WaitIdle();
            byte[] converged = ReadBackbuffer(device, out _, out _);
            PointLight movedLight = CreateLight(1.8f);
            movedLight.Position += new Vector3(0.35f, 0f, 0f);
            scene.PointLights[0] = movedLight;
            host.RunFrames(2);
            device.WaitIdle();
            byte[] brighter = ReadBackbuffer(device, out _, out _);
            int lightEditPixels = CountChangedPixels(converged, brighter, xMin: 16, xMax: 47, yMin: 16, yMax: 47);
            output.WriteLine(
                $"{backend} post-convergence light edit luminance before=" +
                $"{MeanLuminance(converged, 16, 47, 16, 47):F2}, " +
                $"after={MeanLuminance(brighter, 16, 47, 16, 47):F2}, changed={lightEditPixels}");
            Assert.True(lightEditPixels >= 16,
                $"Editing the path-scene light after temporal convergence should change visible receiver pixels; changed {lightEditPixels}.");
            Assert.True(MeanLuminance(brighter, 16, 47, 16, 47) >
                        MeanLuminance(converged, 16, 47, 16, 47) + 1.5f,
                "Increasing the path-scene light did not brighten the raster-matched receiver.");

            host.RunFrames(123);
            device.WaitIdle();
            byte[] beforeMotion = ReadBackbuffer(device, out _, out _);
            CameraState movedCamera = scene.Camera;
            movedCamera.Position += new Vector3(0.3f, 0f, 0f);
            movedCamera.Target += new Vector3(0.3f, 0f, 0f);
            scene.Camera = movedCamera;
            host.RunFrames(2);
            device.WaitIdle();
            byte[] afterMotion = ReadBackbuffer(device, out _, out _);
            int motionPixels = CountChangedPixels(beforeMotion, afterMotion, 16, 47, 16, 47);
            output.WriteLine($"{backend} post-convergence camera motion changed {motionPixels} center pixels.");
            Assert.True(motionPixels >= 16,
                $"Camera motion after temporal convergence did not refresh visible dynamic lighting; changed {motionPixels} pixels.");

            scene.Camera = originalCamera;
            host.RunFrames(2);
            device.WaitIdle();

            PathScene foregroundScene = CreateForegroundScene();
            lighting.SetScene(foregroundScene, [CreateLight(1.8f)]);
            host.RunFrames(2);
            device.WaitIdle();
            byte[] foreground = ReadBackbuffer(device, out _, out _);

            int foregroundPixels = CountChangedPixels(brighter, foreground, xMin: 16, xMax: 47, yMin: 16, yMax: 47);
            Assert.True(foregroundPixels >= 16,
                $"The nearer emissive surface did not alter receiver pixels; changed {foregroundPixels}.");
            Assert.True(MeanLuminance(foreground, 1, 5, 1, 5) > 3f,
                "Emissive path geometry should contribute radiance over raster sky with no depth.");

            List<RayTriangle> behind = [];
            AddPlane(behind, 3, ForegroundMaterial, -1f, 12f, 12f);
            lighting.SetScene(new PathScene(behind.ToArray(),
                [new PathMaterial(ForegroundMaterial, Vector3.Zero, Emission: new Vector3(5f))], Vector3.Zero));
            host.RunFrames(2);
            device.WaitIdle();
            byte[] occluded = ReadBackbuffer(device, out _, out _);
            scene.SetDynamicLighting(0, null);
            host.RunFrames(2);
            device.WaitIdle();
            byte[] raster = ReadBackbuffer(device, out _, out _);
            Assert.Equal(0, CountChangedPixels(raster, occluded, 16, 47, 16, 47));
            Assert.True(MeanLuminance(occluded, 1, 5, 1, 5) > MeanLuminance(raster, 1, 5, 1, 5) + 20f);

            if (device is VulkanRHIDevice vulkan)
            {
                Assert.Equal(0, vulkan.ValidationErrorCount);
            }

            output.WriteLine(
                $"{backend}: graph frames rendered, light edit changed {lightEditPixels} center pixels, " +
                $"foreground geometry changed {foregroundPixels} center pixels and covered the sky probe; " +
                "geometry behind the raster receiver left it unchanged.");
        }
        finally
        {
            scene.SetDynamicLighting(0, null);
        }
    }

    [Fact]
    public void SoftwareD3D12UsesComputeTraversalAndObservesEmissiveSceneEdits()
    {
        const uint width = 64;
        const uint height = 64;
        using IAibouHost host = CreateHost(
            "d3d12", width, height, softwareAdapter: true, forceComputeTraversal: true);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();

        Assert.True(device.Capabilities.IsSoftwareAdapter,
            "The compute-traversal regression must run on the D3D12 software adapter.");
        Assert.Equal(DynamicLightingRuntimePath.GpuComputeTraversal, renderer.GetDynamicLightingRuntimePath());

        renderer.Scene.Camera = CreateCamera(width, height);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        AssetHandle<AibouMaterial> receiverMaterial = content.RegisterMaterial(new AibouMaterial
        {
            Name = "DynamicComputeFallbackReceiver",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.7f, 0.7f, 0.7f, 1f)
            }
        });
        AssetHandle<AibouMesh> receiverMesh = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(2f, 2f));
        renderer.Scene.AddInstance(receiverMesh, receiverMaterial, Matrix4x4.Identity);

        using var lighting = new DynamicLightingRenderer((int)width, (int)height);
        renderer.Scene.SetDynamicLighting(0, lighting);
        try
        {
            foreach ((Vector3 emission, bool expectRed) in new[]
            {
                (new Vector3(5f, 0.05f, 0.05f), true),
                (new Vector3(0.05f, 5f, 0.05f), false)
            })
            {
                lighting.SetScene(CreateForegroundScene(emission));
                host.RunFrames(1);
                renderer.RequestHdrCapture();
                host.RunFrames(1);
                device.WaitIdle();
                int center = checked(((int)height / 2 * (int)width + (int)width / 2) * 4);
                ReadOnlySpan<Half> hdr = renderer.CapturedHdrRgba.Span;
                Vector3 radiance = new((float)hdr[center], (float)hdr[center + 1], (float)hdr[center + 2]);
                Assert.True(expectRed ? radiance.X > radiance.Y * 4f : radiance.Y > radiance.X * 4f,
                    $"Compute traversal did not reflect the {(expectRed ? "red" : "green")} emissive PathScene edit: {radiance}.");
            }

            Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "DynamicLightingPass");
        }
        finally
        {
            renderer.Scene.SetDynamicLighting(0, null);
        }
    }

    [Fact]
    public void HybridComputeTraversalAddsMultiBounceEnergyAndBlocksClosedWallLeak()
    {
        const uint width = 64;
        const uint height = 64;
        using IAibouHost host = CreateHost(
            "d3d12", width, height, softwareAdapter: false, forceComputeTraversal: true,
            hybridLighting: new HybridLightingBudget(width, height, Bounces: 2, Candidates: 2, RefreshPeriod: 1));
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();

        Assert.Equal(DynamicLightingRuntimePath.GpuComputeTraversal, renderer.GetDynamicLightingRuntimePath());

        renderer.Scene.Camera = CreateCamera(width, height);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        AssetHandle<AibouMaterial> receiverMaterial = content.RegisterMaterial(new AibouMaterial
        {
            Name = "HybridMultiBounceReceiver",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.7f, 0.7f, 0.7f, 1f)
            }
        });
        AssetHandle<AibouMesh> receiverMesh = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(2f, 2f));
        renderer.Scene.AddInstance(receiverMesh, receiverMaterial, Matrix4x4.Identity);

        using var lighting = new DynamicLightingRenderer((int)width, (int)height);
        renderer.Scene.SetDynamicLighting(0, lighting);
        try
        {
            PathScene bounceScene = CreateSecondaryBounceScene();
            PointLight bounceLight = PointLight.Create(new Vector3(0.2f, 0f, 0.6f), 3f, Vector3.One, 8f);
            renderer.Options.HybridLighting = new HybridLightingBudget(width, height, 1, 2, 1);
            lighting.SetScene(bounceScene, [bounceLight]);
            host.RunFrames(3);
            Vector3 oneBounce = CaptureCenter();
            renderer.Options.HybridLighting = new HybridLightingBudget(width, height, 2, 2, 1);
            host.RunFrames(3);
            Vector3 multiBounce = CaptureCenter();
            Assert.True(multiBounce.Length() > oneBounce.Length() * 1.02f,
                $"The second diffuse wave did not add indirect energy: one-bounce={oneBounce}, two-bounce={multiBounce}.");

            PathScene closedWall = CreateClosedWallScene();
            lighting.SetScene(closedWall);
            host.RunFrames(2);
            Vector3 darkRoom = CaptureCenter();
            lighting.SetScene(closedWall, [CreateLight(12f) with { CastShadows = true }]);
            host.RunFrames(2);
            Vector3 occludedRoom = CaptureCenter();
            Assert.True(Vector3.Distance(darkRoom, occludedRoom) <= 0.01f,
                $"Closed-wall occlusion mismatch: darkRoom={darkRoom}, occludedRoom={occludedRoom}");

            Vector3 CaptureCenter()
            {
                renderer.RequestHdrCapture();
                host.RunFrames(1);
                device.WaitIdle();
                int center = checked(((int)height / 2 * (int)width + (int)width / 2) * 4);
                ReadOnlySpan<Half> hdr = renderer.CapturedHdrRgba.Span;
                return new Vector3((float)hdr[center], (float)hdr[center + 1], (float)hdr[center + 2]);
            }
        }
        finally
        {
            renderer.Scene.SetDynamicLighting(0, null);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void NativeDynamicTransportMatchesGpuReferenceOnDenseRoomGlossyPanel(string backend)
    {
        const int width = 48;
        const int height = 36;
        const int targetSamplesPerPixel = 32;
        const int accumulatedFrames = targetSamplesPerPixel * 4 - 3;
        const int referenceSamples = 64;
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = CreateHost(backend, width, height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
        if (!device.Capabilities.SupportsRayTracing)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} device has no hardware ray-query support.");
        }

        IShaderCompiler compiler = host.Services.GetRequiredService<IShaderCompiler>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        CameraState camera = PrismGpuFixture.CreateCamera((uint)width, (uint)height, Vector3.Zero, distance: 6f);
        renderer.Scene.Camera = camera;
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;

        PathScene denseRoom = PrismDynamicCertificationTests.CreateDenseRoom();
        AddDenseRoomRasterInstances(renderer.Scene, content, denseRoom);
        RaySceneSnapshot snapshot = new();
        snapshot.Extract(renderer.Scene, content);
        PathScene referenceScene = PathSceneFactory.FromSnapshot(snapshot, content, [], denseRoom.Environment);
        using var lighting = new DynamicLightingRenderer(width, height);
        lighting.BindScene(renderer.Scene, content, denseRoom.Environment);
        renderer.Scene.SetDynamicLighting(0, lighting);
        try
        {
            host.RunFrames(accumulatedFrames - 1);
            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            Assert.True(lighting.GpuHistoryAvailable);
            ulong expectedResidentBytes = (ulong)width * (ulong)height * HistoryBytesPerPixel + CameraBytes + 1_638_400UL +
                ((ulong)referenceScene.Triangles.Length * 9UL + (ulong)referenceScene.MaterialEntries.Length * 8UL + (ulong)referenceScene.Emitters.Length) * 16UL +
                (ulong)referenceScene.Triangles.Length * 3UL * 16UL;
            Assert.Equal(expectedResidentBytes, lighting.GpuResidentBytes);
            Assert.Equal(width, renderer.CapturedHdrWidth);
            Assert.Equal(height, renderer.CapturedHdrHeight);

            Vector3[] dynamicPixels = new Vector3[width * height];
            ReadOnlySpan<Half> captured = renderer.CapturedHdrRgba.Span;
            for (int i = 0; i < dynamicPixels.Length; i++)
            {
                int rgba = i * 4;
                dynamicPixels[i] = new Vector3(
                    (float)captured[rgba],
                    (float)captured[rgba + 1],
                    (float)captured[rgba + 2]);
            }

            using var reference = new PathTracer(
                device,
                compiler,
                referenceScene,
                new PathCamera(camera),
                width,
                height,
                maxBounces: 4,
                seed: 0xD1A6_2026);
            PathFilm referenceFilm = reference.CreateFilm();
            for (int sample = 0; sample < referenceSamples; sample++)
            {
                Assert.Equal(width * height, reference.RenderSample(referenceFilm));
            }

            var rays = new PathCamera(camera).Prepare(width, height);
            using var geometry = new CpuRayScene(referenceScene.Triangles);
            double panelSquaredError = 0d;
            double panelReferenceEnergy = 0d;
            double panelReferenceEnergySum = 0d;
            double panelDynamicEnergy = 0d;
            double allSquaredError = 0d;
            double allReferenceEnergy = 0d;
            int panelPixels = 0;
            int panelReferenceHighlights = 0;
            int panelDynamicHighlights = 0;
            int sharedHighlights = 0;
            for (int i = 0; i < dynamicPixels.Length; i++)
            {
                Vector3 referencePixel = referenceFilm.Pixels[i];
                Vector3 dynamicPixel = dynamicPixels[i];
                double error = Vector3.DistanceSquared(dynamicPixel, referencePixel);
                allSquaredError += error;
                allReferenceEnergy += referencePixel.LengthSquared();
                var ray = rays.Generate(i % width, i / width, .5f, .5f, .5f, .5f, .5f);
                if (!geometry.Trace(ray, out RayHit hit) ||
                    MathF.Abs(hit.Position.Z + 3.1f) > 0.02f ||
                    hit.Position.X < -3.5f || hit.Position.X > -0.5f ||
                    hit.Position.Y < -0.2f || hit.Position.Y > 2.2f)
                {
                    continue;
                }

                panelPixels++;
                panelSquaredError += error;
                panelReferenceEnergy += referencePixel.LengthSquared();
                panelReferenceEnergySum += referencePixel.Length();
                panelDynamicEnergy += dynamicPixel.Length();
                bool referenceBright = referencePixel.X > 100f;
                bool dynamicBright = dynamicPixel.X > 100f;
                panelReferenceHighlights += referenceBright ? 1 : 0;
                panelDynamicHighlights += dynamicBright ? 1 : 0;
                sharedHighlights += referenceBright && dynamicBright ? 1 : 0;
            }

            double panelRgbRms = Math.Sqrt(panelSquaredError / Math.Max(panelReferenceEnergy, 1e-20d));
            double wholeRgbRms = Math.Sqrt(allSquaredError / Math.Max(allReferenceEnergy, 1e-20d));
            double panelEnergyError = Math.Abs(panelDynamicEnergy - panelReferenceEnergySum) /
                Math.Max(panelReferenceEnergySum, 1e-20d);
            output.WriteLine(
                $"{backend} dense-room GPU/Reference (4 bounces, dynamic {accumulatedFrames} convergence frames " +
                $"for {targetSamplesPerPixel} samples/pixel, " +
                $"{referenceSamples}-spp GPU Reference): panel pixels={panelPixels}, " +
                $"panel RGB RMS={panelRgbRms:P2}, whole RGB RMS={wholeRgbRms:P2}, " +
                $"panel energy error={panelEnergyError:P2}, bright overlap={sharedHighlights}/" +
                $"{panelReferenceHighlights} Reference highlights (dynamic={panelDynamicHighlights}); " +
                $"dynamic GPU resident bytes={lighting.GpuResidentBytes} (explicit resources; AS driver bytes excluded).");

            Assert.True(panelPixels >= 12, $"Only {panelPixels} original glossy-panel pixels were compared.");
            Assert.True(panelReferenceHighlights > 0, "The GPU Reference produced no bright glossy-panel highlights.");
            Assert.True(sharedHighlights > panelReferenceHighlights * 0.75d,
                $"Dynamic glossy highlights overlapped only {sharedHighlights}/{panelReferenceHighlights} GPU Reference highlights.");
            Assert.True(panelRgbRms < 0.25d,
                $"Dynamic glossy-panel RGB RMS diverged from GPU Reference by {panelRgbRms:P2}.");
            Assert.True(panelEnergyError < 0.10d,
                $"Dynamic glossy-panel energy diverged from GPU Reference by {panelEnergyError:P2}.");
            Assert.True(wholeRgbRms < 0.25d,
                $"Dense-room RGB RMS diverged from GPU Reference by {wholeRgbRms:P2}.");

            if (device is VulkanRHIDevice vulkan)
            {
                Assert.Equal(0, vulkan.ValidationErrorCount);
            }
        }
        finally
        {
            renderer.Scene.SetDynamicLighting(0, null);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void NativeDynamicTransportRunsAt1080pWithoutCpuHistoryBuffers(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = CreateHost(backend, ProductionWidth, ProductionHeight);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        IRHIDevice device = host.Services.GetRequiredService<IRHIDevice>();
        if (!device.Capabilities.SupportsRayTracing)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} device has no hardware ray-query support.");
        }

        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        RenderScene scene = renderer.Scene;
        scene.Camera = PrismGpuFixture.CreateCamera(
            ProductionWidth, ProductionHeight, Vector3.Zero, distance: 6f);
        scene.SunLight.Intensity = 0f;
        scene.Sky.SkyIntensity = 0f;
        scene.Sky.IblIntensity = 0f;
        scene.Exposure = 1f;

        PathScene denseRoom = PrismDynamicCertificationTests.CreateDenseRoom();
        AddDenseRoomRasterInstances(scene, content, denseRoom);
        RaySceneSnapshot snapshot = new();
        snapshot.Extract(scene, content);
        PathScene extractedScene = PathSceneFactory.FromSnapshot(snapshot, content, [], denseRoom.Environment);

        using var lighting = new DynamicLightingRenderer((int)ProductionWidth, (int)ProductionHeight);
        lighting.BindScene(scene, content, denseRoom.Environment);
        scene.SetDynamicLighting(0, lighting);
        try
        {
            const int targetSamplesPerPixel = 32;
            const int warmupFrames = targetSamplesPerPixel * 4;
            const int measuredFrames = 120;
            host.RunFrames(warmupFrames);
            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            ReadOnlySpan<Half> hdr = renderer.CapturedHdrRgba.Span;
            int litPixels = 0;
            float maximumRadiance = 0f;
            for (int i = 0; i < ProductionWidth * ProductionHeight; i++)
            {
                int rgba = i * 4;
                Vector3 radiance = new(
                    (float)hdr[rgba],
                    (float)hdr[rgba + 1],
                    (float)hdr[rgba + 2]);
                float peak = MathF.Max(radiance.X, MathF.Max(radiance.Y, radiance.Z));
                maximumRadiance = MathF.Max(maximumRadiance, peak);
                litPixels += peak > 0f ? 1 : 0;
            }
            Assert.True(litPixels > 0 && maximumRadiance > 0f,
                $"The 1080p dense-room capture contained no lit pixels ({litPixels}, max {maximumRadiance:G5}).");

            device.WaitIdle();
            double[] cpuFrameMs = new double[measuredFrames];
            double[] cpuAllocatedBytes = new double[measuredFrames];
            double[] uploadedBytes = new double[measuredFrames];
            double[] gpuFrameMs = new double[measuredFrames];
            double[] dynamicPassMs = new double[measuredFrames];
            int gpuFrameCount = 0;
            int dynamicPassCount = 0;
            double maximumAllocatedBytes = 0d;
            long retainedManagedBefore = GC.GetTotalMemory(forceFullCollection: true);
            for (int frame = 0; frame < measuredFrames; frame++)
            {
                long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                long startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
                host.RunFrames(1);
                cpuFrameMs[frame] =
                    (System.Diagnostics.Stopwatch.GetTimestamp() - startTimestamp) *
                    1000d / System.Diagnostics.Stopwatch.Frequency;
                cpuAllocatedBytes[frame] = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                maximumAllocatedBytes = Math.Max(maximumAllocatedBytes, cpuAllocatedBytes[frame]);
                uploadedBytes[frame] = device.LastFrameUploadBytes;

                if (device.LastGpuFrameTimeMs > 0d && double.IsFinite(device.LastGpuFrameTimeMs))
                {
                    gpuFrameMs[gpuFrameCount++] = device.LastGpuFrameTimeMs;
                }

                foreach (GpuPassTiming timing in device.GetLastGpuPassTimings())
                {
                    if (timing.Name == "DynamicLightingPass" &&
                        timing.DurationMs > 0d &&
                        double.IsFinite(timing.DurationMs))
                    {
                        dynamicPassMs[dynamicPassCount++] = timing.DurationMs;
                    }
                }
            }
            device.WaitIdle();
            long retainedManagedDelta = GC.GetTotalMemory(forceFullCollection: true) - retainedManagedBefore;

            Assert.True(lighting.GpuHistoryAvailable);
            Assert.False(lighting.HistoryAcceptanceCountAvailable);
            ulong expectedResidentBytes = (ulong)ProductionWidth * ProductionHeight * HistoryBytesPerPixel + CameraBytes + 1_638_400UL +
                ((ulong)extractedScene.Triangles.Length * 9UL + (ulong)extractedScene.MaterialEntries.Length * 8UL + (ulong)extractedScene.Emitters.Length) * 16UL +
                (ulong)extractedScene.Triangles.Length * 3UL * 16UL;
            Assert.Equal(expectedResidentBytes, lighting.GpuResidentBytes);
            Assert.True(gpuFrameCount >= measuredFrames - 8,
                $"Only {gpuFrameCount}/{measuredFrames} completed GPU frame timestamps were available.");
            Assert.True(dynamicPassCount >= measuredFrames - 8,
                $"Only {dynamicPassCount}/{measuredFrames} dynamic-pass timestamps were available.");
            double gpuFrameP95 = Percentile(gpuFrameMs.AsSpan(0, gpuFrameCount), 0.95d);
            double gpuDynamicP95 = Percentile(dynamicPassMs.AsSpan(0, dynamicPassCount), 0.95d);
            output.WriteLine(
                $"{backend} 1920x1080 stable sweep: CPU frame ms p50/p95/p99=" +
                $"{Percentile(cpuFrameMs, .50):F2}/{Percentile(cpuFrameMs, .95):F2}/{Percentile(cpuFrameMs, .99):F2}; " +
                $"GPU frame ms p50/p95/p99={Percentile(gpuFrameMs.AsSpan(0, gpuFrameCount), .50):F2}/" +
                $"{gpuFrameP95:F2}/" +
                $"{Percentile(gpuFrameMs.AsSpan(0, gpuFrameCount), .99):F2}; dynamic GPU pass ms p50/p95/p99=" +
                $"{Percentile(dynamicPassMs.AsSpan(0, dynamicPassCount), .50):F2}/{gpuDynamicP95:F2}/" +
                $"{Percentile(dynamicPassMs.AsSpan(0, dynamicPassCount), .99):F2}; " +
                $"CPU allocated bytes/frame p50/p95/p99={Percentile(cpuAllocatedBytes, .50):F0}/" +
                $"{Percentile(cpuAllocatedBytes, .95):F0}/{Percentile(cpuAllocatedBytes, .99):F0}; " +
                $"GPU upload bytes/frame p50/p95/p99={Percentile(uploadedBytes, .50):F0}/" +
                $"{Percentile(uploadedBytes, .95):F0}/{Percentile(uploadedBytes, .99):F0}; " +
                $"dynamic explicit GPU resident bytes={lighting.GpuResidentBytes} " +
                $"(AS/allocator overhead excluded); retained managed heap delta={retainedManagedDelta} bytes; " +
                $"lit image pixels={litPixels}, max radiance={maximumRadiance:F4}; " +
                $"{measuredFrames} measured / {warmupFrames} warm-up frames plus 1 capture; " +
                $"{targetSamplesPerPixel}-sample/pixel convergence reached before timing.");
            Assert.True(gpuFrameP95 < 16.67d,
                $"1080p GPU frame p95 was {gpuFrameP95:F2} ms, above the 60-fps 16.67-ms budget.");
            Assert.Equal(0d, maximumAllocatedBytes);
        }
        finally
        {
            scene.SetDynamicLighting(0, null);
        }
    }

    private static void AddDenseRoomRasterInstances(
        RenderScene renderScene,
        ContentManager content,
        PathScene pathScene)
    {
        Dictionary<uint, List<AibouVertex>> verticesByMaterial = [];
        Dictionary<uint, PathMaterial> materialsById = [];
        ReadOnlySpan<RayTriangle> triangles = pathScene.Triangles;
        for (int triangleIndex = 0; triangleIndex < triangles.Length; triangleIndex++)
        {
            RayTriangle triangle = triangles[triangleIndex];
            uint materialId = triangle.Surface.MaterialId;
            if (!verticesByMaterial.TryGetValue(materialId, out List<AibouVertex>? vertices))
            {
                vertices = [];
                verticesByMaterial.Add(materialId, vertices);
            }

            materialsById[materialId] = pathScene.Material(triangleIndex);
            vertices.Add(ToMeshVertex(triangle.A));
            vertices.Add(ToMeshVertex(triangle.B));
            vertices.Add(ToMeshVertex(triangle.C));
        }

        foreach ((uint materialId, List<AibouVertex> vertices) in verticesByMaterial)
        {
            PathMaterial pathMaterial = materialsById[materialId];
            AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
            {
                Name = $"DenseRoom-{materialId}",
                ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
                DoubleSided = true,
                Scalars = new(StringComparer.OrdinalIgnoreCase)
                {
                    [MaterialParameterNames.Metallic] = pathMaterial.Metallic,
                    [MaterialParameterNames.Roughness] = pathMaterial.Roughness,
                    [MaterialParameterNames.EmissiveStrength] = 1f
                },
                Vectors = new(StringComparer.OrdinalIgnoreCase)
                {
                    [MaterialParameterNames.BaseColor] = new Vector4(pathMaterial.BaseColor, 1f),
                    [MaterialParameterNames.Emissive] = new Vector4(pathMaterial.Emission, 1f)
                }
            });
            AibouMesh mesh = new()
            {
                Name = $"DenseRoom-{materialId}",
                Vertices = vertices.ToArray(),
                Indices = Enumerable.Range(0, vertices.Count).Select(index => (uint)index).ToArray(),
                Bounds = new BoundingBox(new Vector3(-6f, -2f, -4f), new Vector3(6f, 5f, 10f))
            };
            AssetHandle<AibouMesh> meshHandle = content.RegisterMesh(mesh);
            renderScene.AddInstance(meshHandle, material, Matrix4x4.Identity);
        }

        static AibouVertex ToMeshVertex(RayVertex vertex) => new()
        {
            Position = vertex.Position,
            Normal = vertex.Normal,
            Tangent = vertex.Tangent,
            TexCoord = vertex.TexCoord,
            Color = vertex.Color
        };
    }

    private static IAibouHost CreateHost(
        string backend,
        uint width = Width,
        uint height = Height,
        bool softwareAdapter = false,
        bool forceComputeTraversal = false,
        HybridLightingBudget? hybridLighting = null)
    {
        AibouHostBuilder builder = AibouHostBuilder.Create();
        if (backend == "d3d12")
        {
            builder.UseD3D12RHI(options =>
            {
                options.InitialWidth = width;
                options.InitialHeight = height;
                options.AdapterPreference = softwareAdapter
                    ? RHIAdapterPreference.Software
                    : RHIAdapterPreference.Default;
            });
        }
        else
        {
            builder.UseVulkanRHI(options =>
            {
                options.InitialWidth = width;
                options.InitialHeight = height;
                options.EnableValidation = true;
            });
        }

        return builder
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = width;
                options.Height = height;
                options.EnableTemporalJitter = false;
                options.EnableTaa = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = false;
                options.EnableDynamicLighting = true;
                options.AddPathTracing();
                options.ForceDynamicLightingComputeTraversalForTests = forceComputeTraversal;
                options.HybridLighting = hybridLighting;
                options.MaxShadowedSpotLights = 0;
                options.ClearColor = new Color4(0f, 0f, 0f);
            })
            .Build();
    }

    private static CameraState CreateCamera(uint width = Width, uint height = Height)
    {
        CameraState camera = CameraState.CreateDefault(width, height);
        camera.Position = new Vector3(0f, 0f, 3f);
        camera.Target = Vector3.Zero;
        camera.Up = Vector3.UnitY;
        camera.FovYRadians = MathF.PI / 3f;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 20f;
        camera.ViewportWidth = width;
        camera.ViewportHeight = height;
        return camera;
    }

    private static PointLight CreateLight(float intensity) =>
        PointLight.Create(new Vector3(0f, 0f, 2.5f), 8f, Vector3.One, intensity);

    private static PathScene CreateForegroundScene() =>
        CreateForegroundScene(new Vector3(0.25f, 0.12f, 0.06f));

    private static PathScene CreateForegroundScene(Vector3 foregroundEmission)
    {
        List<RayTriangle> triangles = [];
        AddPlane(triangles, instanceId: 1, materialId: ReceiverMaterial, z: 0f, halfWidth: 1f, halfHeight: 1f);
        AddPlane(triangles, instanceId: 2, materialId: ForegroundMaterial, z: 1.2f, halfWidth: 12f, halfHeight: 12f);
        PathMaterial[] materials =
        [
            new(ReceiverMaterial, new Vector3(0.7f), Roughness: 0.8f, Emission: new Vector3(0.03f)),
            new(ForegroundMaterial, new Vector3(0.8f), Roughness: 0.8f, Emission: foregroundEmission)
        ];
        return new PathScene(triangles.ToArray(), materials, new Vector3(0.01f));
    }

    private static PathScene CreateSecondaryBounceScene()
    {
        List<RayTriangle> triangles = [];
        AddPlane(triangles, 1, ReceiverMaterial, z: 0f, halfWidth: 1f, halfHeight: 1f);
        AddPlane(triangles, 2, ForegroundMaterial, z: 1f, halfWidth: 0.3f, halfHeight: 0.8f);
        RayVertex a = Vertex(new Vector3(0.5f, -1f, 0.1f));
        RayVertex b = Vertex(new Vector3(0.5f, -1f, 0.9f));
        RayVertex c = Vertex(new Vector3(0.5f, 1f, 0.9f));
        RayVertex d = Vertex(new Vector3(0.5f, 1f, 0.1f));
        triangles.Add(new RayTriangle(3, 0, a, b, c, new RaySurface(ForegroundMaterial, TwoSided: true)));
        triangles.Add(new RayTriangle(3, 1, a, c, d, new RaySurface(ForegroundMaterial, TwoSided: true)));
        PathMaterial[] materials =
        [
            new(ReceiverMaterial, new Vector3(0.7f), Roughness: 0.9f),
            new(ForegroundMaterial, new Vector3(0.8f), Roughness: 0.9f)
        ];
        return new PathScene(triangles.ToArray(), materials, Vector3.Zero);
    }

    private static PathScene CreateClosedWallScene()
    {
        List<RayTriangle> triangles = [];
        AddPlane(triangles, 1, ReceiverMaterial, z: 0f, halfWidth: 1f, halfHeight: 1f);
        AddPlane(triangles, 2, ForegroundMaterial, z: 0.5f, halfWidth: 20f, halfHeight: 20f);
        PathMaterial[] materials =
        [
            new(ReceiverMaterial, new Vector3(0.7f), Roughness: 0.9f),
            new(ForegroundMaterial, new Vector3(0.8f), Roughness: 0.9f)
        ];
        return new PathScene(triangles.ToArray(), materials, Vector3.Zero);
    }

    private static void AddPlane(
        List<RayTriangle> triangles,
        uint instanceId,
        uint materialId,
        float z,
        float halfWidth,
        float halfHeight)
    {
        RayVertex a = Vertex(new Vector3(-halfWidth, -halfHeight, z));
        RayVertex b = Vertex(new Vector3(halfWidth, -halfHeight, z));
        RayVertex c = Vertex(new Vector3(halfWidth, halfHeight, z));
        RayVertex d = Vertex(new Vector3(-halfWidth, halfHeight, z));
        triangles.Add(new RayTriangle(instanceId, 0, a, b, c, new RaySurface(materialId, TwoSided: true)));
        triangles.Add(new RayTriangle(instanceId, 1, a, c, d, new RaySurface(materialId, TwoSided: true)));
    }

    private static RayVertex Vertex(Vector3 position) =>
        new(position, Vector3.UnitZ, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);

    private static byte[] ReadBackbuffer(IRHIDevice device, out uint width, out uint height)
    {
        byte[] pixels = new byte[checked((int)(Width * Height * 4))];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out width, out height));
        return pixels;
    }

    private static int CountChangedPixels(
        ReadOnlySpan<byte> before,
        ReadOnlySpan<byte> after,
        int xMin,
        int xMax,
        int yMin,
        int yMax)
    {
        Assert.Equal(before.Length, after.Length);
        int changed = 0;
        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
            {
                int offset = ((y * (int)Width) + x) * 4;
                if (Math.Max(
                    Math.Abs(before[offset] - after[offset]),
                    Math.Max(
                        Math.Abs(before[offset + 1] - after[offset + 1]),
                        Math.Abs(before[offset + 2] - after[offset + 2]))) >= 4)
                {
                    changed++;
                }
            }
        }

        return changed;
    }

    private static double Percentile(ReadOnlySpan<double> samples, double percentile)
    {
        double[] sorted = samples.ToArray();
        Array.Sort(sorted);
        if (sorted.Length == 0)
        {
            return double.NaN;
        }

        double index = Math.Clamp(percentile, 0d, 1d) * (sorted.Length - 1);
        int lower = (int)index;
        int upper = Math.Min(lower + 1, sorted.Length - 1);
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (index - lower);
    }

    private static float MeanLuminance(
        ReadOnlySpan<byte> pixels,
        int xMin,
        int xMax,
        int yMin,
        int yMax)
    {
        double sum = 0d;
        int count = 0;
        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
            {
                int offset = ((y * (int)Width) + x) * 4;
                sum += (0.2126d * pixels[offset]) + (0.7152d * pixels[offset + 1]) + (0.0722d * pixels[offset + 2]);
                count++;
            }
        }

        return (float)(sum / count);
    }
}
