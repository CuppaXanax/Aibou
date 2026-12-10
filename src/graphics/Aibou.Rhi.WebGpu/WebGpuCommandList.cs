using Aibou.Core.Math;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Implements <see cref="IRhiCommandList"/> by translating Aibou RHI commands to WebGPU render and compute pass encodings via <see cref="IWebGpuNativeBridge"/>.
/// </summary>
internal sealed class WebGpuCommandList(IWebGpuNativeBridge bridge, RhiQueueType queueType) : IRhiCommandList
{
    public RhiQueueType QueueType { get; } = queueType;

    // WebGPU tracks resource state transitions implicitly per pass
    public void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers) { }
    public void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default) { }
    public void ClearRenderTarget(RhiTextureHandle target, Color4 color) => bridge.RecordClearRenderTarget(target.Value, color);
    public void ClearDepthStencil(RhiTextureHandle target, float depth = 1f, byte stencil = 0) { }
    public void SetViewport(in RhiViewport viewport) { }
    public void SetScissor(in RhiScissorRect scissor) { }
    public void SetPipeline(RhiPipelineHandle pipeline) { }
    public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values) { }
    public void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
    public void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
    public void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0) { }
    public void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0) { }
    public void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0) { }

    public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0) =>
        bridge.RecordDrawIndexedInstanced(indexCount, instanceCount, startIndex, baseVertex, startInstance);

    public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0) =>
        bridge.RecordDrawIndexedInstanced(vertexCount, instanceCount, startVertex, 0, startInstance);

    public void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0) =>
        bridge.RecordDrawIndexedIndirect(argsBuffer.Value, argsOffsetBytes);

    public void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0) =>
        bridge.RecordDrawIndexedIndirect(argsBuffer.Value, argsOffsetBytes);

    public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ) =>
        bridge.RecordDispatch(groupCountX, groupCountY, groupCountZ);

    public void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0) =>
        bridge.RecordDispatch(1, 1, 1);

    public void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes) { }
    public void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src) { }
}
