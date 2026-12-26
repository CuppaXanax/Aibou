using Aibou.Core.Math;

namespace Aibou.Rhi;

/// <summary>
/// Records commands for one backend queue. Recording does not execute them; submit the list through its owning <see cref="IRhiDevice"/> for backend processing, which may be headless rather than GPU execution.
/// </summary>
public interface IRhiCommandList
{
    /// <summary>Gets the queue type.</summary>
    RhiQueueType QueueType { get; }

    /// <summary>Begins a named GPU profiling interval.</summary>
    void BeginProfileScope(string name);

    /// <summary>Ends the current GPU profiling interval.</summary>
    void EndProfileScope();

    /// <summary>Records resource state transitions and synchronization barriers.</summary>
    void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers);
    /// <summary>Orders prior GPU buffer writes before host reads from a mapped readback buffer.</summary>
    void BarrierBufferForHostRead(RhiBufferHandle handle) { }
    /// <summary>Sets up to <see cref="RhiDeviceCapabilities.MaxColorAttachments"/> color targets and an optional depth target.</summary>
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

    /// <summary>Copies the complete inline constant block of the active shader program.</summary>
    void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values) =>
        throw new NotSupportedException("This command list does not implement shader constant bindings.");

    /// <summary>Binds a buffer by its logical resource address and declared access.</summary>
    void SetShaderBuffer(uint group, uint binding, RhiBindingKind kind, RhiBufferHandle buffer, ulong offsetBytes = 0) =>
        throw new NotSupportedException("This command list does not implement shader buffer bindings.");

    /// <summary>Binds a sampled or writable texture by its logical resource address.</summary>
    void SetShaderTexture(uint group, uint binding, RhiTextureHandle texture, bool writable = false) =>
        throw new NotSupportedException("This command list does not implement shader texture bindings.");

    /// <summary>Selects the sampler declared at a logical resource address.</summary>
    void SetShaderSampler(uint group, uint binding, RhiBindingSamplerType sampler) =>
        throw new NotSupportedException("This command list does not implement shader sampler bindings.");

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
    /// <summary>Binds a vertex buffer and its stride and byte offset for subsequent draws.</summary>
    void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0);
    /// <summary>Binds an index buffer, format, and byte offset for subsequent indexed draws.</summary>
    void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0);

    /// <summary>Records an indexed draw for the specified number of instances.</summary>
    void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0);
    /// <summary>Records a non-indexed draw for the specified number of instances.</summary>
    void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0);
    /// <summary>Records indexed draw commands using arguments stored in a GPU buffer.</summary>
    void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0);
    /// <summary>Records draw commands using arguments stored in a GPU buffer.</summary>
    void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0);
    /// <summary>Records a compute dispatch with the specified thread-group counts.</summary>
    void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ);
    /// <summary>Records a compute dispatch whose group counts are read from a GPU argument buffer.</summary>
    void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0);

    /// <summary>
    /// Dispatches amplification and/or mesh shader thread groups on backends with mesh shader support.
    /// </summary>
    /// <param name="groupCountX">Thread group count along the X dimension.</param>
    /// <param name="groupCountY">Thread group count along the Y dimension.</param>
    /// <param name="groupCountZ">Thread group count along the Z dimension.</param>
    void DispatchMesh(uint groupCountX, uint groupCountY, uint groupCountZ) =>
        throw new NotSupportedException("This command list does not support DispatchMesh.");

    /// <summary>Records a copy of <paramref name="sizeBytes"/> bytes from the source buffer range to the destination buffer range.</summary>
    /// <param name="dst">Destination buffer handle.</param>
    /// <param name="dstOffset">Destination byte offset.</param>
    /// <param name="src">Source buffer handle.</param>
    /// <param name="srcOffset">Source byte offset.</param>
    /// <param name="sizeBytes">Number of bytes to copy.</param>
    void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes);
    /// <summary>Records a copy of the source texture into the destination texture.</summary>
    void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src);
    /// <summary>Resolves a multisampled color texture into a single-sample texture of the same size and format.</summary>
    /// <exception cref="NotSupportedException">The command list does not support multisample resolves.</exception>
    void ResolveTexture(RhiTextureHandle dst, RhiTextureHandle src) =>
        throw new NotSupportedException("This command list does not support multisample texture resolves.");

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
