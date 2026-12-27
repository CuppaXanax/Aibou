using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Passes;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AtmosphereProfileTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void AtmosphereCompilesOffline(string backend)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            throw Xunit.Sdk.SkipException.ForSkip("DXC validation requires Windows.");
        }
        var options = new RendererOptions { UseDefault3DPasses = true, EnableAtmosphere = true };
        var tier = new RendererShaderTier("desktop", meshShaders: false, rayTracing: false,
            shaderModel66: true, bindlessResources: true);
        var request = RendererBuiltInShaderRequests.ForRenderer(options, tier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.EntryPoint == "AtmosphereCS");
        string cache = Path.Combine(AppContext.BaseDirectory, $"atmosphere-{backend}-{Guid.NewGuid():N}");
        try
        {
            IShaderCompiler compiler = backend == "d3d12"
                ? new DxcShaderCompiler(cacheDirectory: cache)
                : new SpirvDxcShaderCompiler(cacheDirectory: cache);
            Assert.NotEmpty(compiler.Compile(request).Bytecode);
        }
        catch (FileNotFoundException ex)
        {
            throw Xunit.Sdk.SkipException.ForSkip(ex.Message);
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, true);
            }
        }
    }

    [Fact]
    public void MediaUsePhysicalLightWithoutApplyingAtmosphericExtinctionTwice()
    {
        var light = DirectionalLight.CreateDefault();
        light.PhotometryMode = LightPhotometryMode.Physical;
        light.Direction = -Vector3.UnitY;
        light.Intensity = 4000f;
        light.Color = Vector3.One;
        var settings = new AtmosphereSettings { Aerosol = 5f };
        var direct = AtmospherePass.DirectIlluminance(settings, light, Vector3.UnitY, 0f);
        Assert.InRange(Vector3.Distance(direct, new Vector3(4000f)), 0f, 0.01f);
        light.Intensity = 0f;
        Assert.Equal(Vector3.Zero, AtmospherePass.DirectIlluminance(settings, light, Vector3.UnitY, 0f));
    }

    [Fact]
    public void CloudBudgetAndAmbientResponseAreValidatedBeforeUpload()
    {
        var settings = new AtmosphereSettings { CloudSteps = 0 };
        Assert.Throws<InvalidOperationException>(settings.Validate);
        settings.CloudSteps = 64;
        settings.CloudLightSteps = 17;
        Assert.Throws<InvalidOperationException>(settings.Validate);
        settings.CloudLightSteps = 0;
        settings.Validate();
        settings.SkyScatterStrength = float.NaN;
        Assert.Throws<InvalidOperationException>(settings.Validate);
    }

    [Fact]
    public void SceneVisibilityShadersAreCookedOnlyForSupportedDepthPrepassTier()
    {
        var options = new RendererOptions { UseDefault3DPasses = true, EnableDepthPrePass = false };
        var tier = new RendererShaderTier("desktop", shaderModel66: true);
        static bool IncludesVisibility(RendererOptions options, RendererShaderTier tier, RHIShaderTarget target) =>
            RendererBuiltInShaderRequests.ForRenderer(options, tier, target)
                .Any(request => request.EntryPoint is "BuildHiZCS" or "CullDrawsCS");

        Assert.False(IncludesVisibility(options, tier, RHIShaderTarget.Hlsl6_6));
        options.EnableDepthPrePass = true;
        Assert.True(IncludesVisibility(options, tier, RHIShaderTarget.Hlsl6_6));
        Assert.False(IncludesVisibility(options, tier, RHIShaderTarget.Wgsl));
        Assert.False(IncludesVisibility(options, new RendererShaderTier("baseline"), RHIShaderTarget.Hlsl6_6));
    }

    [Fact]
    public void OptInProfileCooksDesktopComputeWithoutRequiringRayTracing()
    {
        var options = new RendererOptions { UseDefault3DPasses = true };
        var tier = new RendererShaderTier("desktop", rayTracing: false);
        bool Includes() => RendererBuiltInShaderRequests.ForRenderer(options, tier, RHIShaderTarget.Hlsl6_6)
            .Any(request => request.EntryPoint == "AtmosphereCS");
        Assert.False(Includes());
        Assert.DoesNotContain("enableAtmosphere", RendererShaderConfiguration.GetCookRelevantOptions(options).Keys);
        options.EnableAtmosphere = true;
        Assert.True(Includes());
        Assert.Equal("true", RendererShaderConfiguration.GetCookRelevantOptions(options)["enableAtmosphere"]);
        Assert.False(RendererPassPlan.Create(options, tier, true, RHIShaderTarget.Wgsl)
            .Contains(RendererPassPlan.RendererPassFlags.Atmosphere));
        options.UseDefault3DPasses = false;
        Assert.False(Includes());
    }

    [Fact]
    public void MediaBoundsAreCheckedBeforeUpload()
    {
        var settings = new AtmosphereSettings();
        var box = new AtmosphereVolume(Vector3.Zero, Vector3.One, 0.02f, Vector3.One);
        settings.Volumes.Add(box with { HalfExtent = Vector3.Zero });
        Assert.Throws<InvalidOperationException>(settings.Validate);
        settings.Volumes[0] = box with { Extinction = float.NaN };
        Assert.Throws<InvalidOperationException>(settings.Validate);
        settings.Volumes.Clear();
        settings.Volumes.AddRange(Enumerable.Repeat(box, AtmosphereSettings.MaxVolumes));
        settings.Validate();
        settings.Volumes.Add(box);
        Assert.Throws<InvalidOperationException>(settings.Validate);
    }
}
