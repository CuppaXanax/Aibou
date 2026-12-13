using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Unit tests for hardware ray tracing RHI contracts, pure-C# shader generation (HLSL SM 6.5 &amp; WGSL fallback),
/// and graceful fallback when the active device does not support ray tracing.
/// </summary>
public sealed class RayTracingTests
{
    [Fact]
    public void RhiRayTracingInstance_HasValidBlittableLayout()
    {
        var transform = Matrix4x4.CreateTranslation(1f, 2f, 3f);
        var blas = new RhiAccelerationStructureHandle(42u);
        var instance = new RhiRayTracingInstance
        {
            Transform = transform,
            InstanceId = 7u,
            InstanceMask = 0xFF,
            BlasHandle = blas
        };

        Assert.True(Unsafe.SizeOf<RhiRayTracingInstance>() >= Unsafe.SizeOf<Matrix4x4>() + sizeof(uint) + sizeof(byte) + Unsafe.SizeOf<RhiAccelerationStructureHandle>());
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
    public void RayTracedShadowsShader_GeneratesValidHlslSm65AndWgslFallback()
    {
        string hlsl = RayTracedShadowsShader.Hlsl;
        string wgsl = RayTracedShadowsShader.Wgsl;

        Assert.Contains("RaytracingAccelerationStructure", hlsl, StringComparison.Ordinal);
        Assert.Contains("BindlessAccel_space7", hlsl, StringComparison.Ordinal);
        Assert.Contains("BindlessRwTextures_float4_space2", hlsl, StringComparison.Ordinal);
        Assert.Contains("RayQuery<RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH | RAY_FLAG_SKIP_CLOSEST_HIT_SHADER>", hlsl, StringComparison.Ordinal);
        Assert.Contains("TraceRayInline", hlsl, StringComparison.Ordinal);
        Assert.Contains("Proceed()", hlsl, StringComparison.Ordinal);
        Assert.Contains("COMMITTED_TRIANGLE_HIT", hlsl, StringComparison.Ordinal);

        Assert.Contains("aibou_trace_shadow_ray", wgsl, StringComparison.Ordinal);
        Assert.Contains("return false;", wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("RaytracingAccelerationStructure", wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("RayQuery<", wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void RayTracedReflectionsShader_GeneratesValidHlslSm65AndWgslFallback()
    {
        string hlsl = RayTracedReflectionsShader.Hlsl;
        string wgsl = RayTracedReflectionsShader.Wgsl;

        Assert.Contains("RaytracingAccelerationStructure", hlsl, StringComparison.Ordinal);
        Assert.Contains("struct RayQueryHit", hlsl, StringComparison.Ordinal);
        Assert.Contains("RayQuery<RAY_FLAG_NONE>", hlsl, StringComparison.Ordinal);
        Assert.Contains("TraceRayInline", hlsl, StringComparison.Ordinal);
        Assert.Contains("Proceed()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedRayT()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedInstanceID()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedPrimitiveIndex()", hlsl, StringComparison.Ordinal);
        Assert.Contains("CommittedTriangleBarycentrics()", hlsl, StringComparison.Ordinal);

        Assert.Contains("struct RayQueryHit", wgsl, StringComparison.Ordinal);
        Assert.Contains("aibou_trace_closest_hit_ray", wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("RaytracingAccelerationStructure", wgsl, StringComparison.Ordinal);
        Assert.DoesNotContain("RayQuery<", wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void RendererSubsystem_SkipsRayTracingPassesGracefully_WhenDeviceDoesNotSupportRayTracing()
    {
        using var bridge = new NullWebGpuBridge();
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions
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

        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        using var renderer = new RendererSubsystem(
            options,
            device,
            compiler: new PrecompiledWgslShaderCompiler(),
            content: content,
            graphEmitter: new WgslGraphEmitter());

        var builder = new AibouHostBuilder();
        builder.AddSingleton<IRhiDevice>(device);
        builder.AddSingleton(content);
        builder.AddSingleton<IContentManager>(content);
        builder.AddSingleton(options);
        builder.AddSubsystem(_ => renderer);

        using IAibouHost host = builder.Build();
        host.Start();
        host.RunFrames(2);

        Assert.DoesNotContain(renderer.RenderGraphPasses, p => p.Name == "RayTracedShadowsPass");
        Assert.DoesNotContain(renderer.RenderGraphPasses, p => p.Name == "RayTracedReflectionsPass");
    }
}
