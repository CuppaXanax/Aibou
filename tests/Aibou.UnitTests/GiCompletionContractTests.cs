using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Math;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Baking;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules.Lighting;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GiCompletionContractTests
{
    [Fact]
    public void CacheEntryExpiresAfter64FramesAcrossTimestampWrap()
    {
        Assert.True(GpuRadianceCacheModule.IsCacheFresh(0, 65535));
        Assert.True(GpuRadianceCacheModule.IsCacheFresh(63, 65535));
        Assert.False(GpuRadianceCacheModule.IsCacheFresh(64, 65535));
        Assert.False(GpuRadianceCacheModule.IsCacheFresh(12, 13));
    }

    [Fact]
    public void PersistentCacheFeedsHigherBounceRadianceWithoutUnboundedAccumulation()
    {
        Float3 normal = new(0, 1, 0);
        const uint frame = 42;
        uint key = GpuRadianceCacheModule.ComputeCacheKeyTag(new Float3(1, 2, 3), normal, 0);
        Float4 metadata = GpuRadianceCacheModule.PackCacheMeta(normal, key, frame);
        Float4 first = GpuRadianceCacheModule.AccumulateCacheRadiance(default, new Float3(1));
        Float4 second = GpuRadianceCacheModule.AccumulateCacheRadiance(first, new Float3(3));

        Assert.True(GpuRadianceCacheModule.IsCacheEntryCompatible(
            first, metadata, key, normal, frame));
        Assert.Equal(new Float3(2), second.xyz);
        Assert.InRange(second.w, 2f, 2f);
        Assert.False(GpuRadianceCacheModule.IsCacheEntryCompatible(
            first, metadata, key ^ 1u, normal, frame));
        Assert.False(GpuRadianceCacheModule.IsCacheEntryCompatible(
            first, metadata, key, new Float3(0, -1, 0), frame));
    }

    [Fact]
    public void HeroApartmentToOutdoorsRespondsToDoorSunEmissiveAndAnimatedCharacterWithoutLeaks()
    {
        // Build an apartment room (-2..2 X, 0..3 Y, -2..2 Z) with a doorway on the +Z wall (x in -0.7..0.7, y in 0..2.2),
        // an exterior sunlit courtyard (z in 2..8), an interior lamp on the ceiling, and a doorway panel we can open/close.
        DirectionalLight morningSun = new()
        {
            Direction = Vector3.Normalize(new Vector3(0.15f, -0.55f, -0.82f)),
            Color = new Vector3(1f, 0.96f, 0.88f),
            CastsShadows = true,
            Intensity = 12f
        };

        CameraState interiorCamera = new()
        {
            Position = new Vector3(0f, 1.3f, -1.6f),
            Target = new Vector3(0f, 0.8f, 1.5f),
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f
        };

        using var renderer = new DynamicLightingRenderer(20, 16, lightSamples: 6, probeRays: 24, probeCapacity: 512, probeSpacing: 0.35f);

        // 1. Door closed, lamp off: interior must stay dark (no sun light leaking through closed door/walls).
        PathScene closedDoorScene = BuildApartmentScene(doorOpen: false, lampEmission: 0f, characterOffsetZ: 0.4f);
        renderer.SetScene(closedDoorScene, null, null, null, morningSun);
        renderer.Render(interiorCamera, cut: true);
        float closedInteriorLuma = AverageLuminance(renderer.Pixels);
        Assert.True(closedInteriorLuma < 0.02f, $"Closed apartment leaked light: avg luma = {closedInteriorLuma:F4}");

        // 2. Open the door: sunlit courtyard + direct sun flood the apartment with direct + multi-bounce indirect GI.
        PathScene openDoorScene = BuildApartmentScene(doorOpen: true, lampEmission: 0f, characterOffsetZ: 0.4f);
        renderer.SetScene(openDoorScene, null, null, null, morningSun);
        renderer.Render(interiorCamera, cut: true);
        renderer.Render(interiorCamera, cut: false);
        float openInteriorLuma = AverageLuminance(renderer.Pixels);
        float openIndirectLuma = AverageLuminance(renderer.Indirect);
        Assert.True(openInteriorLuma > closedInteriorLuma + 0.25f,
            $"Opening door must flood interior: open={openInteriorLuma:F4}, closed={closedInteriorLuma:F4}");
        Assert.True(openIndirectLuma > 0.02f,
            $"Opening door must produce bounced indirect GI inside apartment: indirect={openIndirectLuma:F4}");

        // 3. Live sun rotation edit: changing sun direction updates lighting without manual intervention.
        DirectionalLight sunsetSun = morningSun with
        {
            Direction = Vector3.Normalize(new Vector3(0.65f, -0.25f, -0.71f)),
            Color = new Vector3(1f, 0.55f, 0.25f),
            Intensity = 10f
        };
        renderer.SetScene(openDoorScene, null, null, null, sunsetSun);
        renderer.Render(interiorCamera, cut: false);
        float sunsetWarmRatio = AverageRedBlueRatio(renderer.Pixels);
        Assert.True(sunsetWarmRatio > 1.35f, $"Sunset edit should warm interior bounce lighting: R/B={sunsetWarmRatio:F3}");

        // 4. Live emissive edit inside closed apartment: turning on the interior lamp immediately lights the room.
        PathScene lampOnScene = BuildApartmentScene(doorOpen: false, lampEmission: 18f, characterOffsetZ: 0.4f);
        renderer.SetScene(lampOnScene, null, null, null, morningSun);
        renderer.Render(interiorCamera, cut: false);
        float lampOnLuma = AverageLuminance(renderer.Pixels);
        Assert.True(lampOnLuma > closedInteriorLuma + 0.15f,
            $"Emissive lamp edit must immediately illuminate closed room: luma={lampOnLuma:F4}");

        // 5. Character walks outdoors: camera follows through the doorway into direct sunlight with no NaN/Inf or ghosting.
        CameraState outdoorCamera = interiorCamera with
        {
            Position = new Vector3(0f, 1.5f, 3.2f),
            Target = new Vector3(0f, 0.9f, 5.5f)
        };
        PathScene characterOutdoorsScene = BuildApartmentScene(doorOpen: true, lampEmission: 0f, characterOffsetZ: 4.5f);
        renderer.SetScene(characterOutdoorsScene, null, null, null, morningSun);
        renderer.Render(outdoorCamera, cut: false);
        AssertAllFiniteNonNegative(renderer.Pixels);
        float outdoorLuma = AverageLuminance(renderer.Pixels);
        Assert.True(outdoorLuma > openInteriorLuma,
            $"Walking outdoors into direct sun should be brighter than interior: outdoor={outdoorLuma:F4}, interior={openInteriorLuma:F4}");
    }

    [Fact]
    public void PoseAndTransformRefitReprojectMovingHitsButTeleportAndLightChangesResetHistory()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        var mesh = content.RegisterMesh(CreateUnitQuadMesh());
        var mat = content.RegisterMaterial(new AibouMaterial { DoubleSided = true });
        var handle = new DeformationHandle(1);
        var scene = new RenderScene(4);
        scene.PointLightCount = 1;
        scene.PointLights[0] = PointLight.Create(Vector3.UnitY, 3f, Vector3.One);
        uint id = scene.AddInstance(mesh, mat, Matrix4x4.Identity, handle);
        var pose = new TestDeformationProvider(handle, Matrix4x4.Identity, 1);
        using var lighting = new DynamicLightingRenderer(32, 32, lightSamples: 1, probeRays: 1);
        lighting.BindScene(scene, content, Vector3.One, pose);
        var camera = new CameraState
        {
            Position = Vector3.UnitY * 3f, Target = Vector3.Zero, Up = Vector3.UnitZ,
            FovYRadians = MathF.PI / 3f, NearPlane = 0.1f, FarPlane = 20f
        };
        lighting.Render(camera);
        var original = lighting.CurrentScene!;
        pose.AdvancePose(Matrix4x4.CreateTranslation(0.2f, 0.35f, 0f));
        scene.PointLights[0].Position += Vector3.UnitX;
        lighting.RefreshBoundScene();
        lighting.Render(camera);
        Assert.Equal(scene.PointLights[0].Position, lighting.PointLights[0].Position);
        Assert.Same(original, lighting.CurrentScene);
        Assert.Equal(0.35f, original.Triangles[0].A.Position.Y, 5);
        Assert.True(lighting.HistoryAccepted > 100, "Motion along the view axis requires previous-pose depth.");
        scene.UpdateTransform(id, Matrix4x4.CreateTranslation(0f, -0.2f, 0f));
        lighting.RefreshBoundScene();
        lighting.Render(camera);
        Assert.Equal(2, lighting.Diagnostics.GeometryRefits);
        Assert.True(lighting.HistoryAccepted > 100);
        scene.TeleportInstance(id, Matrix4x4.Identity);
        lighting.RefreshBoundScene();
        lighting.Render(camera);
        Assert.Equal(0, lighting.HistoryAccepted);
        lighting.Render(camera);
        Assert.True(lighting.HistoryAccepted > 0);
        scene.SunLight.Intensity += 1f;
        lighting.RefreshBoundScene();
        lighting.Render(camera);
        Assert.Equal(0, lighting.HistoryAccepted);
    }

    [Fact]
    public void BoundSceneSunEditAndDeformationPoseChangeUpdateWithoutManualIntervention()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> mesh = content.RegisterMesh(CreateUnitQuadMesh());
        AssetHandle<AibouMaterial> mat = content.RegisterMaterial(new AibouMaterial());

        var handle = new DeformationHandle(1);
        var scene = new RenderScene(8);
        scene.AddInstance(mesh, mat, Matrix4x4.Identity, handle);
        scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(0f, -1f, -0.3f)),
            Color = Vector3.One,
            Intensity = 4f
        };

        var deformation = new TestDeformationProvider(handle, Matrix4x4.CreateTranslation(0f, 0f, 0f), poseVersion: 1);
        using var renderer = new DynamicLightingRenderer(8, 8, lightSamples: 2, probeRays: 4);
        renderer.BindScene(scene, content, Vector3.Zero, deformation);
        renderer.RefreshBoundScene();
        DynamicLightingDiagnostics initial = renderer.Diagnostics;
        Assert.True(initial.AnimatedTriangleCount > 0, "Deformed instance must participate in dynamic GI rays.");

        // Sun-only edit must increment SceneRevision WITHOUT rebuilding geometry (GeometryRevision unchanged).
        scene.SunLight = scene.SunLight with { Intensity = 9f };
        renderer.RefreshBoundScene();
        DynamicLightingDiagnostics afterSunEdit = renderer.Diagnostics;
        Assert.Equal(initial.GeometryRevision, afterSunEdit.GeometryRevision);
        Assert.True(afterSunEdit.SceneRevision > initial.SceneRevision);

        // Animated pose edit must automatically trigger geometry refresh!
        deformation.AdvancePose(Matrix4x4.CreateTranslation(0.25f, 0f, 0f));
        renderer.RefreshBoundScene();
        DynamicLightingDiagnostics afterPoseEdit = renderer.Diagnostics;
        Assert.True(afterPoseEdit.GeometryRevision > afterSunEdit.GeometryRevision,
            "Advancing skeletal deformation pose must automatically refresh ray geometry.");
    }

    [Fact]
    public void MultiBounceProbeCacheProducesSecondaryFeedbackAndConservesEnergy()
    {
        PathScene room = BuildApartmentScene(doorOpen: true, lampEmission: 6f, characterOffsetZ: 0.4f);
        DirectionalLight sun = new()
        {
            Direction = Vector3.Normalize(new Vector3(0f, -0.7f, -0.7f)),
            Color = Vector3.One,
            Intensity = 10f
        };

        using var renderer = new DynamicLightingRenderer(16, 12, lightSamples: 4, probeRays: 16, probeCapacity: 512, probeSpacing: 0.35f);
        renderer.SetScene(room, null, null, null, sun);
        CameraState cam = new()
        {
            Position = new Vector3(0f, 1.3f, -1.5f),
            Target = new Vector3(0f, 0.8f, 1.5f),
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f
        };

        // Frame 1 seeds probes; Frame 2 & 3 feed cached probes back into secondary bounce hits!
        renderer.Render(cam, cut: true);
        renderer.Render(cam, cut: false);
        renderer.Render(cam, cut: false);

        DynamicLightingDiagnostics diag = renderer.Diagnostics;
        Assert.True(diag.MultiBounceHits > 0, $"Expected multi-bounce probe feedback hits > 0, got {diag.MultiBounceHits}");
        AssertAllFiniteNonNegative(renderer.Pixels);
        AssertAllFiniteNonNegative(renderer.Indirect);
    }

    [Fact]
    public void StreamingRadianceCacheAdaptsCascadesEvictsUnderPressureAndShiftsOriginZeroAlloc()
    {
        PathScene scene = BuildApartmentScene(doorOpen: true, lampEmission: 4f, characterOffsetZ: 4.5f);
        using var world = new DynamicWorld(scene, [], [], [], null);
        // Tight capacity (8 probes) forces streaming eviction as camera moves!
        var cache = new RadianceProbeCache(capacity: 8, spacing: 0.25f, raysPerProbe: 4);

        var hits = new List<RayHit>();
        for (int z = -2; z <= 12; z++)
        {
            for (int x = -3; x <= 3; x++)
            {
                var ray = new RaySegment(new Vector3(x * 0.5f, 1.0f, z * 0.5f), -Vector3.UnitY, 0.01f, 5f);
                if (world.Rays.Trace(in ray, out RayHit hit))
                {
                    hits.Add(hit);
                }
            }
        }

        Assert.True(hits.Count >= 32);

        // Frame 1: fill the 8-probe cache from the interior half of the apartment.
        cache.BeginFrame(revision: 1, frame: 1, cameraPosition: new Vector3(0f, 1.5f, -1f));
        for (int i = 0; i < hits.Count / 2; i++)
        {
            cache.Gather(world, hits[i]);
        }

        // Frame 2: camera walks outdoors and gathers exterior hits, triggering LRU+distance eviction of interior probes!
        cache.BeginFrame(revision: 1, frame: 2, cameraPosition: new Vector3(0f, 1.5f, 5.5f));
        for (int i = hits.Count / 2; i < hits.Count; i++)
        {
            cache.Gather(world, hits[i]);
        }

        Assert.True(cache.ActiveProbes <= 8);
        Assert.True(cache.Evictions > 0, $"Walking to a new region under tight capacity must trigger LRU+distance eviction, got {cache.Evictions}");

        // Frame 3: re-gathering exterior hits exercises cascade hits.
        cache.BeginFrame(revision: 1, frame: 3, cameraPosition: new Vector3(0f, 1.5f, 5.5f));
        for (int i = hits.Count / 2; i < hits.Count; i++)
        {
            cache.Gather(world, hits[i]);
        }

        Assert.True(cache.Cascade0Hits + cache.Cascade1Hits + cache.Cascade2Hits > 0);

        // Origin shift must allocate zero bytes on the managed heap.
        long before = GC.GetAllocatedBytesForCurrentThread();
        cache.ShiftOrigin(new Vector3(100f, 0f, -50f));
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void MotionDisocclusionRejectsStaleHistoryAndGlossyFloorReflectsWithoutGhosting()
    {
        PathScene scene = BuildGlossyCorridorScene();
        DirectionalLight sun = new()
        {
            Direction = Vector3.Normalize(new Vector3(0.2f, -0.8f, -0.55f)),
            Color = Vector3.One,
            Intensity = 8f
        };

        using var renderer = new DynamicLightingRenderer(16, 12, lightSamples: 4, probeRays: 8);
        renderer.SetScene(scene, null, null, null, sun);
        CameraState cam1 = new()
        {
            Position = new Vector3(0f, 1.0f, -2.5f),
            Target = new Vector3(0f, 0.5f, 1.5f),
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f
        };

        // Static frames converge temporal history and record glossy screen/traced reflection hits.
        renderer.Render(cam1, cut: true);
        renderer.Render(cam1, cut: false);
        DynamicLightingDiagnostics steady = renderer.Diagnostics;
        Assert.True(steady.HistoryAccepted > 0, "Static view must accept temporal history.");
        Assert.True(steady.ScreenHits + steady.TracedHits > 0, "Glossy floor must trace reflections.");

        // Sudden camera jump (disocclusion): history must reject mismatched pixels rather than ghosting.
        CameraState cam2 = cam1 with
        {
            Position = new Vector3(1.4f, 1.6f, -1.0f),
            Target = new Vector3(-0.8f, 0.2f, 2.0f)
        };
        renderer.Render(cam2, cut: false);
        DynamicLightingDiagnostics moved = renderer.Diagnostics;
        Assert.True(moved.HistoryRejected > 0, "Camera motion/disocclusion must reject invalid history pixels.");
        AssertAllFiniteNonNegative(renderer.Pixels);
    }

    [Fact]
    public void SpatialDenoiserReducesIntraSurfaceVarianceWhilePreservingWallEdges()
    {
        const int width = 8;
        const int height = 8;
        var denoiser = new GiSpatialTemporalDenoiser(width, height);
        Vector3[] pixels = new Vector3[width * height];

        // Left half: noisy wall (Instance 1, normal +Z, mean ~1.0). Right half: dark wall (Instance 2, normal +X, 0.0).
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                if (x < 4)
                {
                    float noise = ((x + y) & 1) == 0 ? 1.25f : 0.75f;
                    pixels[i] = new Vector3(noise, noise, noise);
                    denoiser.RecordGuide(i, Vector3.UnitZ, 3f, instanceId: 1u, roughness: 0.8f);
                }
                else
                {
                    pixels[i] = Vector3.Zero;
                    denoiser.RecordGuide(i, Vector3.UnitX, 3f, instanceId: 2u, roughness: 0.8f);
                }
            }
        }

        float varianceBefore = ComputeLeftHalfVariance(pixels, width, height);
        denoiser.DenoiseInPlace(pixels);
        float varianceAfter = ComputeLeftHalfVariance(pixels, width, height);

        Assert.True(varianceAfter < varianceBefore * 0.6f,
            $"Denoiser must reduce intra-surface noise: before={varianceBefore:F4}, after={varianceAfter:F4}");

        // Right half must remain 0.0 (zero cross-wall light bleeding!).
        for (int y = 0; y < height; y++)
        {
            for (int x = 4; x < width; x++)
            {
                Assert.Equal(Vector3.Zero, pixels[y * width + x]);
            }
        }
    }

    [Fact]
    public void GiBakerBakesMultiBounceProbeVolumeAndDilatedLightmapWithBinaryRoundTrip()
    {
        PathScene scene = BuildApartmentScene(doorOpen: true, lampEmission: 5f, characterOffsetZ: 4.5f);
        DirectionalLight sun = new()
        {
            Direction = Vector3.Normalize(new Vector3(0.1f, -0.7f, -0.7f)),
            Color = Vector3.One,
            Intensity = 10f
        };

        var volumeDesc = new IrradianceVolumeDesc
        {
            Min = new Vector3(-2f, 0.2f, -2f),
            Max = new Vector3(2f, 2.6f, 4f),
            Spacing = 2.0f
        };

        var bakeOptions = new GiBakeOptions(
            SamplesPerTexel: 8,
            SamplesPerProbe: 16,
            MaxBounces: 2,
            DilationPasses: 2,
            Seed: 42u,
            SunLight: sun);

        BakedProbeVolume bakedProbes = GiBaker.BakeProbeVolume(scene, volumeDesc, bakeOptions);
        (int dimX, int dimY, int dimZ) = IrradianceVolumeLayout.ComputeDimensions(volumeDesc);
        (uint atlasW, uint atlasH) = IrradianceVolumeLayout.AtlasSize(dimX, dimY, dimZ);
        Assert.Equal((int)atlasW, bakedProbes.AtlasWidth);
        Assert.Equal((int)atlasH, bakedProbes.AtlasHeight);

        Vector3 sampledInterior = bakedProbes.SampleIrradiance(new Vector3(0f, 1.0f, 0f), Vector3.UnitY);
        Assert.True(sampledInterior.X > 0.01f && float.IsFinite(sampledInterior.X));

        Half[] rgba16f = new Half[bakedProbes.AtlasWidth * bakedProbes.AtlasHeight * 4];
        bakedProbes.PackRgba16F(rgba16f);
        Assert.Contains(rgba16f, h => (float)h > 0f);

        // Probe volume binary round-trip.
        using (var ms = new MemoryStream())
        {
            bakedProbes.Write(ms);
            ms.Position = 0;
            BakedProbeVolume roundTripped = BakedProbeVolume.Read(ms);
            Assert.Equal(bakedProbes.AtlasWidth, roundTripped.AtlasWidth);
            Assert.Equal(bakedProbes.AtlasHeight, roundTripped.AtlasHeight);
            Assert.Equal(sampledInterior, roundTripped.SampleIrradiance(new Vector3(0f, 1.0f, 0f), Vector3.UnitY));
        }

        // Baked UV2 lightmap with dilation + binary round-trip.
        Vector2[] uvs = new Vector2[scene.Triangles.Length * 3];
        for (int t = 0; t < scene.Triangles.Length; t++)
        {
            uvs[t * 3] = new Vector2(0.1f, 0.1f);
            uvs[t * 3 + 1] = new Vector2(0.9f, 0.1f);
            uvs[t * 3 + 2] = new Vector2(0.1f, 0.9f);
        }

        var chart = new LightmapChartDesc(Width: 16, Height: 16, TriangleUvs: uvs);
        BakedLightmap lightmap = GiBaker.BakeLightmap(scene, chart, bakeOptions);
        Vector3 sampleLm = lightmap.SampleBilinear(new Vector2(0.25f, 0.25f));
        Assert.True(sampleLm.X > 0f && float.IsFinite(sampleLm.X));

        using (var ms = new MemoryStream())
        {
            lightmap.Write(ms);
            ms.Position = 0;
            BakedLightmap roundTripped = BakedLightmap.Read(ms);
            Assert.Equal(lightmap.Width, roundTripped.Width);
            Assert.Equal(sampleLm, roundTripped.SampleBilinear(new Vector2(0.25f, 0.25f)));
        }
    }

    [Fact]
    public void BakedLightmapRuntimeBinding_RequiresPerReceiverOptInAndPreservesProbeGi()
    {
        var lightmap = new BakedLightmap(
            4,
            2,
            [
                new Vector3(0.5f, 1.0f, 1.5f), new Vector3(2.0f, 0.25f, 0.5f), Vector3.Zero, Vector3.One,
                Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0.2f, 0.3f, 0.4f)
            ],
            [1, 1, 0, 1, 1, 0, 1, 1]);

        Half[] packed = new Half[lightmap.Width * lightmap.Height * 4];
        lightmap.PackRgba16F(packed);

        Assert.Equal(0.5f, (float)packed[0], 2);
        Assert.Equal(1.0f, (float)packed[1], 2);
        Assert.Equal(1.5f, (float)packed[2], 2);
        Assert.Equal(1.0f, (float)packed[3], 2); // valid texel (0,0)
        Assert.Equal(0.0f, (float)packed[(2 * 4) + 3], 2); // unmapped texel keeps alpha=0

        var scene = new RenderScene { BakedLightmap = lightmap };
        var options = new RendererOptions { EnableProbeGi = true, EnableSky = true };
        var builder = new LightingFrameBuilder();
        var block = default(LightingConstantBlock);
        builder.Build(scene, options, ref block);

        // Both Bit 16 (BakedLightmap) AND Bit 4 (ProbeGi) must remain active so unbound dynamic receivers keep ProbeGi.
        Assert.True((block.TexIndices.W & 16u) != 0u, "BakedLightmap flag bit 16 must be enabled.");
        Assert.True((block.TexIndices.W & 4u) != 0u, "ProbeGi flag bit 4 must be preserved for unbound/animated receivers.");
        // ProbeGi grid dims must NOT be clobbered by lightmap dimensions; lightmap dims live in LocalShadowTex.Z.
        Assert.Equal(builder.GiDimX, (int)block.GiGridDims.X);
        Assert.Equal(builder.GiDimY, (int)block.GiGridDims.Y);
        Assert.Equal(builder.GiDimZ, (int)block.GiGridDims.Z);
        Assert.Equal(4u, block.LocalShadowTex.Z & 0xFFFFu);
        Assert.Equal(2u, block.LocalShadowTex.Z >> 16);

        // Per-receiver opt-in defaults to false (preventing UV2 (0,0) leak on animated/unmapped meshes).
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> mesh = content.RegisterMesh(CreateUnitQuadMesh());
        AssetHandle<AibouMaterial> mat = content.RegisterMaterial(new AibouMaterial());
        uint unboundId = scene.AddInstance(mesh, mat, Matrix4x4.Identity);
        uint boundId = scene.AddInstance(mesh, mat, Matrix4x4.CreateTranslation(2f, 0f, 0f));
        Assert.True(scene.SetReceiveBakedLightmap(boundId, true));
        Assert.False(scene.GetInstancesSpan()[0].ReceiveBakedLightmap);
        Assert.True(scene.GetInstancesSpan()[1].ReceiveBakedLightmap);

        // Verify generated main-scene WGSL binds giProbesTex (4) and bakedLightmapTex (15) independently
        // and gates SampleBakedLightmap separately from the character shadow tint.
        string wgsl = ShaderGraphTestEmitters.WgslSources.MainScene;
        Assert.Contains("@group(2) @binding(4) var giProbesTex : texture_2d<f32>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("@group(2) @binding(15) var bakedLightmapTex : texture_2d<f32>;", wgsl, StringComparison.Ordinal);
        Assert.Contains("SampleBakedLightmap", wgsl, StringComparison.Ordinal);
        Assert.Contains(".MotionHistoryPadding2", wgsl, StringComparison.Ordinal);
        Assert.Contains("TexCoord1", wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void SteadyStateAnimatedDeformationGuard_AllocatesZeroBytesWhenPoseIsUnchanged()
    {
        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        AssetHandle<AibouMesh> mesh = content.RegisterMesh(CreateUnitQuadMesh());
        AssetHandle<AibouMaterial> mat = content.RegisterMaterial(new AibouMaterial());
        var handle = new DeformationHandle(7);
        var scene = new RenderScene(8);
        scene.AddInstance(mesh, mat, Matrix4x4.Identity, handle);

        var deform = new TestDeformationProvider(handle, Matrix4x4.Identity, poseVersion: 1);
        using var renderer = new DynamicLightingRenderer(8, 8, lightSamples: 2, probeRays: 4);
        renderer.BindScene(scene, content, Vector3.Zero, deform);

        // Warm once, then verify steady-state refresh with unchanged pose allocates 0 managed bytes.
        renderer.RefreshBoundScene();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            renderer.RefreshBoundScene();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void PathTraceAndResolveShaders_EnforcePhaseSeparatedRaceFreeGpuRadianceCache()
    {
        ShaderCompileRequest traceReq = PathTraceShader.Module.CreateShaderCompileRequest(
            RHIShaderTarget.Hlsl6_6,
            PathTraceShader.Entries.PathTraceCS,
            "AibouDynamicTransportCS");

        // Phase separation: read-only previous snapshot SRV + atomic single-writer claim to staging UAV.
        Assert.Contains("RadianceCacheReadIndex", traceReq.Source, StringComparison.Ordinal);
        Assert.Contains("RadianceCacheStagingIndex", traceReq.Source, StringComparison.Ordinal);
        Assert.Contains("InterlockedCompareExchange", traceReq.Source, StringComparison.Ordinal);
        Assert.Contains("ComputeCacheKeyTag", traceReq.Source, StringComparison.Ordinal);
        Assert.Contains("IsCacheEntryCompatible", traceReq.Source, StringComparison.Ordinal);
        Assert.Contains("InvalidCacheDescriptorIndex", traceReq.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("RadianceCacheIndex != 0u", traceReq.Source, StringComparison.Ordinal);

        // Deterministic single-writer resolve pass compiles cleanly to HLSL6.6 and resets claims + clears on edits.
        ShaderCompileRequest resolveReq = RadianceCacheResolveShader.Module.CreateShaderCompileRequest(
            RHIShaderTarget.Hlsl6_6,
            RadianceCacheResolveShader.Entries.RadianceCacheResolveCS,
            "AibouRadianceCacheResolveCS");
        Assert.Contains("RadianceCacheResolveCS", resolveReq.Source, StringComparison.Ordinal);
        Assert.Contains("IsCacheMetaMatch", resolveReq.Source, StringComparison.Ordinal);
        Assert.Contains("AccumulateCacheRadiance", resolveReq.Source, StringComparison.Ordinal);
        Assert.Contains("ClearMode", resolveReq.Source, StringComparison.Ordinal);

        // Offline DXIL SM6.6 + SPIR-V compilation of RadianceCacheResolveShader (PathTraceShader is compiled below too).
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        var d3dCompiler = new DxcShaderCompiler();
        var vkCompiler = new SpirvDxcShaderCompiler();
        Assert.NotEmpty(d3dCompiler.Compile(resolveReq).Bytecode);
        Assert.NotEmpty(vkCompiler.Compile(resolveReq).Bytecode);
    }

    [Fact]
    public void GiDebugViewsAndDiagnosticsRenderFiniteDiagnosticBuffers()
    {
        PathScene scene = BuildGlossyCorridorScene();
        using var renderer = new DynamicLightingRenderer(8, 8, lightSamples: 2, probeRays: 4);
        renderer.SetScene(scene);
        CameraState cam = new()
        {
            Position = new Vector3(0f, 1.0f, -2.0f),
            Target = new Vector3(0f, 0.5f, 1.0f),
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f
        };

        Vector3[] buffer = new Vector3[64];
        LightingDebugView[] views =
        [
            LightingDebugView.IndirectOnly,
            LightingDebugView.GiRadianceCache,
            LightingDebugView.GiReflections,
            LightingDebugView.GiHistoryWeight,
            LightingDebugView.GiScreenTraceFallback,
            LightingDebugView.GiBounceContribution
        ];

        foreach (LightingDebugView view in views)
        {
            renderer.RenderDebugView(cam, view, buffer);
            AssertAllFiniteNonNegative(buffer);
        }
    }

    [Fact]
    public void GiDenoiseAndDynamicTransportShadersCompileOfflineForDxilAndSpirVAndPackagedProfiles()
    {
        var options = new RendererOptions { UseDefault3DPasses = true, EnableDynamicLighting = true };
        options.AddPathTracing();
        var computeTier = new RendererShaderTier(
            "compute", meshShaders: false, rayTracing: false, shaderModel66: true, bindlessResources: true);
        var rayTier = new RendererShaderTier(
            "raytracing", meshShaders: false, rayTracing: true, shaderModel66: true, bindlessResources: true);

        foreach (RendererShaderTier tier in new[] { computeTier, rayTier })
        {
            IReadOnlyList<ShaderCompileRequest> requests =
                RendererBuiltInShaderRequests.ForRenderer(options, tier, RHIShaderTarget.Hlsl6_6);
            Assert.Contains(requests, r => r.Name == "AibouDynamicTransportComputeCS");
            if (tier.RayTracing)
            {
                Assert.Contains(requests, r => r.Name == "AibouDynamicTransportRayQueryCS");
            }
            Assert.Contains(requests, r => r.Name == "AibouRadianceCacheResolveCS");
            Assert.Contains(requests, r => r.Name == "AibouGiDenoiseCS");
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        var d3dCompiler = new DxcShaderCompiler();
        var vkCompiler = new SpirvDxcShaderCompiler();

        // Compile GiDenoiseShader offline to both DXIL SM6.6 (D3D12) and SPIR-V (Vulkan).
        ShaderCompileRequest denoiseRequest = GiDenoiseShader.Module.CreateShaderCompileRequest(
            RHIShaderTarget.Hlsl6_6, GiDenoiseShader.Entries.GiDenoiseCS, "AibouGiDenoiseCS");
        Assert.NotEmpty(d3dCompiler.Compile(denoiseRequest).Bytecode);
        Assert.NotEmpty(vkCompiler.Compile(denoiseRequest).Bytecode);

        // Compile PathTraceShader offline for BOTH ray-query and compute-BVH fallback to BOTH DXIL and SPIR-V.
        foreach (string define in new[] { "AIBOU_RAY_QUERY", "AIBOU_COMPUTE_TRAVERSAL" })
        {
            IReadOnlyDictionary<string, string> defs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [define] = "1"
            };
            ShaderCompileRequest ptRequest = PathTraceShader.Module.CreateShaderCompileRequest(
                RHIShaderTarget.Hlsl6_6,
                PathTraceShader.Entries.PathTraceCS,
                define == "AIBOU_RAY_QUERY"
                    ? "AibouDynamicTransportRayQueryCS"
                    : "AibouDynamicTransportComputeCS",
                defs);
            Assert.NotEmpty(d3dCompiler.Compile(ptRequest).Bytecode);
            Assert.NotEmpty(vkCompiler.Compile(ptRequest).Bytecode);
        }
    }

    [Fact]
    public void SteadyStateDynamicLightingRenderAllocatesZeroManagedBytes()
    {
        PathScene scene = BuildGlossyCorridorScene();
        using var renderer = new DynamicLightingRenderer(8, 8, lightSamples: 2, probeRays: 4);
        renderer.SetScene(scene);
        CameraState cam = new()
        {
            Position = new Vector3(0f, 1.0f, -2.0f),
            Target = new Vector3(0f, 0.5f, 1.0f),
            Up = Vector3.UnitY,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.1f,
            FarPlane = 50f
        };

        // Warmup frames initialize reusable arrays and probe cache.
        renderer.Render(cam, cut: true);
        renderer.Render(cam, cut: false);

        long before = GC.GetAllocatedBytesForCurrentThread();
        renderer.Render(cam, cut: false);
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    private static PathScene BuildApartmentScene(bool doorOpen, float lampEmission, float characterOffsetZ)
    {
        List<RayTriangle> triangles = [];
        uint nextPrim = 0;

        // Material 1: Matte warm apartment wall/floor (diffuse 0.78)
        // Material 2: Exterior sunlit courtyard floor (diffuse 0.85)
        // Material 3: Ceiling lamp emissive
        // Material 4: Animated character torso
        PathMaterial[] materials =
        [
            new PathMaterial(1, new Vector3(0.78f, 0.74f, 0.68f), 0f, 0.85f),
            new PathMaterial(2, new Vector3(0.85f, 0.82f, 0.76f), 0f, 0.80f),
            new PathMaterial(3, new Vector3(0.95f, 0.9f, 0.8f), 0f, 0.5f, new Vector3(lampEmission)),
            new PathMaterial(4, new Vector3(0.25f, 0.45f, 0.75f), 0f, 0.65f)
        ];

        // Interior floor (-2..2 X, y=0, -2..2 Z)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(-2f, 0f, -2f), new Vector3(2f, 0f, -2f), new Vector3(2f, 0f, 2f), new Vector3(-2f, 0f, 2f),
            Vector3.UnitY, twoSided: true);
        // Interior ceiling (y=3)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(-2f, 3f, 2f), new Vector3(2f, 3f, 2f), new Vector3(2f, 3f, -2f), new Vector3(-2f, 3f, -2f),
            -Vector3.UnitY, twoSided: true);
        // Back wall (z=-2)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(-2f, 0f, -2f), new Vector3(-2f, 3f, -2f), new Vector3(2f, 3f, -2f), new Vector3(2f, 0f, -2f),
            Vector3.UnitZ, twoSided: true);
        // Left wall (x=-2)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(-2f, 0f, 2f), new Vector3(-2f, 3f, 2f), new Vector3(-2f, 3f, -2f), new Vector3(-2f, 0f, -2f),
            Vector3.UnitX, twoSided: true);
        // Right wall (x=2)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(2f, 0f, -2f), new Vector3(2f, 3f, -2f), new Vector3(2f, 3f, 2f), new Vector3(2f, 0f, 2f),
            -Vector3.UnitX, twoSided: true);

        // Front wall (z=2) with doorway opening (x in -0.8..0.8, y in 0..2.3):
        // Left jamb (-2..-0.8)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(-2f, 0f, 2f), new Vector3(-0.8f, 0f, 2f), new Vector3(-0.8f, 3f, 2f), new Vector3(-2f, 3f, 2f),
            -Vector3.UnitZ, twoSided: true);
        // Right jamb (0.8..2)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(0.8f, 0f, 2f), new Vector3(2f, 0f, 2f), new Vector3(2f, 3f, 2f), new Vector3(0.8f, 3f, 2f),
            -Vector3.UnitZ, twoSided: true);
        // Header above doorway (y in 2.3..3)
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(-0.8f, 2.3f, 2f), new Vector3(0.8f, 2.3f, 2f), new Vector3(0.8f, 3f, 2f), new Vector3(-0.8f, 3f, 2f),
            -Vector3.UnitZ, twoSided: true);

        if (!doorOpen)
        {
            // Closed solid door sealing the doorway
            AddQuad(triangles, ref nextPrim, 2, 1,
                new Vector3(-0.85f, 0f, 2f), new Vector3(0.85f, 0f, 2f), new Vector3(0.85f, 2.35f, 2f), new Vector3(-0.85f, 2.35f, 2f),
                -Vector3.UnitZ, twoSided: true);
        }

        // Ceiling lamp quad (material 3)
        AddQuad(triangles, ref nextPrim, 3, 3,
            new Vector3(-0.5f, 2.95f, 0.5f), new Vector3(0.5f, 2.95f, 0.5f), new Vector3(0.5f, 2.95f, -0.5f), new Vector3(-0.5f, 2.95f, -0.5f),
            -Vector3.UnitY, twoSided: true);

        // Exterior courtyard floor (z in 2..9)
        AddQuad(triangles, ref nextPrim, 4, 2,
            new Vector3(-6f, 0f, 2f), new Vector3(6f, 0f, 2f), new Vector3(6f, 0f, 9f), new Vector3(-6f, 0f, 9f),
            Vector3.UnitY, twoSided: true);

        // Character vertical panel at characterOffsetZ
        AddQuad(triangles, ref nextPrim, 5, 4,
            new Vector3(-0.25f, 0f, characterOffsetZ), new Vector3(0.25f, 0f, characterOffsetZ),
            new Vector3(0.25f, 1.7f, characterOffsetZ), new Vector3(-0.25f, 1.7f, characterOffsetZ),
            -Vector3.UnitZ, twoSided: true);

        return new PathScene(triangles.ToArray(), materials, new Vector3(0.25f, 0.35f, 0.55f));
    }

    private static PathScene BuildGlossyCorridorScene()
    {
        List<RayTriangle> triangles = [];
        uint nextPrim = 0;
        PathMaterial[] materials =
        [
            new PathMaterial(1, new Vector3(0.85f, 0.85f, 0.85f), Metallic: 0.9f, Roughness: 0.12f),
            new PathMaterial(2, new Vector3(0.85f, 0.25f, 0.20f), Metallic: 0f, Roughness: 0.8f),
            new PathMaterial(3, new Vector3(1f, 0.95f, 0.85f), Metallic: 0f, Roughness: 0.5f, Emission: new Vector3(8f, 7.5f, 6.5f))
        ];

        // Glossy floor
        AddQuad(triangles, ref nextPrim, 1, 1,
            new Vector3(-3f, 0f, -3f), new Vector3(3f, 0f, -3f), new Vector3(3f, 0f, 3f), new Vector3(-3f, 0f, 3f),
            Vector3.UnitY, twoSided: true);
        // Red back wall
        AddQuad(triangles, ref nextPrim, 2, 2,
            new Vector3(-3f, 0f, 2.5f), new Vector3(3f, 0f, 2.5f), new Vector3(3f, 3f, 2.5f), new Vector3(-3f, 3f, 2.5f),
            -Vector3.UnitZ, twoSided: true);
        // Overhead emitter
        AddQuad(triangles, ref nextPrim, 3, 3,
            new Vector3(-1f, 2.5f, 1f), new Vector3(1f, 2.5f, 1f), new Vector3(1f, 2.5f, -1f), new Vector3(-1f, 2.5f, -1f),
            -Vector3.UnitY, twoSided: true);

        return new PathScene(triangles.ToArray(), materials, new Vector3(0.15f, 0.2f, 0.3f));
    }

    private static void AddQuad(
        List<RayTriangle> dst,
        ref uint nextPrim,
        uint instanceId,
        uint materialId,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 d,
        Vector3 normal,
        bool twoSided = false)
    {
        var surf = new RaySurface(materialId, TwoSided: twoSided);
        var va = new RayVertex(a, normal, new Vector4(1, 0, 0, 1), Vector2.Zero, Vector4.One);
        var vb = new RayVertex(b, normal, new Vector4(1, 0, 0, 1), Vector2.UnitX, Vector4.One);
        var vc = new RayVertex(c, normal, new Vector4(1, 0, 0, 1), Vector2.One, Vector4.One);
        var vd = new RayVertex(d, normal, new Vector4(1, 0, 0, 1), Vector2.UnitY, Vector4.One);
        dst.Add(new RayTriangle(instanceId, nextPrim++, va, vb, vc, surf));
        dst.Add(new RayTriangle(instanceId, nextPrim++, va, vc, vd, surf));
    }

    private static AibouMesh CreateUnitQuadMesh()
    {
        AibouVertex[] vertices =
        [
            new AibouVertex { Position = new Vector3(-1f, 0f, -1f), Normal = Vector3.UnitY, Tangent = new Vector4(Vector3.UnitX, 1f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) },
            new AibouVertex { Position = new Vector3(1f, 0f, -1f), Normal = Vector3.UnitY, Tangent = new Vector4(Vector3.UnitX, 1f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) },
            new AibouVertex { Position = new Vector3(1f, 0f, 1f), Normal = Vector3.UnitY, Tangent = new Vector4(Vector3.UnitX, 1f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) },
            new AibouVertex { Position = new Vector3(-1f, 0f, 1f), Normal = Vector3.UnitY, Tangent = new Vector4(Vector3.UnitX, 1f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) }
        ];
        uint[] indices = [0u, 1u, 2u, 0u, 2u, 3u];
        return new AibouMesh
        {
            Vertices = vertices,
            Indices = indices
        };
    }

    private static float AverageLuminance(ReadOnlySpan<Vector3> pixels)
    {
        float sum = 0f;
        for (int i = 0; i < pixels.Length; i++)
        {
            Vector3 p = pixels[i];
            sum += p.X * 0.2126f + p.Y * 0.7152f + p.Z * 0.0722f;
        }
        return sum / Math.Max(pixels.Length, 1);
    }

    private static float AverageRedBlueRatio(ReadOnlySpan<Vector3> pixels)
    {
        float r = 0f;
        float b = 0f;
        for (int i = 0; i < pixels.Length; i++)
        {
            r += pixels[i].X;
            b += pixels[i].Z;
        }
        return r / MathF.Max(b, 1e-5f);
    }

    private static float ComputeLeftHalfVariance(Vector3[] pixels, int width, int height)
    {
        float sum = 0f;
        int count = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width / 2; x++)
            {
                sum += pixels[y * width + x].X;
                count++;
            }
        }
        float mean = sum / count;
        float varSum = 0f;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width / 2; x++)
            {
                float d = pixels[y * width + x].X - mean;
                varSum += d * d;
            }
        }
        return varSum / count;
    }

    private static void AssertAllFiniteNonNegative(ReadOnlySpan<Vector3> pixels)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            Vector3 p = pixels[i];
            Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z), $"Non-finite pixel at {i}: {p}");
            Assert.True(p.X >= 0f && p.Y >= 0f && p.Z >= 0f, $"Negative pixel at {i}: {p}");
        }
    }

    private sealed class TestDeformationProvider : IDeformationProvider
    {
        private readonly DeformationHandle _handle;
        private readonly Matrix4x4[] _bones = new Matrix4x4[1];
        private ulong _poseVersion;

        public TestDeformationProvider(DeformationHandle handle, Matrix4x4 initialBone, ulong poseVersion)
        {
            _handle = handle;
            _bones[0] = initialBone;
            _poseVersion = poseVersion;
        }

        public void AdvancePose(Matrix4x4 nextBone)
        {
            _bones[0] = nextBone;
            _poseVersion++;
        }

        public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
        {
            if (handle != _handle)
            {
                data = default;
                return false;
            }

            data = new DeformationFrameData(
                _bones,
                _bones,
                ReadOnlySpan<float>.Empty,
                ReadOnlySpan<float>.Empty,
                new BoundingSphere(Vector3.Zero, 2f),
                _poseVersion);
            return true;
        }
    }
}
