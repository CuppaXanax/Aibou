using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class LocalShadowStudioE2ETests(ITestOutputHelper output)
{
    private const uint Size = 128;
    private readonly ITestOutputHelper _output = output;
    // Fixed acceptance bounds chosen before running these GPU probes.
    private const float ShadowedReceiverMaximumRatio = 0.35f;
    private const float FeatureChannelDelta = 0.01f;
    private const int PenumbraChangedPixelMinimum = 8;
    private const int ContactChangedPixelMinimum = 4;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void StandardRenderer_PointShadowBudgetDefaultsToDisabled(string backend)
    {
        using IAibouHost host = CreateHost(backend, maxShadowedPointLights: null);
        host.Start();

        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        Assert.Equal(0, renderer.Options.MaxShadowedPointLights);
        Assert.False(new PointLight().CastShadows);

        AddShadowScene(host, castShadows: true);
        host.RunFrames(2);
        Assert.Equal(0, renderer.LocalShadowRedraws);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void StandardRenderer_PointLightShadowsDarkenOccludedReceiver(string backend)
    {
        using IAibouHost host = CreateHost(backend, maxShadowedPointLights: 1);
        host.Start();
        ShadowScene scene = AddShadowScene(host, castShadows: false);

        host.RunFrames(2);
        Half[] unshadowed = Capture(scene.Renderer, host);
        double unshadowedReceiver = SampleLuminance(
            unshadowed, scene.Renderer.Scene.Camera, new Vector3(2.5f, 0f, 0f));

        scene.Renderer.Scene.PointLights[0].CastShadows = true;
        host.RunFrames(2);
        Half[] shadowed = Capture(scene.Renderer, host);
        double shadowedReceiver = SampleLuminance(
            shadowed, scene.Renderer.Scene.Camera, new Vector3(2.5f, 0f, 0f));

        Assert.True(unshadowedReceiver > 0.05d,
            $"The unshadowed point-light receiver should be visible; luminance was {unshadowedReceiver:F4}.");
        Assert.True(shadowedReceiver < unshadowedReceiver * ShadowedReceiverMaximumRatio,
            $"The point shadow should darken the receiver: shadowed={shadowedReceiver:F4}, unshadowed={unshadowedReceiver:F4}, " +
            $"maximum ratio={ShadowedReceiverMaximumRatio:F2}.");
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void StandardRenderer_AreaLightShadowDarkensOccludedReceiver(string backend)
    {
        using IAibouHost host = CreateHost(backend, maxShadowedPointLights: 0, maxShadowedAreaLights: 1);
        host.Start();
        ShadowScene scene = AddShadowScene(host, castShadows: false);
        AreaLight area = AreaLight.CreateRectangle(
            new Vector3(-5f, 3f, 0f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f),
            0.5f,
            0.5f,
            20f,
            1000f,
            Vector3.One,
            sampleCount: 1);
        scene.Renderer.Scene.AreaLights[0] = area;
        scene.Renderer.Scene.AreaLightCount = 1;

        host.RunFrames(2);
        Half[] unshadowed = Capture(scene.Renderer, host);
        double unshadowedReceiver = SampleLuminance(
            unshadowed, scene.Renderer.Scene.Camera, new Vector3(2.5f, 0f, 0f));

        area.CastShadows = true;
        scene.Renderer.Scene.AreaLights[0] = area;
        host.RunFrames(2);
        Half[] shadowed = Capture(scene.Renderer, host);
        double shadowedReceiver = SampleLuminance(
            shadowed, scene.Renderer.Scene.Camera, new Vector3(2.5f, 0f, 0f));

        _output.WriteLine($"Area receiver luminance: unshadowed={unshadowedReceiver:F4}, shadowed={shadowedReceiver:F4}, ratio={shadowedReceiver / unshadowedReceiver:F4}");
        Assert.Equal(1, scene.Renderer.LightingBuilder.ActiveLocalShadowCount);
        Assert.True(unshadowedReceiver > 0.05d,
            $"The unshadowed area-light receiver should be visible; luminance was {unshadowedReceiver:F4}.");
        Assert.True(shadowedReceiver < unshadowedReceiver * ShadowedReceiverMaximumRatio,
            $"The area sample shadow should occlude the receiver: shadowed={shadowedReceiver:F4}, " +
            $"unshadowed={unshadowedReceiver:F4}, maximum ratio={ShadowedReceiverMaximumRatio:F2}.");
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void StandardRenderer_BudgetedPointShadowResidencyExceedsSixteenFacesAndEvictsAfterMotion(string backend)
    {
        using IAibouHost host = CreateHost(
            backend, maxShadowedPointLights: 3, localShadowSlotBudget: 18);
        host.Start();
        ShadowScene scene = AddShadowScene(host, castShadows: true);
        scene.Renderer.Scene.CacheLocalShadows = true;
        scene.Renderer.Scene.PointLightCount = 4;
        scene.Renderer.Scene.PointLights[1] = new PointLight
        {
            Position = new Vector3(4f, 3f, 0f), Color = Vector3.One, Intensity = 10f, Range = 20f, CastShadows = true
        };
        scene.Renderer.Scene.PointLights[2] = new PointLight
        {
            Position = new Vector3(0f, 3f, 4f), Color = Vector3.One, Intensity = 10f, Range = 20f, CastShadows = true
        };
        scene.Renderer.Scene.PointLights[3] = new PointLight
        {
            Position = new Vector3(0f, 3f, 50f), Color = Vector3.One, Intensity = 1000f, Range = 20f, CastShadows = true
        };

        host.RunFrames(1);
        Assert.Equal(18, scene.Renderer.LightingBuilder.ActiveLocalShadowCount);
        Assert.Equal(5, scene.Renderer.LightingBuilder.LocalShadowGridSize);
        Assert.True(scene.Renderer.LightingBuilder.LocalLightStaging[3].SpotAngles.Z < 0f);
        int redrawsBeforeMotion = scene.Renderer.LocalShadowRedraws;

        scene.Renderer.Scene.PointLights[3].Position = new Vector3(0f, 3f, 0f);
        host.RunFrames(1);

        Assert.Equal(18, scene.Renderer.LightingBuilder.ActiveLocalShadowCount);
        _output.WriteLine($"Budgeted residency: {scene.Renderer.LightingBuilder.ActiveLocalShadowCount} faces on a {scene.Renderer.LightingBuilder.LocalShadowGridSize}x{scene.Renderer.LightingBuilder.LocalShadowGridSize} grid; evictions/redraws={scene.Renderer.LocalShadowRedraws - redrawsBeforeMotion}");
        Assert.True(scene.Renderer.LightingBuilder.LocalLightStaging[3].SpotAngles.Z >= 0f,
            "The moved high-priority point light should become resident.");
        Assert.True(scene.Renderer.LightingBuilder.LocalLightStaging[1].SpotAngles.Z < 0f ||
                    scene.Renderer.LightingBuilder.LocalLightStaging[2].SpotAngles.Z < 0f,
            "Entering the full shadow budget should evict a lower-priority light.");
        Assert.True(scene.Renderer.LocalShadowRedraws > redrawsBeforeMotion,
            "Motion and residency eviction should redraw the native atlas.");
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void StandardRenderer_PenumbraAndContactShadowsRespondOnlyWhenEnabled(string backend)
    {
        using IAibouHost host = CreateHost(backend, maxShadowedPointLights: 1);
        host.Start();
        ShadowScene scene = AddShadowScene(host, castShadows: true);
        scene.Renderer.Scene.CacheLocalShadows = false;

        host.RunFrames(2);
        Half[] hardShadow = Capture(scene.Renderer, host);

        scene.Renderer.Scene.ShadowSoftnessTexels = 8f;
        host.RunFrames(2);
        Half[] softShadow = Capture(scene.Renderer, host);

        scene.Renderer.Scene.ShadowSoftnessTexels = 0f;
        scene.Renderer.Scene.EnableContactShadows = true;
        host.RunFrames(2);
        Half[] contactShadow = Capture(scene.Renderer, host);

        int penumbraChangedPixels = PrismGpuFixture.CountChangedPixels(
            hardShadow, softShadow, FeatureChannelDelta);
        int contactChangedPixels = PrismGpuFixture.CountChangedPixels(
            hardShadow, contactShadow, FeatureChannelDelta);

        Assert.True(penumbraChangedPixels >= PenumbraChangedPixelMinimum,
            $"Opt-in penumbra should alter at least {PenumbraChangedPixelMinimum} pixels; got {penumbraChangedPixels}.");
        Assert.True(contactChangedPixels >= ContactChangedPixelMinimum,
            $"Opt-in contact shadows should alter at least {ContactChangedPixelMinimum} pixels; got {contactChangedPixels}.");
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void StandardRenderer_LocalShadowCacheHitsAndInvalidatesForOccluderAndLightMotion(string backend)
    {
        using IAibouHost host = CreateHost(backend, maxShadowedPointLights: 1);
        host.Start();
        ShadowScene scene = AddShadowScene(host, castShadows: true);
        scene.Renderer.Scene.CacheLocalShadows = true;

        host.RunFrames(1);
        int firstFrameRedraws = scene.Renderer.LocalShadowRedraws;
        Assert.True(firstFrameRedraws > 0, "The initial point-shadow frame should draw a local shadow map.");

        host.RunFrames(2);
        Assert.True(scene.Renderer.LocalShadowCacheHits > 0,
            "Unchanged point-light and occluder data should produce local-shadow cache hits.");
        Assert.Equal(firstFrameRedraws, scene.Renderer.LocalShadowRedraws);
        Vector3 receiver = new(2.5f, 0f, 0f);
        double cached = SampleLuminance(Capture(scene.Renderer, host), scene.Renderer.Scene.Camera, receiver);

        Assert.True(scene.Renderer.Scene.UpdateTransform(
            scene.OccluderInstanceId,
            Matrix4x4.CreateTranslation(0f, 0.75f, 3f)));
        host.RunFrames(1);
        int redrawsAfterOccluderMotion = scene.Renderer.LocalShadowRedraws;
        Assert.True(redrawsAfterOccluderMotion > firstFrameRedraws,
            "Moving an occluder should invalidate and redraw the point shadow.");
        double cleared = SampleLuminance(Capture(scene.Renderer, host), scene.Renderer.Scene.Camera, receiver);
        Assert.True(cleared > 0.05d && cached < cleared * ShadowedReceiverMaximumRatio,
            $"Moving the caster should expose the cached receiver: cached={cached:F4}, cleared={cleared:F4}.");

        scene.Renderer.Scene.PointLights[0].Position += new Vector3(0.25f, 0f, 0f);
        host.RunFrames(1);
        Assert.True(scene.Renderer.LocalShadowRedraws > redrawsAfterOccluderMotion,
            "Moving a point light should invalidate and redraw its local shadow.");
    }

    private static IAibouHost CreateHost(
        string backend,
        int? maxShadowedPointLights,
        int? maxShadowedAreaLights = null,
        int? localShadowSlotBudget = null)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        AibouHostBuilder builder = AibouHostBuilder.Create();
        if (backend == "d3d12")
        {
            builder.UseD3D12RHI(options =>
            {
                options.InitialWidth = Size;
                options.InitialHeight = Size;
            });
        }
        else if (backend == "vulkan")
        {
            builder.UseVulkanRHI(options =>
            {
                options.InitialWidth = Size;
                options.InitialHeight = Size;
                options.EnableValidation = true;
            });
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unknown GPU backend.");
        }

        return builder
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Size;
                options.Height = Size;
                options.EnableTemporalJitter = false;
                options.EnableTaa = false;
                // Use zero-intensity SH rather than the fixed ambient gradient used when sky is disabled.
                options.EnableSky = true;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = true;
                options.MaxShadowedSpotLights = 0;
                options.LocalShadowAtlasSize = 1024;
                if (maxShadowedPointLights.HasValue)
                {
                    options.MaxShadowedPointLights = maxShadowedPointLights.Value;
                }
                if (maxShadowedAreaLights.HasValue)
                {
                    options.MaxShadowedAreaLights = maxShadowedAreaLights.Value;
                }
                if (localShadowSlotBudget.HasValue)
                {
                    options.LocalShadowSlotBudget = localShadowSlotBudget.Value;
                }
            })
            .Build();
    }

    private static ShadowScene AddShadowScene(IAibouHost host, bool castShadows)
    {
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();

        CameraState camera = new()
        {
            Position = new Vector3(0f, 12f, 0.01f),
            Target = Vector3.Zero,
            Up = -Vector3.UnitZ,
            FovYRadians = MathF.PI / 3f,
            NearPlane = 0.5f,
            FarPlane = 100f,
            ViewportWidth = Size,
            ViewportHeight = Size
        };
        camera.UpdateMatrices(0, enableJitter: false);
        renderer.Scene.Camera = camera;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitY,
            Color = Vector3.Zero,
            Intensity = 0f,
            CastsShadows = false
        };

        AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "LocalShadowStudioMatte",
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = Vector4.One
            },
            Scalars =
            {
                [MaterialParameterNames.Metallic] = 0f,
                [MaterialParameterNames.Roughness] = 0.9f
            }
        });
        renderer.Scene.AddInstance(
            content.RegisterMesh(LightingTestMeshes.CreatePlane(30f, 30f)),
            material,
            Matrix4x4.Identity);
        uint occluder = renderer.Scene.AddInstance(
            content.RegisterMesh(LightingTestMeshes.CreateBox(1.5f, 1.5f, 1.5f)),
            material,
            Matrix4x4.CreateTranslation(0f, 0.75f, 0f));

        renderer.Scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(-5f, 3f, 0f),
            Color = Vector3.One,
            Intensity = 60f,
            Range = 20f,
            CastShadows = castShadows,
            ShadowBias = 0.002f
        };
        renderer.Scene.PointLightCount = 1;

        return new ShadowScene(renderer, occluder);
    }

    private static Half[] Capture(RendererSubsystem renderer, IAibouHost host) =>
        PrismGpuFixture.Capture(renderer, host).ToArray();

    private static double SampleLuminance(ReadOnlySpan<Half> rgba, in CameraState camera, Vector3 worldPosition)
    {
        Vector4 clip = Vector4.Transform(new Vector4(worldPosition, 1f), camera.ViewProjectionMatrix);
        float ndcX = clip.X / clip.W;
        float ndcY = clip.Y / clip.W;
        int centerX = Math.Clamp((int)MathF.Round((ndcX * 0.5f + 0.5f) * (Size - 1)), 0, (int)Size - 1);
        int centerY = Math.Clamp((int)MathF.Round((0.5f - ndcY * 0.5f) * (Size - 1)), 0, (int)Size - 1);
        double sum = 0d;
        int samples = 0;
        for (int y = centerY - 1; y <= centerY + 1; y++)
        {
            for (int x = centerX - 1; x <= centerX + 1; x++)
            {
                int offset = (y * (int)Size + x) * 4;
                sum += 0.2126d * (float)rgba[offset]
                    + 0.7152d * (float)rgba[offset + 1]
                    + 0.0722d * (float)rgba[offset + 2];
                samples++;
            }
        }

        return sum / samples;
    }

    private sealed record ShadowScene(RendererSubsystem Renderer, uint OccluderInstanceId);
}
