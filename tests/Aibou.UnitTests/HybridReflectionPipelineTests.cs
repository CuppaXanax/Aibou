using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders.Modules;
using Aibou.RHI;
using Aibou.Shaders;
using Xunit;
using static Aibou.Rendering.RendererPassPlan;

namespace Aibou.UnitTests;

public sealed class HybridReflectionPipelineTests
{
    [Fact]
    public void HybridReplacesBothStandalonePassesAndDegradesByTier()
    {
        var options = new RendererOptions { EnableSsr = true, EnableRayTracedReflections = true };
        var rt = new RendererShaderTier("rt", rayTracing: true, shaderModel66: true);
        var legacy = Create(options, rt, true, RHIShaderTarget.Hlsl6_6);
        Assert.True(legacy.Contains(RendererPassFlags.Ssr));
        Assert.True(legacy.Contains(RendererPassFlags.RayTracedReflections));
        options.EnableHybridReflections = true;
        var hybrid = Create(options, rt, true, RHIShaderTarget.Hlsl6_6);
        Assert.True(hybrid.Contains(RendererPassFlags.HybridReflectionRays));
        Assert.False(hybrid.Contains(RendererPassFlags.Ssr | RendererPassFlags.RayTracedReflections));

        var raster = Create(options, new RendererShaderTier("raster", shaderModel66: true), true, RHIShaderTarget.Hlsl6_6);
        Assert.True(raster.Contains(RendererPassFlags.HybridReflections));
        Assert.False(raster.Contains(RendererPassFlags.HybridReflectionRays));
        options.HybridReflectionRayQueries = false;
        Assert.False(Create(options, rt, true, RHIShaderTarget.Hlsl6_6).Contains(RendererPassFlags.HybridReflectionRays));
        options.EnableSsr = false;
        var web = Create(options, new RendererShaderTier("web"), true, RHIShaderTarget.Wgsl);
        Assert.True(web.Contains(RendererPassFlags.Ssr));
        Assert.False(web.Contains(RendererPassFlags.HybridReflections));
    }

    [Fact]
    public void ScreenEdgesDepthAndRoughnessHandOffToRaysThenProbes()
    {
        var center = new Float2(0.5f);
        Assert.Equal(1f, ReflectionWeights.ScreenConfidence(center, 0, 0.2f, 0.1f));
        Assert.InRange(ReflectionWeights.ScreenConfidence(new Float2(0.04f, 0.5f), 0, 0.2f, 0.1f), 0.4f, 0.6f);
        Assert.Equal(0f, ReflectionWeights.ScreenConfidence(new Float2(-0.1f, 0.5f), 0, 0.2f, 0.1f));
        Assert.Equal(0f, ReflectionWeights.ScreenConfidence(center, 1.2f, 0.2f, 0.1f));
        Assert.Equal(0f, ReflectionWeights.ScreenConfidence(center, 0, 0.2f, 0.6f));
        Assert.InRange(ReflectionWeights.RayConfidence(0.6f), 0.5f, 0.7f);
        Assert.Equal(0f, ReflectionWeights.RayConfidence(0.8f));
        var sphere = new Float4(0, 0, 0, 4);
        Assert.Equal(1f, ReflectionWeights.ProbeWeight(new Float3(0), sphere));
        Assert.Equal(0.5f, ReflectionWeights.ProbeWeight(new Float3(3.5f, 0, 0), sphere));
        Assert.Equal(0f, ReflectionWeights.ProbeWeight(new Float3(5, 0, 0), sphere));
        Assert.Throws<ArgumentException>(() => new ReflectionProbe(Vector3.Zero, 0, Vector3.One, Vector3.One).Validate());
    }

    [Fact]
    public void FilterRejectsDisocclusionsNormalAndRoughnessChangesAcrossBothOutlineBands()
    {
        var center = new Float4(0, 1.05f, 0, 3);
        Assert.InRange(ReflectionWeights.SurfaceAgreement(center, new Float4(0, 2.05f, 0, 3.01f)), 0.99f, 1f);
        Assert.Equal(0f, ReflectionWeights.SurfaceAgreement(center, new Float4(0, 1.05f, 0, 4)));
        Assert.Equal(0f, ReflectionWeights.SurfaceAgreement(center, new Float4(1.05f, 0, 0, 3)));
        Assert.Equal(0f, ReflectionWeights.SurfaceAgreement(center, new Float4(0, 1.23f, 0, 3)));
    }
}
