using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Shaders;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Shaders.Graph;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PostProcessAndMaterialDomainTests
{
    [Fact]
    public void StandardSdrIncludesBloomAndAllTonemappersButExcludesPhysicalAndLensEffects()
    {
        var rc = new PostRootConstants { ColorGradingLutIndex = uint.MaxValue, BloomIntensity = 0.7f, VignetteStrength = 1f };
        for (uint mode = 0; mode <= 4; mode++)
        {
            rc.TonemapMode = mode;
            Assert.True(PostProcessPass.IsStandardSdr(in rc));
        }
        Assert.False(PostProcessPass.IsStandardSdr(rc with { ImagingFlags = 1 }));
        Assert.False(PostProcessPass.IsStandardSdr(rc with { Flags = 4 }));
        Assert.False(PostProcessPass.IsStandardSdr(rc with { LensDistortion = 0.1f }));
        Assert.False(PostProcessPass.IsStandardSdr(rc with { ColorGradingLutIndex = 0 }));
    }

    [Fact]
    public void MaterialDomains_AndPostProcessGraphEmitForBothBackends()
    {
        Assert.Equal(6, Enum.GetValues<MaterialDomain>().Length);
        Assert.Equal(0, (int)MaterialDomain.Surface);
        Assert.Equal(1, (int)MaterialDomain.PostProcess);
        Assert.Equal(2, (int)MaterialDomain.Decal);
        Assert.Equal(3, (int)MaterialDomain.Volume);
        Assert.Equal(4, (int)MaterialDomain.Canvas);
        Assert.Equal(5, (int)MaterialDomain.Particle);

        var builder = new ShaderGraphBuilder("Post/Candy", MaterialDomain.PostProcess);
        Expr<Vector3> scene = builder.SceneColor();
        Expr<Vector3> saturated = builder.Saturation(scene, 1.2f);
        Expr<Vector3> contrasted = builder.Contrast(saturated, 1.1f);
        _ = builder.SceneDepth();
        _ = builder.ScreenUv();
        _ = builder.ScreenResolution();
        builder.OutputColor(contrasted);
        ShaderGraph graph = builder.Build();

        ShaderGraphCompilation compilation = ShaderGraphCompiler.Compile(graph,
            ShaderGraphTestEmitters.CreateHlslEmitter(), new WgslGraphEmitter());
        Assert.Equal(MaterialDomain.PostProcess, graph.Domain);
        Assert.Contains("EvaluatePostProcess", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("SceneColor", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("lerp(", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("EvaluatePostProcess", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("SceneColor", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("mix(", compilation.Wgsl, StringComparison.Ordinal);
        Assert.Contains("return", compilation.Hlsl, StringComparison.Ordinal);
        Assert.Contains("return", compilation.Wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void TonemapSettingsLerp_AndCuratedProfilesHaveExpectedSettings()
    {
        TonemapSettings a = TonemapSettings.Default;
        TonemapSettings b = new()
        {
            Slope = 1.2f,
            Toe = 0.8f,
            Shoulder = 0.4f,
            BlackClip = 0.2f,
            WhiteClip = 0.1f,
            Saturation = 1.4f,
            Contrast = 1.2f,
            Tint = new Vector3(0.5f, 0.75f, 1f)
        };
        TonemapSettings halfway = TonemapSettings.Lerp(in a, in b, 0.5f);
        Assert.Equal(1.04f, halfway.Slope, 5);
        Assert.Equal(0.675f, halfway.Toe, 5);
        Assert.Equal(0.1f, halfway.BlackClip, 5);
        Assert.Equal(new Vector3(0.75f, 0.875f, 1f), halfway.Tint);

        PostProcessProfile[] presets =
        [
            PostProcessProfile.CreateNintendo(),
            PostProcessProfile.CreateAnime(),
            PostProcessProfile.CreateCinematic(),
            PostProcessProfile.CreateAgXStudio(),
            PostProcessProfile.CreateHorror(),
            PostProcessProfile.CreateDream()
        ];
        Assert.All(presets, profile =>
        {
            Assert.False(string.IsNullOrWhiteSpace(profile.Name));
            Assert.True(float.IsFinite(profile.Exposure));
            Assert.True(float.IsFinite(profile.BloomIntensity));
            Assert.True(float.IsFinite(profile.BloomThreshold));
            Assert.True(float.IsFinite(profile.TonemapSettings.Saturation));
        });
        Assert.Equal(TonemapMode.NprGraphic, presets[0].Tonemap);
        Assert.Equal(0.95f, presets[0].Exposure);
        Assert.Equal(TonemapMode.FilmicParametric, presets[4].Tonemap);
    }

    [Fact]
    public void PostProcessProfile_RoundTripsEditableEffects_AndBlendsAnimatedOverrides()
    {
        var source = PostProcessProfile.CreateCinematic();
        source.FilmGrainIntensity = 0.6f;
        source.ChromaticAberration = 1.25f;
        source.LensDistortion = -0.08f;
        source.LensFlareIntensity = 0.4f;
        source.LensDirtIntensity = 0.7f;

        string json = source.ToJson();
        PostProcessProfile loaded = PostProcessProfile.FromJson(json);

        Assert.Equal(source.Name, loaded.Name);
        Assert.Equal(source.FilmGrainIntensity, loaded.FilmGrainIntensity);
        Assert.Equal(source.ChromaticAberration, loaded.ChromaticAberration);
        Assert.Equal(source.LensDistortion, loaded.LensDistortion);
        Assert.Equal(source.LensFlareIntensity, loaded.LensFlareIntensity);
        Assert.Equal(source.LensDirtIntensity, loaded.LensDirtIntensity);
        Assert.Empty(loaded.Materials);
        Assert.DoesNotContain("Materials", json, StringComparison.Ordinal);

        loaded.FilmGrainIntensity = 0f;
        loaded.ChromaticAberration = 0f;
        var animated = new PostProcessProfile("Animated");
        source.BlendInto(animated, loaded, 0.25f);
        Assert.Equal(0.45f, animated.FilmGrainIntensity, 5);
        Assert.Equal(0.9375f, animated.ChromaticAberration, 5);
    }

    [Fact]
    public void VolumeBlending_RespectsPriorityFalloffAndUnboundVolumesWithoutAllocations()
    {
        var baseProfile = new PostProcessProfile("Base") { Exposure = 1f };
        var baseMaterial = new MaterialInstance(new MaterialTemplate("BaseMaterial",
            new ShaderAsset(1, "BaseMaterial", ShaderFeatureFlags.None, ShadingModelId.Unlit),
            ShadingModelId.Unlit));
        baseProfile.AddMaterial(baseMaterial, PostProcessStage.AfterTonemapping);
        var low = new PostProcessProfile("Low") { Exposure = 2f };
        var high = new PostProcessProfile("High") { Exposure = 4f };
        var unbound = new PostProcessProfile("Unbound") { Exposure = 6f };
        PostProcessVolume[] volumes =
        [
            new(new BoundingBox(new Vector3(-2f), new Vector3(2f)), low, priority: 1),
            new(new BoundingBox(new Vector3(-2f), new Vector3(2f)), high, priority: 2),
            new(new BoundingBox(Vector3.Zero, Vector3.Zero), unbound, priority: 3, isUnbound: true)
        ];
        var result = new PostProcessProfile("Output");
        PostProcessVolumeBlender.Evaluate(Vector3.Zero, volumes, baseProfile, result);
        Assert.Equal(6f, result.Exposure);
        Assert.Single(result.Materials);
        Assert.Same(baseMaterial, result.Materials[0].Material);

        PostProcessVolumeBlender.Evaluate(Vector3.Zero, ReadOnlySpan<PostProcessVolume>.Empty,
            baseProfile, baseProfile);
        Assert.Single(baseProfile.Materials);
        Assert.Same(baseMaterial, baseProfile.Materials[0].Material);

        var falloff = new PostProcessProfile("Falloff") { Exposure = 3f };
        PostProcessVolume falloffVolume = new(
            new BoundingBox(Vector3.Zero, new Vector3(1f)), falloff, blendDistance: 2f, priority: 1);
        PostProcessVolume[] falloffVolumes = [falloffVolume];
        PostProcessVolumeBlender.Evaluate(new Vector3(2f, 0f, 0f),
            falloffVolumes, baseProfile, result);
        Assert.Equal(2f, result.Exposure, 5);

        PostProcessVolume weighted = new(
            new BoundingBox(Vector3.Zero, Vector3.One), falloff, priority: 1, weight: 0.25f);
        PostProcessVolume[] weightedVolumes = [weighted];
        PostProcessVolumeBlender.Evaluate(Vector3.Zero, weightedVolumes, baseProfile, result);
        Assert.Equal(1.5f, result.Exposure, 5);

        PostProcessVolume global = new(
            new BoundingBox(Vector3.Zero, Vector3.Zero), falloff, priority: 1, isUnbound: true, weight: 0.5f);
        PostProcessVolume[] globalVolumes = [global];
        PostProcessVolumeBlender.Evaluate(new Vector3(100f), globalVolumes, baseProfile, result);
        Assert.Equal(2f, result.Exposure, 5);

        PostProcessVolumeBlender.Evaluate(Vector3.Zero, volumes, baseProfile, result);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            PostProcessVolumeBlender.Evaluate(Vector3.Zero, volumes, baseProfile, result);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
    }
}
