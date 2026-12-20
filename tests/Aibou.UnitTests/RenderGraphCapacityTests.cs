using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RenderGraphCapacityTests
{
    private static readonly RhiTextureDesc Target = new(1, 1, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget);

    [Theory]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(510)]
    public void Growth_PreservesExternalTransientAndPairedHistoryIds(int imports)
    {
        using var device = new WebGpuRhiDevice(new());
        using var graph = new RenderGraph(device);
        RhiTextureHandle lastCurrent = default;
        for (int frame = 0; frame < 2; frame++)
        {
            graph.BeginFrame();
            for (int i = 0; i < imports; i++)
            {
                graph.ImportExternalTexture("external", new((uint)i + 1), RhiResourceState.Common);
            }

            var (current, previous) = graph.DeclareHistoryTexture("history", Target);
            var transient = graph.DeclareTransientTexture("scratch", Target);
            Assert.Equal((imports, imports + 1, imports + 2), (current.Index, previous.Index, transient.Index));
            Assert.Equal(new RhiTextureHandle(1), graph.GetTextureHandle(new(0)));
            Assert.Equal(new RhiTextureHandle((uint)imports), graph.GetTextureHandle(new(imports - 1)));
            Assert.True(graph.GetTextureHandle(transient).IsValid);
            Assert.True(graph.GetTextureHandle(current).IsValid);
            Assert.NotEqual(graph.GetTextureHandle(current), graph.GetTextureHandle(previous));
            if (frame > 0)
            {
                Assert.Equal(lastCurrent, graph.GetTextureHandle(previous));
            }
            lastCurrent = graph.GetTextureHandle(current);
        }
    }

    [Theory]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(65)]
    [InlineData(1025)]
    public void UsageTransitions_FlushInOrderIncludingRemainderAndRepeatedUav(int count)
    {
        using var device = new WebGpuRhiDevice(new());
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        graph.AddPass(new Pass("transitions", b =>
        {
            for (int i = 0; i < count; i++)
            {
                b.UseTexture(new(i % 2), RhiResourceState.UnorderedAccess);
            }
        }));
        graph.BeginFrame();
        graph.ImportExternalTexture("a", new(1), RhiResourceState.Common);
        graph.ImportExternalTexture("b", new(2), RhiResourceState.Common);
        graph.CompileAndExecute(cmd, null!, null!, 0, 0);

        Assert.Equal(count, graph.LastFrameCost.Usages);
        Assert.Equal(count, graph.LastFrameBarrierCount);
        Assert.Equal(count, graph.LastFrameCost.Barriers);
        Assert.Equal(count, cmd.Barriers.Count);
        Assert.All(cmd.BatchSizes, size => Assert.InRange(size, 1, 32));
        for (int i = 0; i < count; i++)
        {
            var barrier = cmd.Barriers[i];
            Assert.Equal(new RhiTextureHandle((uint)(1 + i % 2)), barrier.Texture);
            Assert.Equal(i < 2 ? RhiResourceState.Common : RhiResourceState.UnorderedAccess, barrier.Before);
            Assert.Equal(RhiResourceState.UnorderedAccess, barrier.After);
        }
    }

    [Theory]
    [InlineData(130)]
    [InlineData(257)]
    public void LargeFrame_ReusesTablesAndExecutesCopiesAndProfilesInOrder(int imports)
    {
        using var device = new WebGpuRhiDevice(new());
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        graph.AddPass(new Pass("work", b =>
        {
            for (int i = 0; i < 129; i++)
            {
                b.CopyTexture(new(i), new(i + 1));
            }
            for (int i = 0; i < 1025; i++)
            {
                b.UseTexture(new(imports - 1), RhiResourceState.UnorderedAccess);
            }
        }));
        for (int i = 1; i <= 64; i++)
        {
            graph.AddPass(new Pass($"pass{i}"));
        }

        AllocationGate.AssertZeroAllocation(() =>
        {
            cmd.Barriers.Clear();
            cmd.BatchSizes.Clear();
            cmd.Copies.Clear();
            graph.BeginFrame();
            for (uint i = 1; i <= imports; i++)
            {
                graph.ImportExternalTexture("external", new(i), RhiResourceState.Common);
            }
            graph.CompileAndExecute(cmd, null!, null!, 0, 0);
        }, warmupFrames: 4, measuredFrames: 10);

        Assert.Equal(129, graph.LastFrameCost.Copies);
        Assert.Equal(129, cmd.Copies.Count);
        for (uint i = 1; i <= 129; i++)
        {
            Assert.Equal((i, i + 1), cmd.Copies[(int)i - 1]);
        }
        Assert.Equal(258 + 1025, graph.LastFrameCost.Barriers);
        Assert.Equal(65, graph.LastPassProfiles.Length);
        for (int i = 0; i < graph.PassCount; i++)
        {
            Assert.Equal(graph.Passes[i].Name, graph.LastPassProfiles[i].PassName);
        }
    }

    [Fact]
    public void Cost_AccumulatesExecutedScopesWithoutExternalsAndResetsForEmptyFrame()
    {
        using var device = new WebGpuRhiDevice(new());
        using var graph = new RenderGraph(device);
        var cmd = new RecordingCommands();
        var pass = new Pass("view", b => b.UseTexture(b.DeclareTransientTexture("color", Target), RhiResourceState.ShaderResource));
        graph.AddPass(pass);
        graph.BeginFrame();
        for (int view = 0; view < 2; view++)
        {
            graph.CompileAndExecuteScoped(cmd, null!, null!, 0, 0, RenderPassScope.PerView, view, 1, 1, 1, 1, 1, 1, uint.MaxValue);
        }
        Assert.Equal(new RenderGraphCost(2, 2, 2, 0, 2), graph.LastFrameCost);
        graph.RemovePass(pass);
        graph.BeginFrame();
        graph.CompileAndExecute(cmd, null!, null!, 1, 0);
        Assert.Equal(default(RenderGraphCost), graph.LastFrameCost);
        Assert.True(graph.LastPassProfiles.IsEmpty);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void Recording_RejectsInvalidIndicesWhileLookupReturnsInvalid(int invalid)
    {
        using var device = new WebGpuRhiDevice(new());
        using var graph = new RenderGraph(device);
        graph.AddPass(new Pass("test"));
        graph.BeginFrame();
        graph.ImportExternalTexture("valid", new(1), RhiResourceState.Common);
        Assert.False(graph.GetTextureHandle(new(invalid)).IsValid);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordUsage(0, invalid, RhiResourceState.Common));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordUsage(invalid, 0, RhiResourceState.Common));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordCopy(0, invalid, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordCopy(0, 0, invalid));
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.RecordCopy(invalid, 0, 0));
    }

    private sealed class Pass(string name, Action<RenderGraphBuilder>? setup = null) : IRenderPass
    {
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public void Setup(RenderGraphBuilder builder) => setup?.Invoke(builder);
        public void Execute(RenderGraphContext context) { }
    }

    private sealed class RecordingCommands : IRhiCommandList
    {
        public List<RhiResourceBarrier> Barriers { get; } = [];
        public List<int> BatchSizes { get; } = [];
        public List<(uint Source, uint Destination)> Copies { get; } = [];
        public void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers)
        {
            BatchSizes.Add(barriers.Length);
            foreach (var barrier in barriers)
            {
                Barriers.Add(barrier);
            }
        }
        public void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src) => Copies.Add((src.Value, dst.Value));
        public RhiQueueType QueueType => RhiQueueType.Graphics;
        public void BeginProfileScope(string name) { }
        public void EndProfileScope() { }
        public void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget) => throw new NotSupportedException();
        public void ClearRenderTarget(RhiTextureHandle target, Color4 color) => throw new NotSupportedException();
        public void ClearDepthStencil(RhiTextureHandle target, float depth, byte stencil) => throw new NotSupportedException();
        public void SetViewport(in RhiViewport viewport) => throw new NotSupportedException();
        public void SetScissor(in RhiScissorRect scissor) => throw new NotSupportedException();
        public void SetPipeline(RhiPipelineHandle pipeline) => throw new NotSupportedException();
        public void SetStencilReference(uint reference) => throw new NotSupportedException();
        public void SetBlendConstant(Color4 factor) => throw new NotSupportedException();
        public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) => throw new NotSupportedException();
        public void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes) => throw new NotSupportedException();
        public void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes) => throw new NotSupportedException();
        public void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes) => throw new NotSupportedException();
        public void SetTexture(uint slot, RhiTextureHandle texture) => throw new NotSupportedException();
        public void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes) => throw new NotSupportedException();
        public void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format, uint offsetBytes) => throw new NotSupportedException();
        public void DrawIndexedInstanced(uint indexCount, uint instanceCount, uint startIndex, int baseVertex, uint startInstance) => throw new NotSupportedException();
        public void DrawInstanced(uint vertexCount, uint instanceCount, uint startVertex, uint startInstance) => throw new NotSupportedException();
        public void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes) => throw new NotSupportedException();
        public void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes) => throw new NotSupportedException();
        public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) => throw new NotSupportedException();
        public void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes) => throw new NotSupportedException();
        public void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes) => throw new NotSupportedException();
        public void CopyTextureRegion(RhiTextureHandle dst, uint dstX, uint dstY, RhiTextureHandle src, uint srcX, uint srcY, uint width, uint height) => throw new NotSupportedException();
    }
}
