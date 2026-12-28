using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Unit tests for hardware ray tracing RHI contracts, pure-C# shader generation (HLSL SM 6.5 and target availability),
/// and graceful fallback when the active device does not support ray tracing.
/// </summary>
public sealed class RayTracingTests
{
    [Fact]
    public void RHIRayTracingInstance_HasValidBlittableLayout()
    {
        var transform = Matrix4x4.CreateTranslation(1f, 2f, 3f);
        var blas = new RHIAccelerationStructureHandle(42u);
        var instance = new RHIRayTracingInstance
        {
            Transform = transform,
            InstanceId = 7u,
            InstanceMask = 0xFF,
            BlasHandle = blas
        };

        Assert.True(Unsafe.SizeOf<RHIRayTracingInstance>() >= Unsafe.SizeOf<Matrix4x4>() + sizeof(uint) + sizeof(byte) + Unsafe.SizeOf<RHIAccelerationStructureHandle>());
        Assert.Equal(transform, instance.Transform);
        Assert.Equal(7u, instance.InstanceId);
        Assert.Equal((byte)0xFF, instance.InstanceMask);
        Assert.Equal(blas, instance.BlasHandle);
    }

    [Fact]
    public void RendererOptions_RayTracingDefaults_AreOptIn()
    {
        var options = new RendererOptions();

        Assert.False(options.EnableRayTracedShadows);
        Assert.False(options.EnableRayTracedReflections);
        Assert.Equal(0.02f, options.RtShadowBias);
        Assert.Equal(128f, options.RtShadowMaxDistance);
        Assert.Equal(0.5f, options.RtReflectionIntensity);
    }

    [Fact]
    public void RayTracedShadowsShader_GeneratesHlslAndDeclaresRequiredCapabilities()
    {
        GeneratedShaderModule module = RayTracedShadowsShader.Module;
        string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)!.Source;

        Assert.Equal(ShaderTargets.Hlsl, module.Targets);
        Assert.Equal(ShaderFeature.RayTracing | ShaderFeature.BindlessResources, module.RequiredFeatures);
        Assert.Null(module.GetArtifact(ShaderLanguage.Wgsl));
        Assert.Contains("RaytracingAccelerationStructure", hlsl, StringComparison.Ordinal);
        Assert.Contains("BindlessAccel_space9", hlsl, StringComparison.Ordinal);
        Assert.Contains("BindlessRwTextures_float4_space2", hlsl, StringComparison.Ordinal);
        Assert.Contains("RayQuery<RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH | RAY_FLAG_SKIP_CLOSEST_HIT_SHADER>", hlsl, StringComparison.Ordinal);
        Assert.Contains("TraceRayInline", hlsl, StringComparison.Ordinal);
        Assert.Contains("Proceed()", hlsl, StringComparison.Ordinal);
        Assert.Contains("COMMITTED_TRIANGLE_HIT", hlsl, StringComparison.Ordinal);
    }

    [Fact]
    public void RayTracedReflectionsShader_GeneratesHlslAndDeclaresRequiredCapabilities()
    {
        GeneratedShaderModule module = RayTracedReflectionsShader.Module;
        string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)!.Source;

        Assert.Equal(ShaderTargets.Hlsl, module.Targets);
        Assert.Equal(ShaderFeature.RayTracing | ShaderFeature.BindlessResources, module.RequiredFeatures);
        Assert.Null(module.GetArtifact(ShaderLanguage.Wgsl));
        Assert.Contains("RaytracingAccelerationStructure", hlsl, StringComparison.Ordinal);
        Assert.Contains("struct RayQueryHit", hlsl, StringComparison.Ordinal);
        Assert.Contains("RayQuery<RAY_FLAG_NONE>", hlsl, StringComparison.Ordinal);
        Assert.Contains("TraceRayInline", hlsl, StringComparison.Ordinal);
        Assert.Contains("Proceed()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedRayT()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedInstanceID()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedPrimitiveIndex()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedTriangleBarycentrics()", hlsl, StringComparison.Ordinal);
    }

    [Fact]
    public void RendererSubsystem_SkipsRayTracingPassesGracefully_WhenDeviceDoesNotSupportRayTracing()
    {
        using var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 64,
            InitialHeight = 64,
            Bridge = bridge
        });
        Assert.False(device.Capabilities.SupportsRayTracing);

        var options = new RendererOptions
        {
            Width = 64,
            Height = 64,
            EnableRayTracedShadows = true,
            EnableRayTracedReflections = true
        };
        options.AddPathTracing();

        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        using var renderer = new RendererSubsystem(
            options,
            device,
            compiler: new PrecompiledWgslShaderCompiler(),
            content: content,
            graphEmitter: new WgslGraphEmitter());

        var builder = new AibouHostBuilder();
        builder.AddSingleton<IRHIDevice>(device);
        builder.AddSingleton(content);
        builder.AddSingleton<IContentManager>(content);
        builder.AddSingleton(options);
        builder.AddSubsystem(_ => renderer);

        using IAibouHost host = builder.Build();
        host.Start();
        host.RunFrames(2);

        Assert.DoesNotContain(renderer.RenderGraphPasses, p => p.Name == "RayTracedShadowsPass");
        Assert.DoesNotContain(renderer.RenderGraphPasses, p => p.Name == "RayTracedReflectionsPass");
        using IRayScene fallback = renderer.CreateRayScene([], RayBackend.PreferHardware, out string? reason);
        Assert.IsType<CpuRayScene>(fallback);
        Assert.Contains(device.BackendName, reason, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => renderer.CreateRayScene([], RayBackend.Hardware, out _));
    }

    [Fact]
    public void StandaloneQueries_AreCookedOnlyForRequestedHardwareTiers()
    {
        var options = new RendererOptions { UseDefault3DPasses = false };
        var hardware = new RendererShaderTier("ray", rayTracing: true, shaderModel66: true);
        var baseline = new RendererShaderTier("base", shaderModel66: true);
        bool IncludesQuery(RendererShaderTier tier) =>
            RendererBuiltInShaderRequests.ForRenderer(options, tier, RHIShaderTarget.Hlsl6_6)
                .Any(request => request.EntryPoint == "HardwareRayQueryCS");

        Assert.False(IncludesQuery(hardware));
        options.EnableRayQueries = true;
        options.AddPathTracing();
        Assert.True(IncludesQuery(hardware));
        Assert.False(IncludesQuery(baseline));
    }
}
