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
public sealed class GridComputeGpuTests
{
    [Theory]
    [InlineData("d3d12", 17, 13, 1)]
    [InlineData("vulkan", 17, 13, 1)]
    [InlineData("d3d12", 9, 7, 5)]
    [InlineData("vulkan", 9, 7, 5)]
    public void GeneratedGridKernelsMatchCpuAcrossMultipleSteps(string backend, int width, int height, int depth)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }

        using IRHIDevice device = backend == "vulkan"
            ? new VulkanRHIDevice(new VulkanRHIOptions { InitialWidth = 64, InitialHeight = 64, EnableValidation = true })
            : new D3D12RHIDevice(new D3D12RHIOptions { InitialWidth = 64, InitialHeight = 64 });
        IShaderCompiler compiler = backend == "vulkan" ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();

        int cellCount = width * height * depth;
        var initial = new Float4[cellCount];
        for (int z = 0; z < depth; z++)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = (z * height + y) * width + x;
                    float hot = (x == width / 2 && y == height / 2 && z == depth / 2) ? 12.0f : 0.0f;
                    initial[idx] = new Float4(hot + x * 0.1f, y * 0.2f, z * 0.3f, 1.0f);
                }
            }
        }

        var cpuGrid = new VFXGrid(width, height, depth, initial);
        var estimate = VFXMemoryEstimate.ForGrid(width, height, depth, readsPerCell: 8);
        var budget = new VFXMemoryBudget(estimate.ResidentBytes, estimate.DispatchBandwidthBytes * 5);
        using var gpuGrid = new GpuVFXGrid(device, width, height, depth, initial, budget, readsPerCell: 8);
        Assert.Equal(estimate.ResidentBytes, budget.ResidentBytesInUse);
        var diffusion = VFXShaders.GridDiffusionKernel;
        var diffusePipeline = ShaderPipelineFactory.CreateCompute(device, compiler, diffusion.Module, diffusion.Program);
        var advectPipeline = ShaderPipelineFactory.CreateCompute(device, compiler, GridAdvect.Module, GridAdvect.Pass);
        ulong bytes = (ulong)cellCount * 16UL;
        var readback = device.CreateBuffer(new RHIBufferDesc(bytes, RHIBufferUsage.CopyDst, RHIHeapType.Readback));
        try
        {
            var frame = new VFXGridFrame
            {
                Time = 0.25f,
                DeltaTime = 0.12f,
                Control0 = new Float4(0.8f, 0.05f, 0.3f, 0.0f),
                Control1 = new Float4(0.05f, 0.0f, 0.0f, 0.0f)
            };

            var stack = new VFXGridKernelStack()
                .Then(diffusion, substeps: 3)
                .Then(GridAdvect.Kernel, substeps: 2, controls: static (input, step) =>
                {
                    input.Control0 = new Float4(1.2f + 0.3f * step, -0.6f, 0.4f, 0.0f);
                    return input;
                })
                .Bind(kernel => kernel == diffusion ? diffusePipeline : advectPipeline);

            device.BeginFrame();
            var cmd = device.AcquireCommandList();
            stack.Dispatch(cmd, gpuGrid, frame);
            Assert.Equal(budget.MaxBandwidthBytesPerFrame, budget.BandwidthBytesThisFrame);
            Assert.Throws<InvalidOperationException>(() => gpuGrid.BeginWrite(cmd));
            stack.Run(cpuGrid, frame);

            cmd.ResourceBarrier([RHIResourceBarrier.Transition(gpuGrid.Current, RHIResourceState.ShaderResource, RHIResourceState.CopySource)]);
            cmd.CopyBuffer(readback, 0, gpuGrid.Current, 0, bytes);
            cmd.BarrierBufferForHostRead(readback);
            cmd.ResourceBarrier([RHIResourceBarrier.Transition(gpuGrid.Current, RHIResourceState.CopySource, RHIResourceState.ShaderResource)]);
            device.Submit(cmd);
            device.EndFrame();
            device.WaitIdle();

            var actual = new Float4[cellCount];
            Assert.True(device.TryCopyReadbackBuffer(readback, MemoryMarshal.AsBytes(actual.AsSpan())));
            ReadOnlySpan<Float4> expected = cpuGrid.Current;
            for (int i = 0; i < cellCount; i++)
            {
                Assert.InRange(MathF.Abs(expected[i].x - actual[i].x), 0f, 0.001f);
                Assert.InRange(MathF.Abs(expected[i].y - actual[i].y), 0f, 0.001f);
                Assert.InRange(MathF.Abs(expected[i].z - actual[i].z), 0f, 0.001f);
                Assert.InRange(MathF.Abs(expected[i].w - actual[i].w), 0f, 0.001f);
            }

            if (device is VulkanRHIDevice vk)
            {
                Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
            }
        }
        finally
        {
            device.WaitIdle();
            device.DestroyBuffer(readback);
            device.DestroyPipeline(advectPipeline);
            device.DestroyPipeline(diffusePipeline);
        }
    }
}
