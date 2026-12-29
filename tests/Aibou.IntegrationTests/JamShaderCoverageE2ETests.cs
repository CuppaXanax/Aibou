using System.Numerics;
using System.Runtime.Versioning;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Content.Materials;
using Aibou.Content.Serialization;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Shaders.Cooker;
using Xunit;

[assembly: SupportedOSPlatform("windows10.0")]

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class JamShaderCoverageE2ETests
{
    [Fact]
    public void JamTemplateOptionsAndContent_CookEveryShaderRequestedByWarpCapture()
    {
        string materialPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "JamStarter", "Player.aiboumat");
        MaterialAssetDto materialDto = JsonSerializer.Deserialize(
            File.ReadAllText(materialPath),
            MaterialJsonContext.Default.MaterialAssetDto)!;
        MaterialAssetValidator.Validate(
            materialDto,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Aibou/Standard",
                "Aibou/MToon",
                "Aibou/Unlit"
            });
        AibouMaterial material = MaterialAssetValidator.ToMaterial(materialDto, "JamStarter.Player");
        Assert.Equal("Aibou/Unlit", material.ShaderTemplate);

        var compiler = new DxcShaderCompiler();
        ShaderVariantArchive capture = ShaderVariantArchive.Capture("dxil", compiler);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12RHI(options =>
            {
                options.AdapterPreference = RHIAdapterPreference.Software;
                options.ShaderCompiler = capture;
            })
            .AddRenderGraph(options =>
            {
                options.Width = 1280;
                options.Height = 720;
                options.UseDefault3DPasses = false;
                options.ClearColor = new Color4(100f / 255, 149f / 255, 237f / 255);
            })
            .AddUiOverlay()
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var ui = host.Services.GetRequiredService<UiOverlayPass>();
        ui.Warmup(renderer);
        ui.DrawRect(new Vector2(16, 16), new Vector2(48, 48), Color4.White);
        host.RunFrames(1);
        rhi.WaitIdle();

        byte[] image = new byte[1280 * 720 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), image, out uint width, out uint height));
        Assert.Equal(1280u, width);
        Assert.Equal(720u, height);
        Assert.Equal((byte)255, image[(32 * 1280 + 32) * 4]);
        Assert.Equal((byte)255, image[(32 * 1280 + 32) * 4 + 1]);
        Assert.Equal((byte)255, image[(32 * 1280 + 32) * 4 + 2]);

        var shader = new ShaderAsset(1, "Aibou/Unlit", ShaderFeatureFlags.None, ShadingModelId.Unlit);
        ShaderSet shaderSet = ShaderSet.ForRenderer(
            [shader],
            [ShaderSetMaterial.FromMaterial("Player", shader, material)],
            renderer.Options,
            [new RendererShaderTier("warp")],
            RHIShaderTarget.Hlsl6_6);
        byte[] cookedBytes = ShaderSetCooker.Cook(
            shaderSet,
            "dxil",
            RHIShaderTarget.Hlsl6_6,
            new EmptyShaderSourceProvider(),
            compiler);
        ShaderVariantArchive cooked = ShaderVariantArchive.Open("dxil", cookedBytes);

        ShaderVariantCoverage.VerifyCoverage(capture, cooked);
    }

    private sealed class EmptyShaderSourceProvider : IShaderSourceProvider
    {
        public bool TryReadSource(string logicalPath, out string source)
        {
            source = string.Empty;
            return false;
        }
    }
}
