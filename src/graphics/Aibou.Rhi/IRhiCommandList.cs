using Aibou.Core.Math;

namespace Aibou.Rhi;

/// <summary>Defines the contract for RHI command list operations.</summary>
public interface IRhiCommandList
{
    /// <summary>Gets the queue type.</summary>
    RhiQueueType QueueType { get; }

    /// <summary>Begins a named GPU profiling interval.</summary>
    void BeginProfileScope(string name);

    /// <summary>Ends the current GPU profiling interval.</summary>
    void EndProfileScope();

    /// <summary>Performs the resource barrier operation.</summary>
    void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers);
    /// <summary>Sets the render targets.</summary>
    void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default);
    /// <summary>Clears render target.</summary>
    void ClearRenderTarget(RhiTextureHandle target, Color4 color);
    /// <summary>Clears depth stencil.</summary>
    void ClearDepthStencil(RhiTextureHandle target, float depth = 1.0f, byte stencil = 0);
    /// <summary>Sets the viewport.</summary>
    void SetViewport(in RhiViewport viewport);
    /// <summary>Sets the scissor.</summary>
    void SetScissor(in RhiScissorRect scissor);
    /// <summary>Sets the pipeline.</summary>
    void SetPipeline(RhiPipelineHandle pipeline);
    /// <summary>Sets the stencil reference.</summary>
    void SetStencilReference(uint reference);

    /// <summary>
    /// Sets the RGBA constant blend factor used by <see cref="RhiBlendFactor.BlendFactor"/> and <see cref="RhiBlendFactor.InvBlendFactor"/>.
    /// </summary>
    /// <param name="factor">The RGBA constant blend color.</param>
    void SetBlendConstant(Color4 factor);

    /// <summary>Sets the root constants.</summary>
    void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values);
    /// <summary>Sets the constant buffer.</summary>
    void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0);
    /// <summary>Sets the shader resource buffer.</summary>
    void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0);
    /// <summary>Sets the unordered access buffer.</summary>
    void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0);
    /// <summary>Sets the texture.</summary>
    void SetTexture(uint slot, RhiTextureHandle texture);
    /// <summary>Sets the vertex buffer.</summary>
    void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0);
    /// <summary>Sets the index buffer.</summary>
    void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0);

    /// <summary>Performs the draw indexed instanced operation.</summary>
    void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0);
    /// <summary>Performs the draw instanced operation.</summary>
    void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0);
    /// <summary>Performs the draw indexed indirect operation.</summary>
    void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0);
    /// <summary>Performs the draw indirect operation.</summary>
    void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0);
    /// <summary>Performs the dispatch operation.</summary>
    void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ);
    /// <summary>Performs the dispatch indirect operation.</summary>
    void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0);

    /// <summary>
    /// Dispatches amplification and/or mesh shader thread groups on backends with mesh shader support.
    /// </summary>
    /// <param name="groupCountX">Thread group count along the X dimension.</param>
    /// <param name="groupCountY">Thread group count along the Y dimension.</param>
    /// <param name="groupCountZ">Thread group count along the Z dimension.</param>
    void DispatchMesh(uint groupCountX, uint groupCountY, uint groupCountZ) =>
        throw new NotSupportedException("This command list does not support DispatchMesh.");

    /// <summary>Performs the copy buffer operation.</summary>
    void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes);
    /// <summary>Performs the copy texture operation.</summary>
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
