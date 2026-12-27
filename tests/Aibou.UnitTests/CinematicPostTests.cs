using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Core.Hosting;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CinematicPostTests
{
    [Fact]
    public void RendererOptions_MsaaDefaultsToSingleSampleAndRejectsUnsupportedCombinations()
    {
        var defaults = new RendererOptions();
        Assert.Equal(1u, defaults.MsaaSampleCount);
        defaults.Validate();

        var invalidCount = new RendererOptions { MsaaSampleCount = 3 };
        Assert.Throws<ArgumentOutOfRangeException>(invalidCount.Validate);

        var incompatible = new RendererOptions { MsaaSampleCount = 4 };
        Assert.Throws<ArgumentException>(incompatible.Validate);

        var compatibleForward = new RendererOptions
        {
            MsaaSampleCount = 4,
            EnableSsao = false,
            EnableProbeGi = false
        };
        compatibleForward.Validate();
        RendererPassPlan plan = RendererPassPlan.Create(
            compatibleForward,
            new RendererShaderTier("msaa"),
            compilerAvailable: false,
            RHIShaderTarget.Hlsl6_6);
        Assert.True(plan.Contains(RendererPassPlan.RendererPassFlags.MainGeometry));
        Assert.True(plan.Contains(RendererPassPlan.RendererPassFlags.TransparentForward));
        Assert.False(plan.Contains(RendererPassPlan.RendererPassFlags.IndirectComposite));
        Assert.False(plan.Contains(RendererPassPlan.RendererPassFlags.Outline));
        compatibleForward.EnableTaa = true;
        Assert.Throws<ArgumentException>(compatibleForward.Validate);
    }

    [Fact]
    public void WebGpuBackend_RejectsUnimplementedMultisampledTexturesAndPipelines()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            Bridge = new NullWebGpuBridge()
        });

        Assert.Equal(1u, device.Capabilities.MaxTextureSampleCount);
        Assert.Throws<NotSupportedException>(() => device.CreateTexture(new RHITextureDesc(
            8, 8, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget,
            SampleCount: 4)));
        Assert.Throws<NotSupportedException>(() => device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = default,
            PixelShaderBytecode = default,
            SampleCount = 4
        }));
    }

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
        var dofProfile = new PostProcessProfile("Bokeh fixture")
        {
            DofFocusDistance = 4f,
            DofFocalRange = 2f,
            DofMaxBlurRadius = 12f,
            BokehIntensity = 0.8f,
            BokehThreshold = 1.25f,
            BokehBladeCount = 7,
            BokehAnamorphicRatio = 1.5f,
            BokehRotationRadians = 0.25f
        };
        var loadedProfile = PostProcessProfile.FromJson(dofProfile.ToJson());
        Assert.Equal(4f, loadedProfile.DofFocusDistance);
        Assert.Equal(2f, loadedProfile.DofFocalRange);
        Assert.Equal(12f, loadedProfile.DofMaxBlurRadius);
        Assert.Equal(0.8f, loadedProfile.BokehIntensity);
        Assert.Equal(1.25f, loadedProfile.BokehThreshold);
        Assert.Equal(7, loadedProfile.BokehBladeCount);
        Assert.Equal(1.5f, loadedProfile.BokehAnamorphicRatio);
        Assert.Equal(0.25f, loadedProfile.BokehRotationRadians);
        var blendedProfile = new PostProcessProfile();
        loadedProfile.BlendInto(blendedProfile, new PostProcessProfile("Telephoto")
        {
            DofFocusDistance = 8f,
            BokehIntensity = 0.2f,
            BokehBladeCount = 5
        }, 0.25f);
        Assert.Equal(5f, blendedProfile.DofFocusDistance);
        Assert.Equal(0.65f, blendedProfile.BokehIntensity, 6);
        Assert.Equal(7, blendedProfile.BokehBladeCount);

        var volumeProfile = new PostProcessProfile("Volume")
        {
            DofFocusDistance = 3f,
            BokehBladeCount = 9,
            BokehAnamorphicRatio = 2f
        };
        var volume = new PostProcessVolume(new BoundingBox(new Vector3(-1f), new Vector3(1f)), volumeProfile);
        var volumeResult = new PostProcessProfile("Volume Result");
        PostProcessVolumeBlender.Evaluate(Vector3.Zero, [volume], new PostProcessProfile(), volumeResult);
        Assert.Equal(3f, volumeResult.DofFocusDistance);
        Assert.Equal(9, volumeResult.BokehBladeCount);
        Assert.Equal(2f, volumeResult.BokehAnamorphicRatio);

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
        AssertShaderPair(SmaaEdgeShader.Hlsl, SmaaEdgeShader.Wgsl, "EdgeVS", "EdgePS");
        AssertShaderPair(SmaaBlendWeightShader.Hlsl, SmaaBlendWeightShader.Wgsl, "BlendVS", "BlendPS");
        AssertShaderPair(SmaaNeighborhoodShader.Hlsl, SmaaNeighborhoodShader.Wgsl,
            "NeighborhoodVS", "NeighborhoodPS");
    }

    [Fact]
    public void SmaaCoverage_StraightDiagonalAndCornerFixturesHaveDistinctCoverage()
    {
        const int center = 12;
        byte[] straight = new byte[25];
        Array.Fill(straight, (byte)1, 4, 17);
        byte[] noCrossings = new byte[25];
        SmaaSearchResult straightCoverage = SmaaCoverageMath.SearchLine(straight, noCrossings, center);
        Assert.Equal(8f, straightCoverage.NegativeSpan);
        Assert.Equal(8f, straightCoverage.PositiveSpan);
        Assert.InRange(straightCoverage.Coverage, 0.85f, 1f);

        byte[] diagonal = new byte[25];
        Array.Fill(diagonal, (byte)1, 8, 9);
        SmaaSearchResult diagonalCoverage = SmaaCoverageMath.SearchDiagonal(diagonal, center);
        Assert.Equal(4f, diagonalCoverage.NegativeSpan);
        Assert.Equal(4f, diagonalCoverage.PositiveSpan);
        Assert.InRange(diagonalCoverage.Coverage, 0.8f, 0.9f);
        Assert.Equal(0f, diagonalCoverage.CrossingCount);

        byte[] cornerCrossings = new byte[25];
        cornerCrossings[center - 1] = 1;
        cornerCrossings[center + 1] = 1;
        SmaaSearchResult cornerCoverage = SmaaCoverageMath.SearchLine(straight, cornerCrossings, center);
        Assert.Equal(2f, cornerCoverage.CrossingCount);
        Assert.True(cornerCoverage.Coverage < straightCoverage.Coverage * 0.5f);
        Assert.Equal(0f, SmaaCoverageMath.SearchLine(new byte[25], noCrossings, center).Coverage);

        Vector3 white = Vector3.One;
        Vector3 black = Vector3.Zero;
        Vector3 straightResolve = SmaaCoverageMath.ResolveNeighborhood(
            white, black, black, white, white, white, white,
            straightCoverage.Coverage, straightCoverage.Coverage, 0f, 0f, 0f, 0f);
        Vector3 cornerResolve = SmaaCoverageMath.ResolveNeighborhood(
            white, black, black, white, white, white, white,
            cornerCoverage.Coverage, cornerCoverage.Coverage, 0f, 0f, 0f, 0f);
        Vector3 diagonalResolve = SmaaCoverageMath.ResolveNeighborhood(
            white, white, white, white, white, black, white,
            0f, 0f, 0f, 0f, diagonalCoverage.Coverage, 0f);
        Assert.True(straightResolve.X < cornerResolve.X);
        Assert.InRange(diagonalResolve.X, 0.5f, 0.7f);
        Assert.Equal(white, SmaaCoverageMath.ResolveNeighborhood(
            white, black, black, black, black, black, black, 0f, 0f, 0f, 0f, 0f, 0f));
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void RenderGraph_WiresCinematicPostPassesInExactOrder_AndAutoSkipsFxaaWhenTaaActive()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRHI(o =>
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
        Assert.DoesNotContain("SmaaEdgePass", passNames);
        Assert.DoesNotContain("SmaaBlendWeightsPass", passNames);
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void RenderGraph_EnablesSmaaAsAnExclusiveSpatialResolve()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRHI(o =>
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
                o.EnableFxaa = true;
                o.EnableSky = false;
                o.EnableSsao = false;
                o.EnableProbeGi = false;
            })
            .Build();

        host.Start();
        host.RunFrames(2);

        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var passNames = renderer.RenderGraphPasses.Select(p => p.Name).ToList();
        Assert.Contains("SmaaEdgePass", passNames);
        Assert.Contains("SmaaBlendWeightsPass", passNames);
        Assert.Contains("SmaaPass", passNames);
        Assert.DoesNotContain("FxaaPass", passNames);
        Assert.True(passNames.IndexOf("SmaaEdgePass") < passNames.IndexOf("SmaaBlendWeightsPass"));
        Assert.True(passNames.IndexOf("SmaaBlendWeightsPass") < passNames.IndexOf("SmaaPass"));
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000", Justification = "The host-owned WebGPU device disposes its bridge during host shutdown.")]
    public void RenderGraph_TemporalUpscaling_SkipsIntegerUpscaleWhenTaaEnabled()
    {
        var bridge = new NullWebGpuBridge { PreferredCanvasFormat = RHIFormat.R8G8B8A8_UNorm };
        using var host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Width = 128;
                o.Height = 128;
            })
            .UseWebGpuRHI(o =>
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
                o.EnableFxaa = o.EnableFxaaAfterTaa = true;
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
        Assert.True(passNames.IndexOf("FxaaPass") > passNames.IndexOf("PostProcessPass"));
        Assert.DoesNotContain(passNames, n => n.StartsWith("IntegerUpscalePass", StringComparison.Ordinal));
    }

    private sealed class UnsupportedReconstructionExtension : IPostProcessReconstructionExtension
    {
        public bool IsSupported(IRHIDevice device) => false;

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
