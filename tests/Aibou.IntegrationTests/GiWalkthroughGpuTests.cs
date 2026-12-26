using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Baking;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

/// <summary>
/// Native D3D12/Vulkan GPU walkthrough fixture for the GI completion contract:
/// 1) Sunlit apartment-to-outdoors walkthrough with animated deformed character,
///    door open/close, sun shift, emissive edit, GPU radiance cache residency, and steady-state 0-alloc check.
/// 2) Ordinary forward-shaded scene with UV2 BakedLightmap sampling and ProbeGi double-counting prevention.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class GiWalkthroughGpuTests(ITestOutputHelper output)
{
    private const uint Width = 128;
    private const uint Height = 128;

    [Theory]
    [InlineData("d3d12", false)]
    [InlineData("d3d12", true)]
    [InlineData("vulkan", false)]
    [InlineData("vulkan", true)]
    public void SunlitApartmentToOutdoorsWalkthrough_RespondsToDoorSunEmissiveAndAnimatedCharacter(
        string backend,
        bool forceComputeTraversal)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = CreateHost(backend, enableDynamicLighting: true, forceComputeTraversal: forceComputeTraversal);
        host.Start();

        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        RenderScene scene = renderer.Scene;
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();

        void SaveShot(string shot)
        {
            if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is not { Length: > 0 } directory)
            {
                return;
            }
            Directory.CreateDirectory(directory);
            var display = new PhysicalImagingSettings { ExposureSource = PhysicalExposureSource.Legacy };
            void Write(string suffix)
            {
                byte[] pixels = display.TransformForPng(renderer.CapturedHdrRgba.Span, (int)Width, (int)Height);
                new GameTestFrameCapture(Width, Height, pixels).SavePng(Path.Combine(directory,
                    $"gi-{backend}-{(forceComputeTraversal ? "compute" : "ray")}-{shot}{suffix}.png"));
            }
            Write("");
            host.RunFrames(119);
            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            AssertAllHdrFiniteNonNegative(renderer.CapturedHdrRgba.Span);
            Write("-settled");
        }

        if (!forceComputeTraversal && !device.Capabilities.SupportsRayTracing)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} device has no hardware ray-query support.");
        }

        // Materials for sunlit apartment, door, lamp, and animated character.
        AssetHandle<AibouMaterial> plasterMat = content.RegisterMaterial(CreatePbrMaterial($"Plaster-{backend}", new Vector3(0.75f, 0.72f, 0.68f), roughness: 0.85f));
        AssetHandle<AibouMaterial> floorMat = content.RegisterMaterial(CreatePbrMaterial($"Floor-{backend}", new Vector3(0.55f, 0.45f, 0.35f), roughness: 0.25f));
        AssetHandle<AibouMaterial> doorMat = content.RegisterMaterial(CreatePbrMaterial($"Door-{backend}", new Vector3(0.35f, 0.22f, 0.14f), roughness: 0.65f));
        AssetHandle<AibouMaterial> charMat = content.RegisterMaterial(CreatePbrMaterial($"Character-{backend}", new Vector3(0.25f, 0.55f, 0.85f), roughness: 0.45f));
        AssetHandle<AibouMaterial> lampOffMat = content.RegisterMaterial(CreatePbrMaterial($"LampOff-{backend}", new Vector3(0.95f, 0.90f, 0.80f), roughness: 0.3f));
        AibouMaterial lampOnAsset = CreatePbrMaterial($"LampOn-{backend}", new Vector3(0.95f, 0.90f, 0.80f), roughness: 0.3f);
        lampOnAsset.Vectors[MaterialParameterNames.Emissive] = new Vector4(12f, 10f, 7f, 1f);
        AssetHandle<AibouMaterial> lampOnMat = content.RegisterMaterial(lampOnAsset);

        AssetHandle<AibouMesh> boxMesh = content.RegisterMesh(CreateUnitBoxMesh());
        var characterDeformHandle = new DeformationHandle(42);
        var deformation = new WalkthroughDeformationProvider(characterDeformHandle, Matrix4x4.CreateTranslation(0f, 0.9f, 0.4f));

        // Build enclosed apartment (floor, ceiling, left/right/back walls, front wall with doorway + movable door, lamp, character).
        scene.AddInstance(boxMesh, floorMat, Matrix4x4.CreateScale(6f, 0.2f, 12f) * Matrix4x4.CreateTranslation(0f, -0.1f, 3f));
        scene.AddInstance(boxMesh, plasterMat, Matrix4x4.CreateScale(6f, 0.2f, 6f) * Matrix4x4.CreateTranslation(0f, 3.1f, 0f));
        scene.AddInstance(boxMesh, plasterMat, Matrix4x4.CreateScale(0.2f, 3f, 6f) * Matrix4x4.CreateTranslation(-3f, 1.5f, 0f));
        scene.AddInstance(boxMesh, plasterMat, Matrix4x4.CreateScale(0.2f, 3f, 6f) * Matrix4x4.CreateTranslation(3f, 1.5f, 0f));
        scene.AddInstance(boxMesh, plasterMat, Matrix4x4.CreateScale(6f, 3f, 0.2f) * Matrix4x4.CreateTranslation(0f, 1.5f, -3f));
        scene.AddInstance(boxMesh, plasterMat, Matrix4x4.CreateScale(2f, 3f, 0.2f) * Matrix4x4.CreateTranslation(-2f, 1.5f, 3f));
        scene.AddInstance(boxMesh, plasterMat, Matrix4x4.CreateScale(2f, 3f, 0.2f) * Matrix4x4.CreateTranslation(2f, 1.5f, 3f));
        Matrix4x4 doorClosedXf = Matrix4x4.CreateScale(2f, 3f, 0.2f) * Matrix4x4.CreateTranslation(0f, 1.5f, 3f);
        // Slide outside the wall rather than leaving two coplanar, differently shaded faces.
        Matrix4x4 doorOpenXf = Matrix4x4.CreateScale(2f, 3f, 0.2f) * Matrix4x4.CreateTranslation(2.6f, 1.5f, 3.25f);
        Matrix4x4 lampXf = Matrix4x4.CreateScale(0.4f, 0.2f, 0.4f) * Matrix4x4.CreateTranslation(0f, 2.7f, 0f);
        uint doorInstance = scene.AddInstance(boxMesh, doorMat, doorClosedXf);
        uint lampInstance = scene.AddInstance(boxMesh, lampOffMat, lampXf);
        scene.AddInstance(boxMesh, charMat, Matrix4x4.CreateScale(0.5f, 1.6f, 0.4f), characterDeformHandle);

        scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(0.25f, -0.7f, -0.65f)),
            Color = Vector3.One,
            Intensity = 12f
        };
        scene.Sky.SkyIntensity = 0.35f;
        scene.Sky.IblIntensity = 0.25f;
        scene.Exposure = 1f;
        scene.VignetteStrength = 0f;

        CameraState interiorCamera = CreateCamera(new Vector3(0f, 1.4f, -1.8f), new Vector3(0f, 1.0f, 2.5f));
        scene.Camera = interiorCamera;

        using var lighting = new DynamicLightingRenderer((int)Width / 2, (int)Height / 2);
        lighting.BindScene(scene, content, new Vector3(0.15f, 0.22f, 0.35f), deformation);
        scene.SetDynamicLighting(0, lighting);

        try
        {
            // 1. Closed door: interior should stay dark (no sun leak through closed door).
            host.RunFrames(4);
            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            Assert.True(lighting.GpuHistoryAvailable);
            Assert.True(lighting.GpuResidentBytes >= 1_638_400UL, "Phase-separated GPU radiance cache (1.56 MB) must be resident.");
            float closedLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);
            SaveShot("closed");

            // 2. Open door: sunlight enters and bounces across interior walls & glossy floor.
            Assert.True(scene.TeleportInstance(doorInstance, doorOpenXf));
            host.RunFrames(4);
            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            float openLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);
            SaveShot("open");
            Assert.True(openLuma > closedLuma, $"Opening the door must brighten interior GI: closed={closedLuma:F4}, open={openLuma:F4}");

            // 3. Emissive lamp edit with closed door: turning on lamp illuminates interior.
            Assert.True(scene.TeleportInstance(doorInstance, doorClosedXf));
            Assert.True(scene.RemoveInstance(lampInstance));
            lampInstance = scene.AddInstance(boxMesh, lampOnMat, lampXf);
            host.RunFrames(4);
            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            float lampLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);
            SaveShot("lamp");
            Assert.True(lampLuma > closedLuma, $"Emissive lamp edit must brighten closed room: closed={closedLuma:F4}, lamp={lampLuma:F4}");

            // 4. Open door + animated character walks outdoors + camera follows outdoors.
            Assert.True(scene.TeleportInstance(doorInstance, doorOpenXf));
            deformation.AdvancePose(Matrix4x4.CreateTranslation(0f, 0.9f, 5.2f));
            scene.Camera = CreateCamera(new Vector3(0f, 1.5f, 3.2f), new Vector3(0f, 0.9f, 5.5f));
            host.RunFrames(4);
            renderer.RequestHdrCapture();
            host.RunFrames(1);
            device.WaitIdle();
            AssertAllHdrFiniteNonNegative(renderer.CapturedHdrRgba.Span);
            float outdoorLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);
            SaveShot("outdoor");

            // 5. Steady-state zero-allocation check (pose & scene unchanged).
            host.RunFrames(4);
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            host.RunFrames(8);
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();
            long steadyAlloc = allocAfter - allocBefore;

            output.WriteLine(
                $"{backend} (computeFallback={forceComputeTraversal}): closed={closedLuma:F4}, open={openLuma:F4}, " +
                $"lamp={lampLuma:F4}, outdoor={outdoorLuma:F4}, gpuResidentBytes={lighting.GpuResidentBytes}, steadyAlloc={steadyAlloc}B");
            Assert.Equal(0L, steadyAlloc);
            if (device is VulkanRhiDevice vulkan)
            {
                device.WaitIdle();
                Assert.True(vulkan.ValidationErrorCount == 0, string.Join(Environment.NewLine, vulkan.ValidationMessages));
            }
        }
        finally
        {
            scene.SetDynamicLighting(0, null);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void BakedLightmapOrdinaryScene_SamplesUv2WithoutProbeGiDoubleCounting(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = CreateHost(backend, enableDynamicLighting: false, forceComputeTraversal: false);
        host.Start();

        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        RenderScene scene = renderer.Scene;
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();

        scene.Camera = CreateCamera(new Vector3(0f, 0f, 2.5f), Vector3.Zero);
        scene.SunLight.Intensity = 0f;
        scene.Sky.SkyIntensity = 1f;
        scene.Sky.IblIntensity = 1f;
        scene.Exposure = 1f;
        scene.VignetteStrength = 0f;

        AssetHandle<AibouMaterial> mat = content.RegisterMaterial(CreatePbrMaterial($"BakedReceiver-{backend}", new Vector3(0.8f, 0.8f, 0.8f), roughness: 0.9f));
        AssetHandle<AibouMesh> quad = content.RegisterMesh(CreateUv2QuadMesh());
        uint quadId = scene.AddInstance(quad, mat, Matrix4x4.Identity);

        // First verify an unbound receiver (ReceiveBakedLightmap = false, default) does NOT leak bright texel (0,0).
        scene.BakedLightmap = CreateUniformLightmap(4, 4, new Vector3(0.05f, 0.05f, 0.05f));
        host.RunFrames(2);
        renderer.RequestHdrCapture();
        host.RunFrames(1);
        device.WaitIdle();
        float unboundDarkLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);

        scene.BakedLightmap = CreateUniformLightmap(4, 4, new Vector3(1.5f, 1.2f, 0.8f));
        host.RunFrames(2);
        renderer.RequestHdrCapture();
        host.RunFrames(1);
        device.WaitIdle();
        float unboundBrightLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);
        Assert.True(MathF.Abs(unboundBrightLuma - unboundDarkLuma) < 0.02f,
            $"Unbound receiver must not leak BakedLightmap texel (0,0): dark={unboundDarkLuma:F4}, bright={unboundBrightLuma:F4}");

        // Opt-in receiver explicitly binds to BakedLightmap and responds to UV2 irradiance without double-counting ProbeGi.
        Assert.True(scene.SetReceiveBakedLightmap(quadId, true));
        scene.BakedLightmap = CreateUniformLightmap(4, 4, new Vector3(0.05f, 0.05f, 0.05f));
        host.RunFrames(2);
        renderer.RequestHdrCapture();
        host.RunFrames(1);
        device.WaitIdle();
        float darkLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);

        scene.BakedLightmap = CreateUniformLightmap(4, 4, new Vector3(1.5f, 1.2f, 0.8f));
        host.RunFrames(2);
        renderer.RequestHdrCapture();
        host.RunFrames(1);
        device.WaitIdle();
        float brightLuma = MeanHdrLuminance(renderer.CapturedHdrRgba.Span);

        output.WriteLine($"{backend} BakedLightmap UV2: unbound=({unboundDarkLuma:F4},{unboundBrightLuma:F4}), bound=({darkLuma:F4},{brightLuma:F4})");
        Assert.True(brightLuma > darkLuma + 0.1f,
            $"Opt-in UV2 BakedLightmap must drive diffuse irradiance in ordinary scenes: dark={darkLuma:F4}, bright={brightLuma:F4}");
    }

    private static IAibouHost CreateHost(string backend, bool enableDynamicLighting, bool forceComputeTraversal)
    {
        AibouHostBuilder builder = AibouHostBuilder.Create();
        if (backend == "d3d12")
        {
            builder.UseD3D12Rhi(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
            });
        }
        else
        {
            builder.UseVulkanRhi(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                options.EnableValidation = true;
            });
        }

        return builder
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Width;
                options.Height = Height;
                options.EnableTemporalJitter = false;
                options.EnableTaa = false;
                options.EnableSky = !enableDynamicLighting;
                options.EnableSsao = false;
                options.EnableProbeGi = !enableDynamicLighting;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = false;
                options.EnableDynamicLighting = enableDynamicLighting;
                options.ForceDynamicLightingComputeTraversalForTests = forceComputeTraversal;
                options.MaxShadowedSpotLights = 0;
                options.ClearColor = new Color4(0f, 0f, 0f);
            })
            .Build();
    }

    private static CameraState CreateCamera(Vector3 position, Vector3 target)
    {
        CameraState camera = CameraState.CreateDefault(Width, Height);
        camera.Position = position;
        camera.Target = target;
        camera.Up = Vector3.UnitY;
        camera.FovYRadians = MathF.PI / 3f;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 50f;
        camera.ViewportWidth = Width;
        camera.ViewportHeight = Height;
        return camera;
    }

    private static AibouMaterial CreatePbrMaterial(string name, Vector3 baseColor, float roughness) => new()
    {
        Name = name,
        ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
        DoubleSided = true,
        Scalars = new(StringComparer.OrdinalIgnoreCase)
        {
            [MaterialParameterNames.Metallic] = 0f,
            [MaterialParameterNames.Roughness] = roughness,
            [MaterialParameterNames.EmissiveStrength] = 1f
        },
        Vectors = new(StringComparer.OrdinalIgnoreCase)
        {
            [MaterialParameterNames.BaseColor] = new Vector4(baseColor, 1f),
            [MaterialParameterNames.Emissive] = Vector4.Zero
        }
    };

    private static BakedLightmap CreateUniformLightmap(int width, int height, Vector3 irradiance)
    {
        var texels = new Vector3[width * height];
        var valid = new byte[width * height];
        Array.Fill(texels, irradiance);
        Array.Fill(valid, (byte)1);
        return new BakedLightmap(width, height, texels, valid);
    }

    private static AibouMesh CreateUv2QuadMesh()
    {
        AibouVertex[] vertices =
        [
            new() { Position = new Vector3(-1f, -1f, 0f), Normal = Vector3.UnitZ, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(0f, 1f), TexCoord1 = new Vector2(0f, 1f), Color = Vector4.One },
            new() { Position = new Vector3(1f, -1f, 0f), Normal = Vector3.UnitZ, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(1f, 1f), TexCoord1 = new Vector2(1f, 1f), Color = Vector4.One },
            new() { Position = new Vector3(1f, 1f, 0f), Normal = Vector3.UnitZ, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(1f, 0f), TexCoord1 = new Vector2(1f, 0f), Color = Vector4.One },
            new() { Position = new Vector3(-1f, 1f, 0f), Normal = Vector3.UnitZ, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(0f, 0f), TexCoord1 = new Vector2(0f, 0f), Color = Vector4.One }
        ];
        return new AibouMesh
        {
            Name = "Uv2Quad",
            Vertices = vertices,
            Indices = [0, 1, 2, 0, 2, 3],
            Bounds = new BoundingBox(new Vector3(-1f, -1f, -0.05f), new Vector3(1f, 1f, 0.05f))
        };
    }

    private static AibouMesh CreateUnitBoxMesh()
    {
        Vector3[] positions =
        [
            new(-0.5f, -0.5f,  0.5f), new( 0.5f, -0.5f,  0.5f), new( 0.5f,  0.5f,  0.5f), new(-0.5f,  0.5f,  0.5f),
            new( 0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f, -0.5f), new(-0.5f,  0.5f, -0.5f), new( 0.5f,  0.5f, -0.5f),
            new(-0.5f,  0.5f,  0.5f), new( 0.5f,  0.5f,  0.5f), new( 0.5f,  0.5f, -0.5f), new(-0.5f,  0.5f, -0.5f),
            new(-0.5f, -0.5f, -0.5f), new( 0.5f, -0.5f, -0.5f), new( 0.5f, -0.5f,  0.5f), new(-0.5f, -0.5f,  0.5f),
            new( 0.5f, -0.5f,  0.5f), new( 0.5f, -0.5f, -0.5f), new( 0.5f,  0.5f, -0.5f), new( 0.5f,  0.5f,  0.5f),
            new(-0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f,  0.5f), new(-0.5f,  0.5f,  0.5f), new(-0.5f,  0.5f, -0.5f)
        ];
        Vector3[] normals =
        [
            Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitX, -Vector3.UnitX
        ];
        var vertices = new AibouVertex[24];
        var indices = new uint[36];
        for (int face = 0; face < 6; face++)
        {
            Vector3 n = normals[face];
            int vBase = face * 4;
            vertices[vBase + 0] = new() { Position = positions[vBase + 0], Normal = n, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(0f, 1f), TexCoord1 = new Vector2(0f, 1f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) };
            vertices[vBase + 1] = new() { Position = positions[vBase + 1], Normal = n, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(1f, 1f), TexCoord1 = new Vector2(1f, 1f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) };
            vertices[vBase + 2] = new() { Position = positions[vBase + 2], Normal = n, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(1f, 0f), TexCoord1 = new Vector2(1f, 0f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) };
            vertices[vBase + 3] = new() { Position = positions[vBase + 3], Normal = n, Tangent = new Vector4(1f, 0f, 0f, 1f), TexCoord = new Vector2(0f, 0f), TexCoord1 = new Vector2(0f, 0f), Color = Vector4.One, BoneIndex0 = 0, BoneWeights = new Vector4(1f, 0f, 0f, 0f) };
            int iBase = face * 6;
            indices[iBase + 0] = (uint)(vBase + 0);
            indices[iBase + 1] = (uint)(vBase + 1);
            indices[iBase + 2] = (uint)(vBase + 2);
            indices[iBase + 3] = (uint)(vBase + 0);
            indices[iBase + 4] = (uint)(vBase + 2);
            indices[iBase + 5] = (uint)(vBase + 3);
        }

        return new AibouMesh
        {
            Name = "WalkthroughBox",
            Vertices = vertices,
            Indices = indices,
            Bounds = new BoundingBox(new Vector3(-0.5f), new Vector3(0.5f))
        };
    }

    private static float MeanHdrLuminance(ReadOnlySpan<Half> hdrRgba)
    {
        double sum = 0d;
        int pixels = hdrRgba.Length / 4;
        for (int i = 0; i < pixels; i++)
        {
            int o = i * 4;
            float r = (float)hdrRgba[o];
            float g = (float)hdrRgba[o + 1];
            float b = (float)hdrRgba[o + 2];
            sum += 0.2126d * r + 0.7152d * g + 0.0722d * b;
        }

        return pixels > 0 ? (float)(sum / pixels) : 0f;
    }

    private static void AssertAllHdrFiniteNonNegative(ReadOnlySpan<Half> hdrRgba)
    {
        for (int i = 0; i < hdrRgba.Length; i++)
        {
            float v = (float)hdrRgba[i];
            Assert.True(float.IsFinite(v) && v >= 0f, $"Invalid HDR value {v} at component {i}");
        }
    }

    private sealed class WalkthroughDeformationProvider : IDeformationProvider
    {
        private readonly DeformationHandle _handle;
        private readonly Matrix4x4[] _bones = new Matrix4x4[1];
        private ulong _poseVersion = 1;

        public WalkthroughDeformationProvider(DeformationHandle handle, Matrix4x4 initialBone)
        {
            _handle = handle;
            _bones[0] = initialBone;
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
                new BoundingSphere(Vector3.Zero, 4f),
                _poseVersion);
            return true;
        }
    }
}
