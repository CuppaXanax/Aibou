using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CinematicPostTests
{
    [Fact]
    public void ExplicitPixelJitterOverridesTemporalSequenceWithoutChangingCameraPose()
    {
        var camera = CameraState.CreateDefault(3840, 2160);
        camera.UpdateMatrices(0, false);
        var original = camera.ViewProjectionMatrix;
        camera.ProjectionJitterPixels = new Vector2(.25f, -.375f);
        camera.UpdateMatrices(1, false);
        var first = camera.ViewProjectionMatrix;
        Assert.NotEqual(original, first);
        Assert.Equal(.5f / 3840, camera.ProjectionMatrix.M31, 7);
        Assert.Equal(-.75f / 2160, camera.ProjectionMatrix.M32, 7);
        camera.UpdateMatrices(7, true);
        Assert.Equal(first, camera.ViewProjectionMatrix);
        Assert.Equal(original, camera.UnjitteredViewProjectionMatrix);
        camera.ProjectionJitterPixels = null;
        camera.UpdateMatrices(8, false);
        Assert.Equal(original, camera.ViewProjectionMatrix);
    }

    [Fact]
    public void HaltonJitter_IsDeterministicBoundedAndWellDistributed()
    {
        var samples = new Vector2[16];
        Vector2 sum = Vector2.Zero;
        for (ulong i = 0; i < 16; i++)
        {
            Vector2 j = CameraMath.ComputeHaltonJitter(i);
            Assert.InRange(j.X, -0.5f, 0.5f);
            Assert.InRange(j.Y, -0.5f, 0.5f);
            Assert.True(j.X < 0.5f && j.Y < 0.5f);
            // Deterministic 16-sample wrap.
            Assert.Equal(j, CameraMath.ComputeHaltonJitter(i + 16));
            samples[i] = j;
            sum += j;
        }

        // All 16 samples must be distinct.
        for (int a = 0; a < 16; a++)
        {
            for (int b = a + 1; b < 16; b++)
            {
                Assert.NotEqual(samples[a], samples[b]);
            }
        }

        // Mean over 16 Halton samples is close to zero.
        Vector2 mean = sum / 16f;
        Assert.InRange(mean.X, -0.1f, 0.1f);
        Assert.InRange(mean.Y, -0.1f, 0.1f);

        // Unjittered projection stays clean while jittered projection shifts M31/M32.
        var cam = CameraState.CreateDefault(1280, 720);
        cam.UpdateMatrices(0, enableJitter: true);
        Assert.Equal(0f, cam.UnjitteredProjectionMatrix.M31, 6);
        Assert.Equal(0f, cam.UnjitteredProjectionMatrix.M32, 6);
        Assert.Equal(cam.JitterOffset.X * 2f, cam.ProjectionMatrix.M31, 6);
        Assert.Equal(cam.JitterOffset.Y * 2f, cam.ProjectionMatrix.M32, 6);
        Assert.Equal(cam.ViewMatrix * cam.UnjitteredProjectionMatrix, cam.UnjitteredViewProjectionMatrix);
    }

    [Fact]
    public void RendererOptions_CinematicPostOptionsDefaultOff_AndPresetConfiguresBalancedDefaults()
    {
        var defaults = new RendererOptions();
        Assert.False(defaults.EnableTaa);
        Assert.False(defaults.EnableSsr);
        Assert.False(defaults.EnableMotionBlur);
        Assert.False(defaults.EnableDepthOfField);
        Assert.False(defaults.EnableSmaa);
        Assert.Equal(0.9f, defaults.TaaHistoryWeight);
        Assert.Equal(0.15f, defaults.TaaSharpening);
        Assert.Equal(0.6f, defaults.SsrIntensity);
        Assert.Equal(32f, defaults.SsrMaxDistance);
        Assert.Equal(0.25f, defaults.SsrThickness);
        Assert.Equal(0.5f, defaults.MotionBlurIntensity);
        Assert.Equal(0.05f, defaults.MotionBlurMaxVelocity);
        Assert.Equal(10f, defaults.DofFocusDistance);
        Assert.Equal(6f, defaults.DofFocalRange);
        Assert.Equal(8f, defaults.DofMaxBlurRadius);

        var preset = new RendererOptions();
        Assert.Same(preset, preset.UseCinematicPostPreset());
        Assert.True(preset.EnableTaa);
        Assert.True(preset.EnableSsr);
        Assert.True(preset.EnableMotionBlur);
        Assert.True(preset.EnableDepthOfField);
        Assert.True(preset.EnableBloom);
        Assert.False(preset.EnableFxaa);
    }

    [Fact]
    public void CinematicPostShaders_GenerateNonEmptyHlslAndWgslWithValidEntryPoints()
    {
        AssertShaderPair(TaaShader.Hlsl, TaaShader.Wgsl, "TaaVS", "TaaPS");
        AssertShaderPair(SsrShader.Hlsl, SsrShader.Wgsl, "SsrVS", "SsrPS");
        AssertShaderPair(MotionBlurShader.Hlsl, MotionBlurShader.Wgsl, "MotionBlurVS", "MotionBlurPS");
        AssertShaderPair(DepthOfFieldShader.Hlsl, DepthOfFieldShader.Wgsl, "DofVS", "DofPS");
        AssertShaderPair(SmaaShader.Hlsl, SmaaShader.Wgsl, "SmaaVS", "SmaaPS");
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void RenderGraph_WiresCinematicPostPassesInExactOrder_AndAutoSkipsFxaaWhenTaaActive()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RhiFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
                o.UseCinematicPostPreset();
                o.EnableFxaa = true; // Must be auto-skipped because TAA is enabled.
                o.EnableSmaa = true; // TAA also takes precedence over spatial SMAA.
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            })
            .Build();

        host.Start();
        host.RunFrames(3);

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var passNames = renderer.RenderGraphPasses.Select(p => p.Name).ToList();

        int ssrIdx = passNames.IndexOf("SsrPass");
        int taaIdx = passNames.IndexOf("TaaPass");
        int dofIdx = passNames.IndexOf("DepthOfFieldPass");
        int mbIdx = passNames.IndexOf("MotionBlurPass");
        int bloomIdx = passNames.IndexOf("BloomPass");
        int postIdx = passNames.IndexOf("PostProcessPass");

        Assert.True(ssrIdx >= 0, "SsrPass must be registered.");
        Assert.True(taaIdx > ssrIdx, "TaaPass must execute after SsrPass.");
        Assert.True(dofIdx > taaIdx, "DepthOfFieldPass must execute after TaaPass.");
        Assert.True(mbIdx > dofIdx, "MotionBlurPass must execute after DepthOfFieldPass.");
        Assert.True(bloomIdx > mbIdx, "BloomPass must execute after MotionBlurPass.");
        Assert.True(postIdx > bloomIdx, "PostProcessPass must execute after BloomPass.");
        Assert.DoesNotContain("FxaaPass", passNames);
        Assert.DoesNotContain("SmaaPass", passNames);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void RenderGraph_EnablesSmaaAsAnExclusiveSpatialResolve()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RhiFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
                o.EnableSmaa = true;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            })
            .Build();

        host.Start();
        host.RunFrames(2);

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var passNames = renderer.RenderGraphPasses.Select(p => p.Name).ToList();
        Assert.Contains("SmaaPass", passNames);
        Assert.DoesNotContain("FxaaPass", passNames);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void RenderGraph_TemporalUpscaling_SkipsIntegerUpscaleWhenTaaEnabled()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RhiFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRhi(o =>
            {
                o.InitialWidth = 128;
                o.InitialHeight = 128;
                o.Bridge = bridge;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = 128;
                o.Height = 128;
                o.InternalWidth = 64;
                o.InternalHeight = 64;
                o.EnableTaa = true;
                o.ReconstructionExtension = new UnsupportedReconstructionExtension();
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            })
            .Build();

        host.Start();
        host.RunFrames(2);

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var passNames = renderer.RenderGraphPasses.Select(p => p.Name).ToList();
        Assert.Contains("TaaPass", passNames);
        Assert.DoesNotContain(passNames, n => n.StartsWith("IntegerUpscalePass", StringComparison.Ordinal));
    }

    private sealed class UnsupportedReconstructionExtension : IPostProcessReconstructionExtension
    {
        public bool IsSupported(IRhiDevice device) => false;

        public IRenderPass CreatePass(RendererOptions options) =>
            throw new InvalidOperationException("Unsupported extensions must not create render passes.");
    }

    private static void AssertShaderPair(string hlsl, string wgsl, string vsEntry, string psEntry)
    {
        Assert.False(string.IsNullOrWhiteSpace(hlsl));
        Assert.False(string.IsNullOrWhiteSpace(wgsl));
        Assert.Contains(vsEntry, hlsl, StringComparison.Ordinal);
        Assert.Contains(psEntry, hlsl, StringComparison.Ordinal);
        Assert.Contains(vsEntry, wgsl, StringComparison.Ordinal);
        Assert.Contains(psEntry, wgsl, StringComparison.Ordinal);
    }
}
