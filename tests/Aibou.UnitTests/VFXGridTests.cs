using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.RHI;
using Aibou.Shaders;
using Aibou.VFX;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VFXGridTests
{
    [Fact]
    public void CpuGrid_LayoutIsXFastest_AndSamplingClamps2DAnd3D()
    {
        var grid2d = new VFXGrid(3, 2);
        Assert.Equal(3, grid2d.Width);
        Assert.Equal(2, grid2d.Height);
        Assert.Equal(1, grid2d.Depth);
        Assert.Equal(6, grid2d.Count);

        grid2d[0, 0] = new Float4(0f, 10f, 0f, 1f);
        grid2d[1, 0] = new Float4(2f, 10f, 0f, 1f);
        grid2d[0, 1] = new Float4(0f, 20f, 0f, 1f);
        grid2d[1, 1] = new Float4(2f, 20f, 0f, 1f);
        // X-fastest flat index: (z * Height + y) * Width + x
        Assert.Equal(2f, grid2d.Current[1].x);
        Assert.Equal(20f, grid2d.Current[3].y);

        Float4 mid2d = grid2d.Sample(new Float3(0.5f, 0.5f, 42f));
        Assert.Equal(1f, mid2d.x, 5);
        Assert.Equal(15f, mid2d.y, 5);

        Float4 clamped = grid2d.Sample(new Float3(-5f, -5f, -5f));
        Assert.Equal(0f, clamped.x, 5);
        Assert.Equal(10f, clamped.y, 5);

        var grid3d = new VFXGrid(2, 2, 2);
        grid3d[0, 0, 0] = new Float4(0f, 0f, 0f, 0f);
        grid3d[1, 0, 0] = new Float4(2f, 0f, 0f, 0f);
        grid3d[0, 1, 0] = new Float4(0f, 4f, 0f, 0f);
        grid3d[1, 1, 0] = new Float4(2f, 4f, 0f, 0f);
        grid3d[0, 0, 1] = new Float4(0f, 0f, 8f, 0f);
        grid3d[1, 0, 1] = new Float4(2f, 0f, 8f, 0f);
        grid3d[0, 1, 1] = new Float4(0f, 4f, 8f, 0f);
        grid3d[1, 1, 1] = new Float4(2f, 4f, 8f, 0f);
        Float4 mid3d = grid3d.Sample(new Float3(0.5f, 0.5f, 0.5f));
        Assert.Equal(1f, mid3d.x, 5);
        Assert.Equal(2f, mid3d.y, 5);
        Assert.Equal(4f, mid3d.z, 5);
    }

    [Fact]
    public void DiffusionKernel_Evaluates2DAnd3DMultiStepWithoutAllocating()
    {
        Assert.Equal(64, Unsafe.SizeOf<VFXGridFrame>());
        var grid = new VFXGrid(5, 5, 3);
        grid[2, 2, 1] = new Float4(10f, 0f, 0f, 1f);
        float initialSum = SumX(grid.Current);

        var frame = new VFXGridFrame
        {
            DeltaTime = 0.05f,
            Control0 = new Float4(1.0f, 0.0f, 0.0f, 0.0f)
        };
        grid.Step(VFXShaders.GridDiffusionKernel, frame, steps: 4);

        // Zero-flux clamped boundaries conserve total mass when decay is 0.
        Assert.Equal(initialSum, SumX(grid.Current), 4);
        Assert.True(grid[2, 2, 1].x < 10f);
        Assert.True(grid[1, 2, 1].x > 0f);
        Assert.True(grid[3, 2, 1].x > 0f);
        Assert.True(grid[2, 1, 1].x > 0f);
        Assert.True(grid[2, 2, 0].x > 0f);
        Assert.True(grid[2, 2, 2].x > 0f);

        var stack = new VFXGridKernelStack().Then(VFXShaders.GridDiffusionKernel, substeps: 2, static (input, step) =>
        {
            input.Control0.y = step == 1 ? 0.1f : 0f;
            return input;
        });

        AllocationGate.AssertZeroAllocation(() =>
        {
            grid.Step(VFXShaders.GridDiffusionKernel, frame);
            stack.Run(grid, frame);
        });
    }

    [Fact]
    public void CpuKernel_RejectsInvalidArgumentsAndOutOfContextReads()
    {
        Assert.Throws<InvalidOperationException>(() => VFXGridRuntime.Read(0, 0, 0));
        Assert.Throws<InvalidOperationException>(() => VFXGridRuntime.Sample(new Float3(0f, 0f, 0f)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VFXGrid(0, 2, 1));
        Assert.Throws<ArgumentException>(() => new VFXGrid(2, 2, 1, new Float4[3]));

        var buf = new Float4[4];
        Assert.Throws<ArgumentException>(() =>
            VFXShaders.GridDiffusionKernel.Run(buf, buf, 2, 2, 1, default));
    }

    [Fact]
    public void GpuVFXGrid_RecordsPingPongTransitionsSwapsAndMultiStepDispatches()
    {
        using var device = new RecordingRHIDevice();
        var cmd = new RecordingRHICommandList();
        var initial = new Float4[9 * 5 * 2];
        initial[0] = new Float4(1f, 2f, 3f, 4f);

        using (var grid = new GpuVFXGrid(device, 9, 5, 2, initial))
        {
            Assert.Equal(9, grid.Width);
            Assert.Equal(5, grid.Height);
            Assert.Equal(2, grid.Depth);
            Assert.Equal(2, device.CreatedBuffers.Count);
            Assert.All(device.CreatedBuffers, b =>
            {
                Assert.Equal(90UL * 16UL, b.Desc.SizeBytes);
                Assert.Equal(16u, b.Desc.StructureStrideBytes);
                Assert.True((b.Desc.Usage & (RHIBufferUsage.ShaderResource | RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc | RHIBufferUsage.CopyDst)) != 0);
            });
            Assert.Single(device.Uploads);
            Assert.Equal(grid.Current, device.Uploads[0].Handle);

            RHIBufferHandle bufA = grid.Current;
            RHIBufferHandle bufB = grid.Next;
            Assert.NotEqual(bufA, bufB);

            // Manual BeginWrite / EndWrite ABI: transitions Next to UAV, then back to SRV + swaps.
            grid.BeginWrite(cmd);
            Assert.Throws<InvalidOperationException>(() => grid.BeginWrite(cmd));
            Assert.Equal(2, cmd.Barriers.Count);
            Assert.Equal((bufA, RHIResourceState.Common, RHIResourceState.ShaderResource), cmd.Barriers[0]);
            Assert.Equal((bufB, RHIResourceState.Common, RHIResourceState.UnorderedAccess), cmd.Barriers[1]);

            grid.EndWrite(cmd);
            Assert.Throws<InvalidOperationException>(() => grid.EndWrite(cmd));
            Assert.Equal(3, cmd.Barriers.Count);
            Assert.Equal((bufB, RHIResourceState.UnorderedAccess, RHIResourceState.ShaderResource), cmd.Barriers[2]);
            Assert.Equal(bufB, grid.Current);
            Assert.Equal(bufA, grid.Next);

            // Multi-step Dispatch records alternating SRV/UAV bindings and advancing Time.
            cmd.Barriers.Clear();
            var pipeline = new RHIPipelineHandle(7);
            var frame = new VFXGridFrame { Time = 1.0f, DeltaTime = 0.25f, Control0 = new Float4(0.5f, 0f, 0f, 0f) };
            grid.Dispatch(cmd, pipeline, frame, steps: 3);

            Assert.Equal(3, cmd.Dispatches.Count);
            Assert.All(cmd.Dispatches, d => Assert.Equal((2u, 1u, 2u), d));
            Assert.Equal(6, cmd.Barriers.Count);
            // Step 0: writes bufA, reads bufB; Step 1: writes bufB, reads bufA; Step 2: writes bufA, reads bufB.
            Assert.Equal((bufB, bufA), (cmd.BufferBindings[0].Handle, cmd.BufferBindings[1].Handle));
            Assert.Equal((bufA, bufB), (cmd.BufferBindings[2].Handle, cmd.BufferBindings[3].Handle));
            Assert.Equal((bufB, bufA), (cmd.BufferBindings[4].Handle, cmd.BufferBindings[5].Handle));
            Assert.Equal(RHIBindingKind.ReadOnlyStorageBuffer, cmd.BufferBindings[0].Kind);
            Assert.Equal(RHIBindingKind.ReadWriteStorageBuffer, cmd.BufferBindings[1].Kind);
            Assert.Equal(bufA, grid.Current);
            Assert.Equal(bufB, grid.Next);

            Assert.Equal(1.0f, cmd.Frames[0].Time, 5);
            Assert.Equal(1.25f, cmd.Frames[1].Time, 5);
            Assert.Equal(1.50f, cmd.Frames[2].Time, 5);
            Assert.Equal(9u, cmd.Frames[0].Width);
            Assert.Equal(5u, cmd.Frames[0].Height);
            Assert.Equal(2u, cmd.Frames[0].Depth);

            // Stack dispatch records substeps cleanly.
            var stack = new VFXGridKernelStack()
                .Then(VFXShaders.GridDiffusionKernel, substeps: 2)
                .Bind(_ => pipeline);
            cmd.Dispatches.Clear();
            stack.Dispatch(cmd, grid, frame);
            Assert.Equal(2, cmd.Dispatches.Count);
        }

        Assert.Equal(2, device.DestroyedBuffers.Count);

        // Empty initial span zero-initializes the GPU buffer.
        using (var zeroed = new GpuVFXGrid(device, 4, 4, 1, ReadOnlySpan<Float4>.Empty))
        {
            Assert.Equal(2, device.Uploads.Count);
            Assert.Equal(zeroed.Current, device.Uploads[1].Handle);
            Assert.Equal(16 * 16, device.Uploads[1].ByteCount);
            Assert.All(device.Uploads[1].Bytes, b => Assert.Equal(0, b));
            zeroed.Dispose();
            Assert.Throws<ObjectDisposedException>(() => zeroed.BeginWrite(cmd));
            Assert.Throws<ObjectDisposedException>(() => zeroed.EndWrite(cmd));
        }
    }

    private static float SumX(ReadOnlySpan<Float4> cells)
    {
        float sum = 0f;
        for (int i = 0; i < cells.Length; i++)
        {
            sum += cells[i].x;
        }
        return sum;
    }

    private sealed class RecordingRHIDevice : IRHIDevice
    {
        private uint _nextBuffer = 1;
        public List<(RHIBufferHandle Handle, RHIBufferDesc Desc)> CreatedBuffers { get; } = [];
        public List<RHIBufferHandle> DestroyedBuffers { get; } = [];
        public List<(RHIBufferHandle Handle, int ByteCount, byte[] Bytes)> Uploads { get; } = [];

        public string BackendName => "Recording";
        public RHIDeviceCapabilities Capabilities { get; } = new("Recording", 0, true, 6, 6, 3, 0, 0, true, false);
        public ulong CurrentFrameIndex => 0;
        public int FrameLatency => 3;
        public bool HasSwapChain => false;
        public RHIFormat BackBufferFormat => RHIFormat.R8G8B8A8_UNorm;
        public double LastGpuFrameTimeMs => 0.0;
        public double LastFrameFenceWaitMs => 0.0;
        public ulong LastFrameUploadBytes => 0;
        public int PendingDeferredReleases => 0;
        public ReadOnlySpan<GpuPassTiming> GetLastGpuPassTimings() => ReadOnlySpan<GpuPassTiming>.Empty;

        public RHIBufferHandle CreateBuffer(in RHIBufferDesc desc)
        {
            var handle = new RHIBufferHandle(_nextBuffer++);
            CreatedBuffers.Add((handle, desc));
            return handle;
        }

        public void DestroyBuffer(RHIBufferHandle handle) => DestroyedBuffers.Add(handle);

        public void UploadBufferData<T>(RHIBufferHandle handle, ReadOnlySpan<T> data, ulong dstOffsetBytes = 0) where T : unmanaged
        {
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(data);
            Uploads.Add((handle, bytes.Length, bytes.ToArray()));
        }

        public RHITextureHandle CreateTexture(in RHITextureDesc desc) => new(1);
        public void DestroyTexture(RHITextureHandle handle) { }
        public void UploadTexture2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void UploadTextureRegion2D(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
        public void UploadTextureMip(RHITextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }
        public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc) => new(1);
        public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc) => new(1);
        public void DestroyPipeline(RHIPipelineHandle handle) { }
        public BindlessDescriptorIndex GetBindlessIndex(RHIBufferHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessIndex(RHITextureHandle handle) => new(0);
        public BindlessDescriptorIndex GetBindlessUavIndex(RHITextureHandle handle) => new(0);
        public void BeginFrame() { }
        public IRHICommandList AcquireCommandList(RHIQueueType queueType = RHIQueueType.Graphics) => throw new NotSupportedException();
        public void Submit(IRHICommandList commandList) { }
        public void EndFrame() { }
        public void WaitIdle() { }
        public void ConfigureSwapChain(nint windowHandle, uint width, uint height) { }
        public void ResizeSwapChain(uint width, uint height) { }
        public RHITextureHandle GetBackBufferTexture() => new(1);
        public void Present(bool vsync = true) { }
        public bool TryReadbackTexture2D(RHITextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }

    private sealed class RecordingRHICommandList : IRHICommandList
    {
        public List<(RHIBufferHandle Handle, RHIResourceState Before, RHIResourceState After)> Barriers { get; } = [];
        public List<(uint Group, uint Binding, RHIBindingKind Kind, RHIBufferHandle Handle)> BufferBindings { get; } = [];
        public List<(uint X, uint Y, uint Z)> Dispatches { get; } = [];
        public List<VFXGridFrame> Frames { get; } = [];

        public RHIQueueType QueueType => RHIQueueType.Graphics;
        public void BeginProfileScope(string name) { }
        public void EndProfileScope() { }
        public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers)
        {
            foreach (ref readonly var b in barriers)
            {
                Barriers.Add((b.Buffer, b.Before, b.After));
            }
        }
        public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget = default) { }
        public void ClearRenderTarget(RHITextureHandle target, Color4 color) { }
        public void ClearDepthStencil(RHITextureHandle target, float depth = 1.0f, byte stencil = 0) { }
        public void SetViewport(in RHIViewport viewport) { }
        public void SetScissor(in RHIScissorRect scissor) { }
        public void SetPipeline(RHIPipelineHandle pipeline) { }
        public void SetStencilReference(uint reference) { }
        public void SetBlendConstant(Color4 factor) { }
        public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values)
        {
            ReadOnlySpan<VFXGridFrame> frames = MemoryMarshal.Cast<uint, VFXGridFrame>(values);
            Frames.Add(frames[0]);
        }
        public void SetShaderBuffer(uint group, uint binding, RHIBindingKind kind, RHIBufferHandle buffer, ulong offsetBytes = 0) =>
            BufferBindings.Add((group, binding, kind, buffer));
        public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) { }
        public void SetConstantBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetShaderResourceBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetUnorderedAccessBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0) { }
        public void SetTexture(uint slot, RHITextureHandle texture) { }
        public void SetVertexBuffer(uint slot, RHIBufferHandle buffer, uint strideBytes, uint offsetBytes = 0) { }
        public void SetIndexBuffer(RHIBufferHandle buffer, RHIFormat format = RHIFormat.R32_UInt, uint offsetBytes = 0) { }
        public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0) { }
        public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0) { }
        public void DrawIndexedIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0) { }
        public void DrawIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0) { }
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) =>
            Dispatches.Add((groupCountX, groupCountY, groupCountZ));
        public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes = 0) { }
        public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes) { }
        public void CopyTexture(RHITextureHandle dst, RHITextureHandle src) { }
        public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height) { }
    }
}
