using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AtmosphereProfileTests
{
    [Fact]
    public void SceneVisibilityShadersAreCookedOnlyForSupportedDepthPrepassTier()
    {
        var options = new RendererOptions { UseDefault3DPasses = true, EnableDepthPrePass = false };
        var tier = new RendererShaderTier("desktop", shaderModel66: true);
        static bool IncludesVisibility(RendererOptions options, RendererShaderTier tier, RhiShaderTarget target) =>
            RendererBuiltInShaderRequests.ForRenderer(options, tier, target)
                .Any(request => request.EntryPoint is "BuildHiZCS" or "CullDrawsCS");

        Assert.False(IncludesVisibility(options, tier, RhiShaderTarget.Hlsl6_6));
        options.EnableDepthPrePass = true;
        Assert.True(IncludesVisibility(options, tier, RhiShaderTarget.Hlsl6_6));
        Assert.Equal("true", RendererShaderConfiguration.GetCookRelevantOptions(options)["enableGpuSceneVisibility"]);
        options.EnableGpuSceneVisibility = false;
        Assert.False(IncludesVisibility(options, tier, RhiShaderTarget.Hlsl6_6));
        Assert.Equal("false", RendererShaderConfiguration.GetCookRelevantOptions(options)["enableGpuSceneVisibility"]);
        Assert.False(IncludesVisibility(options, tier, RhiShaderTarget.Wgsl));
        Assert.False(IncludesVisibility(options, new RendererShaderTier("baseline"), RhiShaderTarget.Hlsl6_6));
    }

    [Fact]
    public void OptInProfileCooksDesktopComputeWithoutRequiringRayTracing()
    {
        var options = new RendererOptions { UseDefault3DPasses = true };
        var tier = new RendererShaderTier("desktop", rayTracing: false);
        bool Includes() => RendererBuiltInShaderRequests.ForRenderer(options, tier, RhiShaderTarget.Hlsl6_6)
            .Any(request => request.EntryPoint == "AtmosphereCS");
        Assert.False(Includes());
        Assert.DoesNotContain("enableAtmosphere", RendererShaderConfiguration.GetCookRelevantOptions(options).Keys);
        options.EnableAtmosphere = true;
        Assert.True(Includes());
        Assert.Equal("true", RendererShaderConfiguration.GetCookRelevantOptions(options)["enableAtmosphere"]);
        Assert.False(RendererPassPlan.Create(options, tier, true, RhiShaderTarget.Wgsl)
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
