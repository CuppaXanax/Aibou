using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class PrismFidelityCertificationTests(ITestOutputHelper output)
{
    private const uint PortraitWidth = 90;
    private const uint PortraitHeight = 160;
    private const double EnvironmentRotationMinimumMad = 0.005d;
    private const float MotionChannelThreshold = 0.05f;
    private const int MotionChangedPixelMinimum = 24;
    private const int ShadowChangedPixelMinimum = 4;
    private const double TaaMaximumMotionResidualRatio = 0.45d;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void AnimatedPortrait_PhysicalKeyHdrEnvironmentAndPointShadowsRelightInLinearHdr(string backend)
    {
        using IAibouHost host = CreateHost(backend, enableTaa: false);
        PortraitRig rig = CreatePortraitRig(host);
        RendererSubsystem renderer = rig.Renderer;
        renderer.Scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(-0.65f, 0.65f, 1.2f),
            Color = Vector3.One,
            Intensity = 0f,
            Range = 5f,
            PhotometryMode = LightPhotometryMode.Physical,
            SourceRadiusMeters = 0.02f,
            CastShadows = true,
            ShadowBias = 0.002f
        };
        renderer.Scene.PointLightCount = 1;

        rig.Host.RunFrames(4);
        Half[] environmentOnly = Capture(rig);
        renderer.Scene.PointLights[0].Intensity = 100f;
        rig.Host.RunFrames(2);
        Half[] keyed = Capture(rig);
        int keyChangedPixels = PrismGpuFixture.CountChangedPixels(
            environmentOnly, keyed, MotionChannelThreshold);
        Assert.True(keyChangedPixels >= MotionChangedPixelMinimum,
            $"The physical key should relight the portrait; changed pixels={keyChangedPixels}.");

        renderer.Scene.PointLights[0].CastShadows = false;
        rig.Host.RunFrames(2);
        Half[] unshadowed = Capture(rig);
        renderer.Scene.PointLights[0].CastShadows = true;
        rig.Host.RunFrames(2);
        Half[] shadowed = Capture(rig);
        int shadowChangedPixels = PrismGpuFixture.CountChangedPixels(
            unshadowed, shadowed, MotionChannelThreshold);
        Assert.True(shadowChangedPixels >= ShadowChangedPixelMinimum,
            $"Enabling the physical point-light shadow should change at least {ShadowChangedPixelMinimum} pixels; " +
            $"got {shadowChangedPixels}.");

        renderer.Scene.EnvironmentRotationRadians = MathF.PI / 2f;
        rig.Host.RunFrames(2);
        Half[] rotatedEnvironment = Capture(rig);
        double environmentRotationMad = PrismGpuFixture.MeanAbsoluteRgbDifference(shadowed, rotatedEnvironment);
        float maximumRadiance = PrismGpuFixture.MaxRgb(rotatedEnvironment);
        Assert.True(environmentRotationMad >= EnvironmentRotationMinimumMad,
            $"Rotating the HDR environment should alter the relit portrait; RGB MAD={environmentRotationMad:F4}.");
        Assert.True(maximumRadiance > 1f,
            $"The scene-linear portrait should preserve HDR environment highlights; maximum={maximumRadiance:F3}.");

        rig.SetPortraitPose(0.16f);
        rig.Host.RunFrames(2);
        Half[] animated = Capture(rig);
        int animatedPixels = PrismGpuFixture.CountChangedPixels(
            rotatedEnvironment, animated, MotionChannelThreshold);
        Assert.True(animatedPixels >= MotionChangedPixelMinimum,
            $"The animated portrait should move measurably; changed pixels={animatedPixels}.");

        output.WriteLine(
            $"{backend} {PortraitWidth}x{PortraitHeight}: physical-key changed pixels={keyChangedPixels}, " +
            $"shadow changed pixels={shadowChangedPixels}, HDR environment rotation MAD={environmentRotationMad:F4}, " +
            $"peak scene-linear radiance={maximumRadiance:F3}, animated pixels={animatedPixels}.");
        AssertNoVulkanValidationErrors(rig.Host, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void AnimatedPortrait_TaaTracksPoseWithinCurrentFrameResidualBound(string backend)
    {
        using IAibouHost temporalHost = CreateHost(backend, enableTaa: true);
        using IAibouHost controlHost = CreateHost(backend, enableTaa: true, historyWeight: 0f);
        PortraitRig temporal = CreatePortraitRig(temporalHost);
        PortraitRig currentFrame = CreatePortraitRig(controlHost);
        ConfigureRelight(temporal);
        ConfigureRelight(currentFrame);

        Assert.Contains(temporal.Renderer.RenderGraphPasses, pass => pass.Name == "TaaPass");
        temporal.Host.RunFrames(5);
        currentFrame.Host.RunFrames(4);
        Half[] beforeControl = Capture(currentFrame);

        temporal.SetPortraitPose(0.14f);
        currentFrame.SetPortraitPose(0.14f);
        Half[] temporalCurrent = Capture(temporal);
        Half[] currentControl = Capture(currentFrame);

        double currentFrameChange = PrismGpuFixture.MeanAbsoluteRgbDifference(beforeControl, currentControl);
        double temporalResidual = PrismGpuFixture.MeanAbsoluteRgbDifference(temporalCurrent, currentControl);
        double residualRatio = temporalResidual / currentFrameChange;
        output.WriteLine(
            $"{backend} {PortraitWidth}x{PortraitHeight}: TAA portrait-motion change={currentFrameChange:F5}, " +
            $"current-frame residual={temporalResidual:F5}, residual/change={residualRatio:P1}.");

        Assert.True(currentFrameChange > 0.0001d,
            $"{backend}: portrait pose change was not measurable ({currentFrameChange:G5}).");
        Assert.True(residualRatio <= TaaMaximumMotionResidualRatio,
            $"{backend}: TAA pose residual/change ratio {residualRatio:P1} exceeds " +
            $"{TaaMaximumMotionResidualRatio:P0}.");
        AssertNoVulkanValidationErrors(temporal.Host, backend);
        AssertNoVulkanValidationErrors(currentFrame.Host, backend);
    }

    private static IAibouHost CreateHost(string backend, bool enableTaa, float historyWeight = .9f)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        return PrismGpuFixture.CreateHost(backend, PortraitWidth, PortraitHeight, options =>
        {
            options.EnableTaa = enableTaa;
            options.TaaHistoryWeight = historyWeight;
            options.TaaSharpening = 0f;
            options.MaxShadowedPointLights = 1;
            options.LocalShadowAtlasSize = 1024;
        });
    }

    private static PortraitRig CreatePortraitRig(IAibouHost host)
    {
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, PortraitWidth, PortraitHeight, distance: 2.8f);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Environment = CreatePortraitEnvironment();
        renderer.Scene.EnvironmentScale = 1f;
        renderer.Scene.Sky.IblIntensity = 0.35f;

        AssetHandle<AibouMesh> head = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.38f, rings: 16, slices: 20));
        AssetHandle<AibouMesh> eye = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.045f, rings: 8, slices: 12));
        AssetHandle<AibouMesh> wall = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.4f, 1.8f));
        AssetHandle<AibouMaterial> skin = RegisterPbr(content, "PrismFidelitySkin", new Vector4(0.44f, 0.22f, 0.13f, 1f), 0f, 0.38f);
        AssetHandle<AibouMaterial> eyeMaterial = RegisterPbr(content, "PrismFidelityEye", new Vector4(0.75f, 0.8f, 0.86f, 1f), 0.05f, 0.12f);
        AssetHandle<AibouMaterial> backdrop = RegisterPbr(content, "PrismFidelityBackdrop", new Vector4(0.12f, 0.15f, 0.2f, 1f), 0f, 0.9f);
        uint wallId = renderer.Scene.AddInstance(wall, backdrop, Matrix4x4.CreateTranslation(0f, 0f, -0.58f));
        uint headId = renderer.Scene.AddInstance(head, skin, Matrix4x4.CreateTranslation(0f, -0.02f, 0f));
        uint leftEyeId = renderer.Scene.AddInstance(eye, eyeMaterial, Matrix4x4.CreateTranslation(-0.12f, 0.09f, 0.32f));
        uint rightEyeId = renderer.Scene.AddInstance(eye, eyeMaterial, Matrix4x4.CreateTranslation(0.12f, 0.09f, 0.32f));
        return new PortraitRig(host, renderer, wallId, headId, leftEyeId, rightEyeId);
    }

    private static void ConfigureRelight(PortraitRig rig)
    {
        rig.Renderer.Scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(-0.65f, 0.65f, 1.2f),
            Color = new Vector3(1f, 0.82f, 0.66f),
            Intensity = 100f,
            Range = 5f,
            PhotometryMode = LightPhotometryMode.Physical,
            SourceRadiusMeters = 0.02f,
            CastShadows = true,
            ShadowBias = 0.002f
        };
        rig.Renderer.Scene.PointLightCount = 1;
    }

    private static AssetHandle<AibouMaterial> RegisterPbr(
        ContentManager content,
        string name,
        Vector4 baseColor,
        float metallic,
        float roughness) =>
        content.RegisterMaterial(new AibouMaterial
        {
            Name = name,
            Scalars =
            {
                [MaterialParameterNames.Metallic] = metallic,
                [MaterialParameterNames.Roughness] = roughness
            },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = baseColor
            }
        });

    private static HdrEnvironment CreatePortraitEnvironment()
    {
        const int width = 16;
        const int height = 8;
        var pixels = new Vector3[width * height];
        Array.Fill(pixels, new Vector3(0.025f));
        for (int y = 2; y <= 5; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                pixels[y * width + x] = new Vector3(24f, 12f, 6f);
                pixels[y * width + (width - 1 - x)] = new Vector3(24f, 12f, 6f);
            }
        }

        return new HdrEnvironment(width, height, pixels);
    }

    private static Half[] Capture(PortraitRig rig) =>
        PrismGpuFixture.Capture(rig.Renderer, rig.Host).ToArray();

    private static void AssertNoVulkanValidationErrors(IAibouHost host, string backend)
    {
        if (backend == "vulkan" && host.Services.GetRequiredService<IRhiDevice>() is VulkanRhiDevice device)
        {
            Assert.Equal(0, device.ValidationErrorCount);
        }
    }

    private sealed class PortraitRig(
        IAibouHost host,
        RendererSubsystem renderer,
        uint wallId,
        uint headId,
        uint leftEyeId,
        uint rightEyeId)
    {
        public IAibouHost Host { get; } = host;
        public RendererSubsystem Renderer { get; } = renderer;

        public void SetPortraitPose(float x)
        {
            Assert.True(Renderer.Scene.UpdateTransform(headId, Matrix4x4.CreateTranslation(x, -0.02f, 0f)));
            Assert.True(Renderer.Scene.UpdateTransform(leftEyeId, Matrix4x4.CreateTranslation(x - 0.12f, 0.09f, 0.32f)));
            Assert.True(Renderer.Scene.UpdateTransform(rightEyeId, Matrix4x4.CreateTranslation(x + 0.12f, 0.09f, 0.32f)));
            Assert.True(Renderer.Scene.UpdateTransform(wallId, Matrix4x4.CreateTranslation(0f, 0f, -0.58f)));
        }

    }
}
