using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.Vulkan;
using Xunit;
using static Aibou.IntegrationTests.MaterialShaderE2ETests;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class VulkanRendererE2ETests
{
    [Fact]
    public void StandardMaterialDraws_UseGpuHiZAndIndexedIndirectVisibility()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        const uint width = 96;
        const uint height = 96;
        using IAibouHost host = AibouHostBuilder.Create()
            .UseVulkanRhi(options =>
            {
                options.InitialWidth = width;
                options.InitialHeight = height;
                options.EnableValidation = true;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = width;
                options.Height = height;
                options.EnableDepthPrePass = true;
                options.EnableGpuSceneVisibility = true;
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = false;
            })
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var device = Assert.IsType<VulkanRhiDevice>(host.Services.GetRequiredService<IRhiDevice>());
        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.Scene.SunLight.CastsShadows = false;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        var mesh = content.RegisterMesh(CreateVerticalQuad(0.9f, 1.2f));
        var front = content.RegisterMaterial(new Aibou.Content.Assets.AibouMaterial
        {
            Name = "HiZFront",
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.2f, 0.1f, 1f)
            }
        });
        var behind = content.RegisterMaterial(new Aibou.Content.Assets.AibouMaterial
        {
            Name = "HiZBehind",
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.1f, 0.2f, 0.9f, 1f)
            }
        });
        renderer.Scene.AddInstance(mesh, behind, Matrix4x4.Identity);
        renderer.Scene.AddInstance(mesh, front, Matrix4x4.CreateTranslation(0f, 0f, 0.35f));

        host.RunFrames(1);
        device.WaitIdle();

        // The seven pyramid levels are built two per dispatch.
        Assert.Equal(4, renderer.GpuSceneHiZDispatchesLastFrame);
        Assert.Equal(2, renderer.GpuSceneIndirectDrawsLastFrame);
        Assert.Equal(0, device.ValidationErrorCount);
        Assert.True(GameTestVisualCapture.TryCaptureBackBuffer(device, out GameTestFrameCapture? capture));
        Assert.NotNull(capture);
        GameTestVisualCapture.AssertFrameNotBlank(capture!, label: "standard material GPU visibility");
    }

    [Fact]
    public void StandardRendererShaderGraphAndUiOverlay_RenderOffscreenWithValidation()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        const uint width = 128;
        const uint height = 96;

        using IAibouHost host = AibouHostBuilder.Create()
            .UseVulkanRhi(options =>
            {
                options.InitialWidth = width;
                options.InitialHeight = height;
                options.EnableValidation = true;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = width;
                options.Height = height;
                options.EnableTemporalJitter = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = true;
                options.MaxShadowedSpotLights = 0;
            })
            .AddUiOverlay()
            .Build();

        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var ui = host.Services.GetRequiredService<UiOverlayPass>();
        var device = Assert.IsType<VulkanRhiDevice>(host.Services.GetRequiredService<IRhiDevice>());
        IRhiDevice capabilities = device;
        Assert.True(capabilities.SupportsParallelCommandRecording);

        renderer.Scene.Camera = MakeCamera(new Vector3(0f, 0f, 3f), Vector3.Zero);
        renderer.ScreenViews.Add(renderer.Scene.Camera, new System.Drawing.RectangleF(0f, 0f, 0.5f, 1f));
        renderer.ScreenViews.Add(renderer.Scene.Camera, new System.Drawing.RectangleF(0.5f, 0f, 0.5f, 1f));
        renderer.Scene.SunLight.Direction = Vector3.Normalize(new Vector3(0.2f, -0.4f, -1f));
        renderer.Scene.SunLight.Intensity = 3f;
        renderer.Scene.SunLight.CastsShadows = true;
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        var graphBuilder = new ShaderGraphBuilder("Vulkan/CustomLitSurface");
        graphBuilder.Surface(albedo: graphBuilder.Param("Tint", new Vector3(0.2f, 0.6f, 0.9f)));
        var graphAsset = renderer.ShaderLibrary!.RegisterShaderGraph(graphBuilder.Build());
        var litMaterial = content.RegisterMaterial(new Aibou.Content.Assets.AibouMaterial
        {
            Name = "VulkanLit",
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.9f, 0.45f, 0.12f, 1f)
            }
        });
        var graphMaterial = content.RegisterMaterial(new Aibou.Content.Assets.AibouMaterial
        {
            Name = "VulkanGraph",
            ShaderTemplate = graphAsset.Name,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                ["Tint"] = new Vector4(0.2f, 0.6f, 0.9f, 1f)
            }
        });
        var mesh = content.RegisterMesh(CreateVerticalQuad(0.9f, 1.4f));
        renderer.Scene.AddInstance(mesh, litMaterial, Matrix4x4.CreateTranslation(-0.55f, 0f, 0f));
        renderer.Scene.AddInstance(mesh, graphMaterial, Matrix4x4.CreateTranslation(0.55f, 0f, 0f));

        ui.DrawRect(new Vector2(6f, 6f), new Vector2(18f, 12f), new Aibou.Core.Math.Color4(0.1f, 1f, 0.2f, 1f));
        ui.DrawText(new Vector2(6f, 24f), "VK".AsSpan(), new Aibou.Core.Math.Color4(1f, 1f, 1f, 1f), scale: 2f);
        host.RunFrames(1);
        device.WaitIdle();

        if (capabilities.SupportsAsyncCompute)
        {
            Assert.True(device.AsyncComputeSubmissionsLastFrame > 0,
                "Vulkan reported a native compute queue but did not submit the clustered-culling pass to it.");
        }
        Assert.True(renderer.ParallelPassesLastFrame >= 2,
            $"The normal split-view renderer should record independent passes concurrently. Registered passes: {string.Join(", ", renderer.RenderGraphPasses.Select(pass => pass.Name))}");
        Assert.True(GameTestVisualCapture.TryCaptureBackBuffer(device, out GameTestFrameCapture? capture));
        Assert.NotNull(capture);
        Assert.Equal(width, capture!.Width);
        Assert.Equal(height, capture.Height);
        GameTestVisualCapture.AssertFrameNotBlank(capture, label: "Vulkan renderer + shader graph + UI");
        Assert.True(renderer.DrawCallsLastFrame > 0);
        Assert.Equal(0, renderer.DrawsDroppedLastFrame);
        Assert.True(ui.QuadsDrawnLastFrame > 0);
        Assert.Equal(0, device.ValidationErrorCount);
    }
}
