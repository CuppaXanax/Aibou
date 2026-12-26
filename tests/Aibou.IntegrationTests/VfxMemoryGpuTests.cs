using System.Runtime.InteropServices;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Shaders;
using Aibou.Vfx;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class VfxMemoryGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void ReportsMemoryTopologyEnforcesBudgetsAndAccessesParticleBuffer(string backend)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }

        using IRhiDevice device = backend == "vulkan"
            ? new VulkanRhiDevice(new VulkanRhiOptions { EnableValidation = true })
            : new D3D12RhiDevice(new D3D12RhiOptions());
        Assert.True(device.Capabilities.MemoryTopology is RhiMemoryTopology.Unified or RhiMemoryTopology.Discrete);

        const int particleCount = 64;
        VfxMemoryEstimate estimate = VfxMemoryEstimate.ForParticles(particleCount);
        var budget = new VfxMemoryBudget(estimate.ResidentBytes, estimate.DispatchBandwidthBytes);
        var initial = new VfxParticle[particleCount];
        initial[0] = new VfxParticle
        {
            Alive = 1,
            Lifetime = 2f,
            Velocity = new System.Numerics.Vector3(1f, 0f, 0f),
            Size = 1f,
            Color = System.Numerics.Vector4.One
        };
        using var pool = new GpuParticlePool(device, initial, budget);
        Assert.Equal(estimate.ResidentBytes, budget.ResidentBytesInUse);
        Assert.Throws<InvalidOperationException>(() => new GpuParticlePool(device, initial, budget));
        Assert.Equal(estimate.ResidentBytes, budget.ResidentBytesInUse);

        IShaderCompiler compiler = backend == "vulkan" ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();
        VfxKernel vortex = VfxShaders.VortexKernel;
        RhiPipelineHandle pipeline = ShaderPipelineFactory.CreateCompute(device, compiler, vortex.Module, vortex.Program);
        RhiBufferHandle readback = default;
        try
        {
            readback = device.CreateBuffer(new RhiBufferDesc(
                estimate.ResidentBytes, RhiBufferUsage.CopyDst, RhiHeapType.Readback));
            device.BeginFrame();
            var commands = device.AcquireCommandList();
            pool.Dispatch(commands, pipeline, new VfxFrame { DeltaTime = 0.25f });
            commands.ResourceBarrier([
                RhiResourceBarrier.Transition(pool.Buffer, RhiResourceState.ShaderResource, RhiResourceState.CopySource)
            ]);
            commands.CopyBuffer(readback, 0, pool.Buffer, 0, estimate.ResidentBytes);
            commands.BarrierBufferForHostRead(readback);
            commands.ResourceBarrier([
                RhiResourceBarrier.Transition(pool.Buffer, RhiResourceState.CopySource, RhiResourceState.ShaderResource)
            ]);
            device.Submit(commands);
            device.EndFrame();
            device.WaitIdle();

            var actual = new VfxParticle[particleCount];
            Assert.True(device.TryCopyReadbackBuffer(readback, MemoryMarshal.AsBytes(actual.AsSpan())));
            Assert.Equal(0.25f, actual[0].Age, 5);
            Assert.Equal(0.25f, actual[0].Position.X, 5);
            Assert.Equal(estimate.DispatchBandwidthBytes, budget.BandwidthBytesThisFrame);
            if (device is VulkanRhiDevice vulkan)
            {
                Assert.Equal(0, vulkan.ValidationErrorCount);
            }
        }
        finally
        {
            device.WaitIdle();
            if (readback.IsValid)
            {
                device.DestroyBuffer(readback);
            }
            device.DestroyPipeline(pipeline);
        }
    }
}
