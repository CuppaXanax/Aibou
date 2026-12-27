using System.Runtime.InteropServices;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.Shaders;
using Aibou.VFX;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class VFXMemoryGpuTests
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

        using IRHIDevice device = backend == "vulkan"
            ? new VulkanRHIDevice(new VulkanRHIOptions { EnableValidation = true })
            : new D3D12RHIDevice(new D3D12RHIOptions());
        Assert.True(device.Capabilities.MemoryTopology is RHIMemoryTopology.Unified or RHIMemoryTopology.Discrete);

        const int particleCount = 64;
        VFXMemoryEstimate estimate = VFXMemoryEstimate.ForParticles(particleCount);
        var budget = new VFXMemoryBudget(estimate.ResidentBytes, estimate.DispatchBandwidthBytes);
        var initial = new VFXParticle[particleCount];
        initial[0] = new VFXParticle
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
        VFXKernel vortex = VFXShaders.VortexKernel;
        RHIPipelineHandle pipeline = ShaderPipelineFactory.CreateCompute(device, compiler, vortex.Module, vortex.Program);
        RHIBufferHandle readback = default;
        try
        {
            readback = device.CreateBuffer(new RHIBufferDesc(
                estimate.ResidentBytes, RHIBufferUsage.CopyDst, RHIHeapType.Readback));
            device.BeginFrame();
            var commands = device.AcquireCommandList();
            pool.Dispatch(commands, pipeline, new VFXFrame { DeltaTime = 0.25f });
            commands.ResourceBarrier([
                RHIResourceBarrier.Transition(pool.Buffer, RHIResourceState.ShaderResource, RHIResourceState.CopySource)
            ]);
            commands.CopyBuffer(readback, 0, pool.Buffer, 0, estimate.ResidentBytes);
            commands.BarrierBufferForHostRead(readback);
            commands.ResourceBarrier([
                RHIResourceBarrier.Transition(pool.Buffer, RHIResourceState.CopySource, RHIResourceState.ShaderResource)
            ]);
            device.Submit(commands);
            device.EndFrame();
            device.WaitIdle();

            var actual = new VFXParticle[particleCount];
            Assert.True(device.TryCopyReadbackBuffer(readback, MemoryMarshal.AsBytes(actual.AsSpan())));
            Assert.Equal(0.25f, actual[0].Age, 5);
            Assert.Equal(0.25f, actual[0].Position.X, 5);
            Assert.Equal(estimate.DispatchBandwidthBytes, budget.BandwidthBytesThisFrame);
            if (device is VulkanRHIDevice vulkan)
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
