using Aibou.Core.Math;

namespace Aibou.Rhi;

public interface IRhiCommandList
{
    RhiQueueType QueueType { get; }

    /// <summary>Begins a named GPU profiling interval.</summary>
    void BeginProfileScope(string name);

    /// <summary>Ends the current GPU profiling interval.</summary>
    void EndProfileScope();

    void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers);
    void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default);
    void ClearRenderTarget(RhiTextureHandle target, Color4 color);
    void ClearDepthStencil(RhiTextureHandle target, float depth = 1.0f, byte stencil = 0);
    void SetViewport(in RhiViewport viewport);
    void SetScissor(in RhiScissorRect scissor);
    void SetPipeline(RhiPipelineHandle pipeline);
    void SetStencilReference(uint reference);

    /// <summary>
    /// Sets the RGBA constant blend factor used by <see cref="RhiBlendFactor.BlendFactor"/> and <see cref="RhiBlendFactor.InvBlendFactor"/>.
    /// </summary>
    /// <param name="factor">The RGBA constant blend color.</param>
    void SetBlendConstant(Color4 factor);

    void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values);
    void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0);
    void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0);
    void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0);
    void SetTexture(uint slot, RhiTextureHandle texture);
    void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0);
    void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0);

    void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0);
    void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0);
    void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0);
    void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0);
    void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ);
    void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0);

    /// <summary>
    /// Dispatches amplification and/or mesh shader thread groups on backends with mesh shader support.
    /// </summary>
    /// <param name="groupCountX">Thread group count along the X dimension.</param>
    /// <param name="groupCountY">Thread group count along the Y dimension.</param>
    /// <param name="groupCountZ">Thread group count along the Z dimension.</param>
    void DispatchMesh(uint groupCountX, uint groupCountY, uint groupCountZ) =>
        throw new NotSupportedException("This command list does not support DispatchMesh.");

    void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes);
    void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src);

    /// <summary>
    /// Copies a rectangular 2D region from <paramref name="src"/> into <paramref name="dst"/>.
    /// </summary>
    /// <param name="dst">Destination texture handle.</param>
    /// <param name="dstX">Destination X offset in texels.</param>
    /// <param name="dstY">Destination Y offset in texels.</param>
    /// <param name="src">Source texture handle.</param>
    /// <param name="srcX">Source X offset in texels.</param>
    /// <param name="srcY">Source Y offset in texels.</param>
    /// <param name="width">Width of the region in texels.</param>
    /// <param name="height">Height of the region in texels.</param>
    void CopyTextureRegion(RhiTextureHandle dst, uint dstX, uint dstY, RhiTextureHandle src, uint srcX, uint srcY, uint width, uint height);
}
