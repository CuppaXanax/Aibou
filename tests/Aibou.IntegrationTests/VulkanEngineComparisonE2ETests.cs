using System.Numerics;
using Aibou.Animation;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class VulkanEngineComparisonE2ETests
{
    private const uint Size = 192;

    [Fact]
    public void AnimatedMToonNprFixture_MovesAndRestoresOnVulkan()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using IAibouHost host = AibouHostBuilder.Create()
            .UseVulkanRHI(options =>
            {
                options.InitialWidth = Size * 2;
                options.InitialHeight = Size * 2;
                options.EnableValidation = true;
            })
            .AddContentSystem()
            .AddAnimationSystem(maxInstances: 4)
            .AddStandard3DRenderer(options =>
            {
                options.Width = Size * 2;
                options.Height = Size * 2;
                options.ShadowMapSize = 1024;
                options.ShadowDistance = 3f;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableTaa = false;
                options.EnableTemporalJitter = false;
                options.EnableMotionBlur = false;
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var animation = host.Services.GetRequiredService<AnimationSubsystem>();
        var device = Assert.IsType<VulkanRHIDevice>(host.Services.GetRequiredService<IRHIDevice>());
        MaterialRegistry materials = renderer.Materials
            ?? throw new InvalidOperationException("Renderer has no material registry.");

        DeformationHandle pose = animation.CreateInstance(content.RegisterSkeleton(NprGoldenFixture.CreateSkeleton()));
        Vector3 ink = new(0.10f, 0.06f, 0.08f);
        AddPart(NprGoldenFixture.CreateFace(), NprGoldenFixture.CreateMaterial(
            "VulkanFace", new Vector3(1f, 0.86f, 0.78f), new Vector3(0.93f, 0.70f, 0.68f), 0.0008f, 1f, ink));
        AddPart(NprGoldenFixture.CreateHair(), NprGoldenFixture.CreateMaterial(
            "VulkanHair", new Vector3(0.30f, 0.34f, 0.62f), new Vector3(0.62f, 0.62f, 0.86f), 0.0015f, 1.25f, ink));
        AddPart(NprGoldenFixture.CreateEyes(), NprGoldenFixture.CreateMaterial(
            "VulkanEyes", new Vector3(0.16f, 0.09f, 0.12f), Vector3.One, 0f, 1.25f, ink));

        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.Exposure = 1f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.PointLightCount = 0;
        renderer.Scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.45f, -0.50f, -0.74f));
        renderer.Scene.SunLight.Color = Vector3.One;
        renderer.Scene.SunLight.Intensity = MathF.PI;
        renderer.Scene.Camera.FovYRadians = 30f * MathF.PI / 180f;
        renderer.Scene.Camera.Target = NprGoldenFixture.FaceCenter + new Vector3(0f, 0.005f, 0f);
        renderer.Scene.Camera.Position = renderer.Scene.Camera.Target + new Vector3(0.10f, 0.02f, 0.62f);

        GameTestFrameCapture rest = Capture();
        animation.SetJointLocalOverride(
            pose, NprGoldenFixture.HeadJoint, NprGoldenFixture.HeadPose(yaw: 0.55f, pitch: 0.12f));
        GameTestFrameCapture turned = Capture();
        animation.ClearJointLocalOverrides(pose);
        GameTestFrameCapture restAgain = Capture();

        GameTestVisualCapture.AssertFrameNotBlank(rest, minDistinctColors: 24, label: "Vulkan MToon rest");
        GameTestVisualCapture.AssertVisualChange(rest, turned, minMeanRgbDiff: 2f, label: "Vulkan MToon head turn");
        GameTestImageDifference repeat = GameTestImageComparison.Compare(rest, restAgain);
        Assert.True(repeat.RootMeanSquareError <= 0.25 && repeat.StructuralSimilarity >= 0.999,
            $"Restoring the head pose should reproduce the Vulkan image (RMSE ≤ 0.25, SSIM ≥ 0.999): {repeat}.");
        Assert.Equal(0, device.ValidationErrorCount);

        void AddPart(AibouMesh mesh, AibouMaterial material)
        {
            AssetHandle<AibouMaterial> handle = content.RegisterMaterial(material);
            MaterialInstance instance = materials.Resolve(handle, material);
            instance.ThresholdShadows = true;
            instance.ToonLocalLights = true;
            renderer.Scene.AddInstance(content.RegisterMesh(mesh), handle, Matrix4x4.Identity, deformation: pose);
        }

        GameTestFrameCapture Capture()
        {
            host.RunFrames(4);
            byte[] pixels = new byte[Size * 2 * Size * 2 * 4];
            Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out uint width, out uint height));
            Assert.Equal(Size * 2, width);
            Assert.Equal(Size * 2, height);
            return GameTestSupersampleResolver.Downsample(new GameTestFrameCapture(width, height, pixels), 2);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingCutoutSurface_UpdatesColorAndDepthCoverageOnVulkan(bool enableDepthPrePass)
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using IAibouHost host = AibouHostBuilder.Create()
            .UseVulkanRHI(options =>
            {
                options.InitialWidth = Size;
                options.InitialHeight = Size;
                options.EnableValidation = true;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Size;
                options.Height = Size;
                options.ShadowMapSize = 128;
                options.EnableDepthPrePass = enableDepthPrePass;
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableMotionBlur = false;
            })
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = Assert.IsType<VulkanRHIDevice>(host.Services.GetRequiredService<IRHIDevice>());
        renderer.Materials!.RegisterSurface(WaveCutoutShader.Surface, WaveCutoutShader.Module);
        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 5f), Vector3.Zero);
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.OutputEncoding = OutputEncoding.Passthrough;
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        var cutout = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VulkanMovingCutout",
            ShaderSurfaceContractId = WaveCutoutShader.Surface.ContractAssetId,
            ShaderSurfaceId = WaveCutoutShader.Surface.SurfaceId,
            AlphaCutoff = 0.5f,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.2f, 0.1f, 1f) }
        });
        var backing = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VulkanCutoutBacking",
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.05f, 0.15f, 0.9f, 1f) }
        });
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(2.4f, 1.5f)),
            backing,
            Matrix4x4.CreateTranslation(0f, 0f, -0.2f));
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(2.4f, 1.5f)),
            cutout,
            Matrix4x4.Identity);

        host.RunFrames(1, fixedDeltaTimeSeconds: 0.0);
        byte[] still = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out _);
        int stillEdge = FindCutoutEdge(still, width, Size / 2);
        Assert.True(stillEdge >= 0, "The initial blue-to-red cutout boundary was not visible.");
        var stillPixel = MaterialShaderE2ETests.Pixel(still, width, stillEdge, (int)Size / 2);
        Assert.True(stillPixel.R > stillPixel.B + 30,
            $"The initial covered fragment should be red in color and depth, got {stillPixel} at x={stillEdge}.");

        host.RunFrames(1, fixedDeltaTimeSeconds: 0.75);
        byte[] moved = MaterialShaderE2ETests.ReadBackbuffer(host, out width, out _);
        int movedEdge = FindCutoutEdge(moved, width, Size / 2);
        Assert.True(movedEdge >= stillEdge + 2,
            $"The moving cutout edge should shift right by at least 2 pixels, from x={stillEdge} to x={movedEdge}.");
        Assert.Equal(0, device.ValidationErrorCount);
    }

    private static int FindCutoutEdge(byte[] rgba, uint width, uint row)
    {
        for (int x = (int)width / 2 - 15; x < (int)width / 2 + 20; x++)
        {
            var previous = MaterialShaderE2ETests.Pixel(rgba, width, x - 1, (int)row);
            var current = MaterialShaderE2ETests.Pixel(rgba, width, x, (int)row);
            if (previous.B > previous.R + 30 && current.R > current.B + 30)
            {
                return x;
            }
        }

        return -1;
    }
}
