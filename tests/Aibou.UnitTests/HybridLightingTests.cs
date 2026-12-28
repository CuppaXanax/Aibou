using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class HybridLightingTests
{
    [Fact]
    public void PresetsCanSwitchBetweenReconstructedAndNativeWithoutStaleExtents()
    {
        RendererOptions options = new();
        foreach (HybridLightingMode mode in Enum.GetValues<HybridLightingMode>())
        {
            HybridLightingBudget.Configure1080p(options, mode);
            options.Validate();
            Assert.Equal(mode is HybridLightingMode.Performance or HybridLightingMode.Quality, options.UseTemporalUpscaling);
            var budget = Assert.IsType<HybridLightingBudget>(options.HybridLighting);
            Assert.InRange(budget.Bounces, 2u, 4u);
            Assert.Equal(mode == HybridLightingMode.Cinematic, budget.Width == options.RenderWidth);
            options.HybridLighting = budget with { Width = options.RenderWidth + 1 };
            Assert.Throws<ArgumentException>(options.Validate);
            options.HybridLighting = budget with { RefreshPeriod = 3 };
            Assert.Throws<ArgumentException>(options.Validate);
        }
    }

    [Fact]
    public void StablePixelsRefreshOncePerCycleButMotionDisocclusionAndErrorOverrideCadence()
    {
        for (uint pixel = 0; pixel < 64; pixel++)
        {
            int sampled = 0;
            for (uint frame = 0; frame < 8; frame++)
            {
                if (HybridSampling.RefreshReceiver(pixel, frame, 8, 12, 0, 0))
                {
                    sampled++;
                }
                Assert.True(HybridSampling.RefreshReceiver(pixel, frame, 8, 0, 0, 0));
                Assert.True(HybridSampling.RefreshReceiver(pixel, frame, 8, 12, 2, 0));
                Assert.True(HybridSampling.RefreshReceiver(pixel, frame, 8, 12, 0, 0.5f));
            }
            Assert.Equal(1, sampled);
        }
    }

    [Fact]
    public void TemporalReservoirReweightsPreviousWinnerAtCurrentReceiver()
    {
        Float4 state = HybridSampling.UpdateReservoir(default, 0, 1, 2, 1, 0);
        state = HybridSampling.UpdateReservoir(state, 1, 3, 2, 1, 0.5f);
        Assert.Equal(1f, state.x);
        Assert.Equal(4f, HybridSampling.ReservoirWeight(state) * state.w, 5);
        Float4 fresh = HybridSampling.UpdateReservoir(default, 0, 2, 2, 1, 0);
        Float4 merged = HybridSampling.UpdateReservoir(fresh, 1, 0, HybridSampling.ReservoirWeight(state), 2, 0);
        Assert.Equal(0f, merged.x);
        Assert.Equal(4f / 3f, HybridSampling.ReservoirWeight(merged) * merged.w, 5);
    }

    [Fact]
    public void ResolvePreservesRasterDetailAcrossDepthDiscontinuities()
    {
        Float4 near = new(0, 0, 1, 2);
        Float4 far = new(0, 0, 1, 10);
        Float4[] target = [new(1), new(1), new(1), new(1), new(1)];
        try
        {
            HybridGiResolveShader.Constants = new() { Width = 2, Height = 1, RasterWidth = 5, RasterHeight = 1 };
            HybridGiResolveShader.NormalDepth = new(new Float4[] { near, near, far, far, default }, 5, 1);
            HybridGiResolveShader.Geometry = new(new Float4[] { near, far }, 2, 1);
            HybridGiResolveShader.Color = new(new Float4[] { new(1, 0, 0, 1), new(0, 1, 0, 1) }, 2, 1);
            HybridGiResolveShader.Hdr = new(target, 5);
            for (uint i = 0; i < 5; i++)
            {
                HybridGiResolveShader.HybridGiResolveCS(new UInt3(i, 0, 0));
            }
            Assert.True(target[1].x > 1 && target[1].y == 1);
            Assert.True(target[2].x == 1 && target[2].y > 1);
            Assert.Equal(1f, target[4].x);
            Assert.Equal(1f, target[4].y);
        }
        finally
        {
            HybridGiResolveShader.Constants = default;
            HybridGiResolveShader.NormalDepth = default;
            HybridGiResolveShader.Geometry = default;
            HybridGiResolveShader.Color = default;
            HybridGiResolveShader.Hdr = default;
        }
    }

    [Fact]
    public void NativeResolveSharesIndirectLightOnlyAcrossMatchingSurfaces()
    {
        Float4 near = new(0, 0, 1, 2);
        Float4 far = new(0, 0, 1, 10);
        Float4[] target = [new(1), new(1), new(1)];
        try
        {
            HybridGiResolveShader.Constants = new() { Width = 3, Height = 1, RasterWidth = 3, RasterHeight = 1 };
            HybridGiResolveShader.NormalDepth = new(new Float4[] { near, near, far }, 3, 1);
            HybridGiResolveShader.Geometry = HybridGiResolveShader.NormalDepth;
            HybridGiResolveShader.Color = new(new Float4[] { new(1, 0, 0, 1), default, new(0, 1, 0, 1) }, 3, 1);
            HybridGiResolveShader.Hdr = new(target, 3);
            HybridGiResolveShader.HybridGiResolveCS(new UInt3(1, 0, 0));
            Assert.InRange(target[1].x, 1.14f, 1.16f);
            Assert.Equal(1f, target[1].y);
        }
        finally
        {
            HybridGiResolveShader.Constants = default;
            HybridGiResolveShader.NormalDepth = default;
            HybridGiResolveShader.Geometry = default;
            HybridGiResolveShader.Color = default;
            HybridGiResolveShader.Hdr = default;
        }
    }

    [Fact]
    public void ResolveRejectsBrightRadianceAcrossClosedDepthAndNormalEdges()
    {
        Float4 near = new(0, 0, 1, 2);
        Float4 wall = new(0, 1, 0, 2);
        Float4[] target = [new(1), new(1), new(1)];
        try
        {
            HybridGiResolveShader.Constants = new() { Width = 3, Height = 1, RasterWidth = 3, RasterHeight = 1 };
            HybridGiResolveShader.NormalDepth = new(new Float4[] { near, near, wall }, 3, 1);
            HybridGiResolveShader.Geometry = HybridGiResolveShader.NormalDepth;
            HybridGiResolveShader.Color = new(new Float4[] { default, default, new(100, 100, 100, 1) }, 3, 1);
            HybridGiResolveShader.Hdr = new(target, 3);
            HybridGiResolveShader.HybridGiResolveCS(new UInt3(1, 0, 0));
            Assert.Equal(new Float4(1), target[1]);
        }
        finally
        {
            HybridGiResolveShader.Constants = default;
            HybridGiResolveShader.NormalDepth = default;
            HybridGiResolveShader.Geometry = default;
            HybridGiResolveShader.Color = default;
            HybridGiResolveShader.Hdr = default;
        }
    }

    [Fact]
    public void HybridEntriesCompileOffline()
    {
        var requests = new List<ShaderCompileRequest>
        {
            HybridGiResolveShader.Module.CreateShaderCompileRequest(RHIShaderTarget.Hlsl6_6,
                HybridGiResolveShader.Entries.HybridGiResolveCS, "HybridResolve")
        };
        foreach (var define in new[] { "AIBOU_RAY_QUERY", "AIBOU_COMPUTE_TRAVERSAL" })
        {
            ShaderCompileRequest request = WavefrontShader.Module.CreateShaderCompileRequest(RHIShaderTarget.Hlsl6_6,
                WavefrontShader.Entries.WavefrontCS, "HybridTrace", new Dictionary<string, string> { [define] = "1" });
            string generated = WavefrontShader.Module.GetArtifact(ShaderLanguage.Hlsl)!.Source;
            Assert.Contains("WorldRadianceCacheReadIndex", generated, StringComparison.Ordinal);
            Assert.Contains("WorldRadianceCacheStagingIndex", generated, StringComparison.Ordinal);
            Assert.Contains("IsCacheEntryCompatible", generated, StringComparison.Ordinal);
            Assert.Contains("historyMin", generated, StringComparison.Ordinal);
            requests.Add(request);
        }
        string cache = Path.Combine(AppContext.BaseDirectory, "hybrid-lighting-cache");
        try
        {
            var spirv = new SpirvDxcShaderCompiler(cacheDirectory: Path.Combine(cache, "spirv"));
            foreach (var request in requests)
            {
                if (OperatingSystem.IsWindowsVersionAtLeast(10))
                {
                    var dxc = new DxcShaderCompiler(cacheDirectory: Path.Combine(cache, "dxil"));
                    Assert.NotEmpty(dxc.Compile(request).Bytecode);
                }
                Assert.NotEmpty(spirv.Compile(request).Bytecode);
            }
        }
        finally
        {
            if (Directory.Exists(cache))
            {
                Directory.Delete(cache, recursive: true);
            }
        }
    }
}
