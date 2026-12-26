using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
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
public sealed class DataInterfaceGpuTests
{
    [Theory]
    [InlineData("d3d12", false)]
    [InlineData("vulkan", false)]
    [InlineData("d3d12", true)]
    [InlineData("vulkan", true)]
    public void GridTexturesDepthAndMeshAreSampledIntoResidentParticles(string backend, bool simulate)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }

        using IRhiDevice device = backend == "vulkan"
            ? new VulkanRhiDevice(new VulkanRhiOptions { InitialWidth = 64, InitialHeight = 64, EnableValidation = true })
            : new D3D12RhiDevice(new D3D12RhiOptions { InitialWidth = 64, InitialHeight = 64 });
        IShaderCompiler compiler = backend == "vulkan" ? new SpirvDxcShaderCompiler() : new DxcShaderCompiler();
        var initial = new VfxParticle
        {
            Alive = 1,
            Position = new Vector3(0.5f),
            Lifetime = 1,
            Color = Vector4.One
        };
        using var pool = new GpuParticlePool(device, [initial]);
        var gridValues = Enumerable.Range(0, 8)
            .Select(static i => new Float4(i, i * 2, i * 3, i * 4))
            .ToArray();
        using var grid = new VfxGrid3D(2, 2, 2, Vector3.Zero, 1, gridValues).Upload(device);
        using var live = simulate ? new GpuVfxGrid(device, 2, 2, 2, gridValues) : null;
        VfxMeshVertex[] vertices =
        [
            new() { Position = new Vector3(0, 0, 0), Normal = Vector3.Zero },
            new() { Position = new Vector3(1, 2, 3), Normal = Vector3.One },
            new() { Position = new Vector3(2, 3, 4), Normal = new Vector3(0, 0.75f, 0) }
        ];
        using var mesh = new GpuVfxMesh(device, vertices, [2, 1, 0]);

        var color = device.CreateTexture(new RhiTextureDesc(1, 1, RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst, DebugName: "VfxColorInput"));
        var depth = device.CreateTexture(new RhiTextureDesc(1, 1, RhiFormat.D32_Float,
            RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource, DebugName: "VfxDepthInput"));
        var pipeline = ShaderPipelineFactory.CreateCompute(device, compiler, VfxShaders.DataInterfaceProbe,
            VfxShaders.DataInterfaceProbeProgram);
        var readback = device.CreateBuffer(new RhiBufferDesc(64, RhiBufferUsage.CopyDst, RhiHeapType.Readback));
        var advect = simulate ? ShaderPipelineFactory.CreateCompute(device, compiler, GridAdvect.Module, GridAdvect.Pass) : default;
        try
        {
            device.UploadTexture2D(color, [64, 128, 192, 255], 1, 1);
            device.FlushTextureUploads();
            device.BeginFrame();
            var commands = device.AcquireCommandList();
            live?.Dispatch(commands, advect, new VfxGridFrame { DeltaTime = 1, Control0 = new Float4(1, 0, 0, 0) });
            commands.SetRenderTargets([], depth);
            commands.ClearDepthStencil(depth, 0.375f);
            commands.ResourceBarrier([RhiResourceBarrier.Transition(depth, RhiResourceState.DepthWrite, RhiResourceState.ShaderResource)]);
            pool.Dispatch(commands, pipeline, default, bindResources: cmd =>
            {
                if (live is null)
                {
                    grid.Bind(cmd, 1, 0, 0, 2);
                }
                else
                {
                    live.Bind(cmd, Vector3.Zero, 1, 1, 0, 0, 2);
                }
                VfxTextureBindings.BindTexture2D(cmd, 1, 1, color);
                VfxTextureBindings.BindDepthTexture2D(cmd, 1, 2, depth);
                mesh.Bind(cmd, 1, 3, 4, 2, 1);
            });
            commands.ResourceBarrier([RhiResourceBarrier.Transition(pool.Buffer, RhiResourceState.ShaderResource, RhiResourceState.CopySource)]);
            commands.CopyBuffer(readback, 0, pool.Buffer, 0, 64);
            commands.BarrierBufferForHostRead(readback);
            commands.ResourceBarrier([RhiResourceBarrier.Transition(pool.Buffer, RhiResourceState.CopySource, RhiResourceState.ShaderResource)]);
            device.Submit(commands);
            device.EndFrame();
            device.WaitIdle();

            Span<VfxParticle> actual = stackalloc VfxParticle[1];
            Assert.True(device.TryCopyReadbackBuffer(readback, MemoryMarshal.AsBytes(actual)));
            var snapshot = RenderGraphResourceInspection.CaptureBufferRange(device, readback, 16, 12, "Particle");
            Assert.True(snapshot.Succeeded, snapshot.Detail);
            Assert.True(snapshot.Data.Span.SequenceEqual(MemoryMarshal.AsBytes(actual).Slice(16, 12)));
            Assert.Contains("12 bytes from offset 16", snapshot.ToHtml());
            Assert.Equal(RenderGraphInspectionStatus.ReadbackUnavailable,
                RenderGraphResourceInspection.CaptureBufferRange(device, readback, 60, 8).Status);
            float mean = simulate ? 3f : 3.5f;
            Assert.Equal(new Vector3(mean, mean * 2, mean * 3), actual[0].Position);
            Assert.Equal(new Vector3(mean * 4, 2f, 0.75f), actual[0].Velocity);
            Assert.InRange(actual[0].Color.X, 64f / 255f - 0.001f, 64f / 255f + 0.001f);
            Assert.InRange(actual[0].Color.Y, 128f / 255f - 0.001f, 128f / 255f + 0.001f);
            Assert.InRange(actual[0].Color.Z, 192f / 255f - 0.001f, 192f / 255f + 0.001f);
            Assert.InRange(actual[0].Color.W, 0.999f, 1f);
            Assert.Equal(0.375f, actual[0].Size, 4);
            Assert.Equal(4f, actual[0].Rotation, 4);
            Assert.Equal(1u, actual[0].Alive);
            if (device is VulkanRhiDevice vk)
            {
                Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
            }
        }
        finally
        {
            device.WaitIdle();
            device.DestroyBuffer(readback);
            if (simulate)
            {
                device.DestroyPipeline(advect);
            }
            device.DestroyPipeline(pipeline);
            device.DestroyTexture(depth);
            device.DestroyTexture(color);
        }
    }
}
