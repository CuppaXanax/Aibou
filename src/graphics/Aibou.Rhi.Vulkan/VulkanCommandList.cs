using Aibou.Core.Math;

namespace Aibou.Rhi.Vulkan;

/// <summary>Records Vulkan graphics commands for one active frame.</summary>
public sealed unsafe class VulkanCommandList : IRhiCommandList, IDisposable
{
    private readonly VulkanRhiDevice _owner;
    private readonly nint _commandBuffer;
    private readonly RhiQueueType _queueType;
    private readonly List<RhiTextureHandle> _colorTargets = [];
    private readonly uint[] _rootConstants = new uint[VulkanBindingAbi.RootConstantsSizeBytes / sizeof(uint)];
    private RhiPipelineHandle _boundPipeline;
    private RhiTextureHandle _activeTarget;
    private uint _rootOffset;
    private bool _rendering;
    private bool _disposed;

    internal VulkanCommandList(VulkanRhiDevice owner, nint commandBuffer, RhiQueueType queueType)
    {
        _owner = owner;
        _commandBuffer = commandBuffer;
        _queueType = queueType;
        Span<uint> zeroedConstants = stackalloc uint[VulkanBindingAbi.RootConstantsSizeBytes / sizeof(uint)];
        _rootOffset = _owner.AllocateRootConstants(zeroedConstants);
    }

    /// <inheritdoc />
    public RhiQueueType QueueType => _queueType;

    internal VulkanRhiDevice Owner => _owner;

    /// <inheritdoc />
    public void BeginProfileScope(string name)
    {
        _ = name;
        ThrowIfDisposed();
    }

    /// <inheritdoc />
    public void EndProfileScope() => ThrowIfDisposed();

    /// <inheritdoc />
    public void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers)
    {
        ThrowIfDisposed();
        if (!barriers.IsEmpty)
        {
            throw new NotSupportedException("Explicit generic resource barriers are deferred to Wave 2; Wave 1 transitions render targets internally.");
        }
    }

    /// <inheritdoc />
    public void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default)
    {
        ThrowIfDisposed();
        if (depthTarget.IsValid)
        {
            throw new NotSupportedException("Wave 1 Vulkan rendering supports color targets only.");
        }

        if (colorTargets.Length != 1)
        {
            throw new NotSupportedException("Wave 1 Vulkan rendering requires exactly one color target.");
        }

        EndRenderingIfActive();
        VulkanRhiDevice.TextureResource target = _owner.GetTexture(colorTargets[0]);
        if (target.Format is not (RhiFormat.R8G8B8A8_UNorm or RhiFormat.R8G8B8A8_UNorm_Srgb or RhiFormat.B8G8R8A8_UNorm))
        {
            throw new NotSupportedException("Wave 1 color attachments require an 8-bit RGBA or BGRA format.");
        }

        _owner.RecordImageBarrier(_commandBuffer, target, VulkanNative.ImageLayoutColorAttachment);
        VulkanNative.VkRenderingAttachmentInfo attachment = new()
        {
            sType = VulkanNative.StructureRenderingAttachmentInfo,
            imageView = target.View,
            imageLayout = VulkanNative.ImageLayoutColorAttachment,
            loadOp = VulkanNative.AttachmentLoad,
            storeOp = VulkanNative.AttachmentStore
        };
        VulkanNative.VkRenderingInfo renderingInfo = new()
        {
            sType = VulkanNative.StructureRenderingInfo,
            renderArea = new VulkanNative.VkRect2D
            {
                extent = new VulkanNative.VkExtent2D { width = target.Width, height = target.Height }
            },
            layerCount = 1,
            colorAttachmentCount = 1,
            pColorAttachments = &attachment
        };
        _owner.Native.CmdBeginRendering(_commandBuffer, &renderingInfo);
        _activeTarget = colorTargets[0];
        _colorTargets.Clear();
        _colorTargets.Add(colorTargets[0]);
        _rendering = true;
    }

    /// <inheritdoc />
    public void ClearRenderTarget(RhiTextureHandle target, Color4 color)
    {
        ThrowIfDisposed();
        if (!_rendering || !_colorTargets.Contains(target))
        {
            throw new InvalidOperationException("The render target must be active before it can be cleared.");
        }

        VulkanRhiDevice.TextureResource texture = _owner.GetTexture(target);
        VulkanNative.VkClearAttachment attachment = new()
        {
            aspectMask = VulkanNative.ImageAspectColor,
            colorAttachment = 0
        };
        attachment.clearValue.float32[0] = color.R;
        attachment.clearValue.float32[1] = color.G;
        attachment.clearValue.float32[2] = color.B;
        attachment.clearValue.float32[3] = color.A;
        VulkanNative.VkClearRect rect = new()
        {
            rect = new VulkanNative.VkRect2D
            {
                extent = new VulkanNative.VkExtent2D { width = texture.Width, height = texture.Height }
            },
            layerCount = 1
        };
        _owner.Native.CmdClearAttachments(_commandBuffer, 1, &attachment, 1, &rect);
    }

    /// <inheritdoc />
    public void ClearDepthStencil(RhiTextureHandle target, float depth = 1.0f, byte stencil = 0)
    {
        _ = _owner.GetTexture(target);
        _ = depth;
        _ = stencil;
        throw new NotSupportedException("Depth-stencil attachments are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void SetViewport(in RhiViewport viewport)
    {
        ThrowIfDisposed();
        VulkanNative.VkViewport nativeViewport = new()
        {
            x = viewport.X,
            y = viewport.Y,
            width = viewport.Width,
            height = viewport.Height,
            minDepth = viewport.MinDepth,
            maxDepth = viewport.MaxDepth
        };
        _owner.Native.CmdSetViewport(_commandBuffer, 0, 1, &nativeViewport);
    }

    /// <inheritdoc />
    public void SetScissor(in RhiScissorRect scissor)
    {
        ThrowIfDisposed();
        VulkanNative.VkRect2D nativeScissor = new()
        {
            offset = new VulkanNative.VkOffset2D { x = scissor.Left, y = scissor.Top },
            extent = new VulkanNative.VkExtent2D
            {
                width = checked((uint)System.Math.Max(0, scissor.Right - scissor.Left)),
                height = checked((uint)System.Math.Max(0, scissor.Bottom - scissor.Top))
            }
        };
        _owner.Native.CmdSetScissor(_commandBuffer, 0, 1, &nativeScissor);
    }

    /// <inheritdoc />
    public void SetPipeline(RhiPipelineHandle pipeline)
    {
        ThrowIfDisposed();
        VulkanRhiDevice.PipelineResource resource = _owner.GetPipeline(pipeline);
        _owner.Native.CmdBindPipeline(_commandBuffer, VulkanNative.PipelineBindPointGraphics, resource.Pipeline);
        _boundPipeline = pipeline;
        _owner.RecordBindRootSet(_commandBuffer, _rootOffset);
    }

    /// <inheritdoc />
    public void SetStencilReference(uint reference)
    {
        _ = reference;
        ThrowIfDisposed();
    }

    /// <inheritdoc />
    public void SetBlendConstant(Color4 factor)
    {
        _ = factor;
        ThrowIfDisposed();
    }

    /// <inheritdoc />
    public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values)
    {
        ThrowIfDisposed();
        if (rootSlot != 0)
        {
            throw new NotSupportedException("Vulkan binding ABI v1 assigns root constants to root slot 0 (HLSL b0).");
        }

        if (values.IsEmpty)
        {
            return;
        }

        if (values.Length > _rootConstants.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(values), "Root constants are limited to 40 DWORDs (160 bytes).");
        }

        values.CopyTo(_rootConstants);
        _rootOffset = _owner.AllocateRootConstants(_rootConstants);
        if (_boundPipeline.IsValid)
        {
            _owner.RecordBindRootSet(_commandBuffer, _rootOffset);
        }
    }

    /// <inheritdoc />
    public void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0)
    {
        _ = _owner.GetBuffer(buffer);
        _ = rootSlot;
        _ = offsetBytes;
        throw new NotSupportedException("Explicit uniform-buffer descriptors are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0)
    {
        _ = _owner.GetBuffer(buffer);
        _ = rootSlot;
        _ = offsetBytes;
        throw new NotSupportedException("Explicit shader-resource descriptors are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0)
    {
        _ = _owner.GetBuffer(buffer);
        _ = rootSlot;
        _ = offsetBytes;
        throw new NotSupportedException("Explicit storage-buffer descriptors are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void SetTexture(uint slot, RhiTextureHandle texture)
    {
        _ = _owner.GetTexture(texture);
        _ = slot;
        throw new NotSupportedException("Sampled-image descriptors are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0)
    {
        ThrowIfDisposed();
        if (slot != 0)
        {
            throw new NotSupportedException("Wave 1 Vulkan supports one vertex-buffer binding at slot 0.");
        }

        VulkanRhiDevice.BufferResource resource = _owner.GetBuffer(buffer);
        if (strideBytes == 0 || offsetBytes > resource.Size)
        {
            throw new ArgumentOutOfRangeException(nameof(strideBytes), "Vertex-buffer stride must be non-zero and offset must be within the buffer.");
        }

        ulong nativeBuffer = resource.Buffer;
        ulong offset = offsetBytes;
        _owner.Native.CmdBindVertexBuffers(_commandBuffer, 0, 1, &nativeBuffer, &offset);
    }

    /// <inheritdoc />
    public void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0)
    {
        ThrowIfDisposed();
        VulkanRhiDevice.BufferResource resource = _owner.GetBuffer(buffer);
        if (offsetBytes > resource.Size)
        {
            throw new ArgumentOutOfRangeException(nameof(offsetBytes));
        }

        uint indexType = format switch
        {
            RhiFormat.R16_UInt => 0,
            RhiFormat.R32_UInt => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(format), "Vulkan index buffers must use 16- or 32-bit unsigned integers.")
        };
        _owner.Native.CmdBindIndexBuffer(_commandBuffer, resource.Buffer, offsetBytes, indexType);
    }

    /// <inheritdoc />
    public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0)
    {
        ThrowIfDisposed();
        EnsureCanDraw();
        _owner.Native.CmdDrawIndexed(_commandBuffer, indexCount, instanceCount, startIndex, baseVertex, startInstance);
    }

    /// <inheritdoc />
    public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0)
    {
        ThrowIfDisposed();
        EnsureCanDraw();
        _owner.Native.CmdDraw(_commandBuffer, vertexCount, instanceCount, startVertex, startInstance);
    }

    /// <inheritdoc />
    public void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0)
    {
        _ = _owner.GetBuffer(argsBuffer);
        _ = maxCommandCount;
        _ = argsOffsetBytes;
        throw new NotSupportedException("Indirect drawing is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0)
    {
        _ = _owner.GetBuffer(argsBuffer);
        _ = maxCommandCount;
        _ = argsOffsetBytes;
        throw new NotSupportedException("Indirect drawing is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ)
    {
        _ = groupCountX;
        _ = groupCountY;
        _ = groupCountZ;
        throw new NotSupportedException("Compute dispatch is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0)
    {
        _ = _owner.GetBuffer(argsBuffer);
        _ = argsOffsetBytes;
        throw new NotSupportedException("Indirect compute dispatch is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void DispatchMesh(uint groupCountX, uint groupCountY, uint groupCountZ)
    {
        _ = groupCountX;
        _ = groupCountY;
        _ = groupCountZ;
        throw new NotSupportedException("Mesh shader dispatch is deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes)
    {
        ThrowIfDisposed();
        VulkanRhiDevice.BufferResource destination = _owner.GetBuffer(dst);
        VulkanRhiDevice.BufferResource source = _owner.GetBuffer(src);
        if (srcOffset > source.Size || dstOffset > destination.Size
            || sizeBytes > source.Size - srcOffset || sizeBytes > destination.Size - dstOffset)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "The Vulkan buffer copy range exceeds a resource.");
        }

        VulkanNative.VkBufferCopy region = new() { srcOffset = srcOffset, dstOffset = dstOffset, size = sizeBytes };
        _owner.Native.CmdCopyBuffer(_commandBuffer, source.Buffer, destination.Buffer, 1, &region);
    }

    /// <inheritdoc />
    public void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src)
    {
        _ = _owner.GetTexture(dst);
        _ = _owner.GetTexture(src);
        throw new NotSupportedException("Texture copy and blit commands are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void CopyTextureRegion(RhiTextureHandle dst, uint dstX, uint dstY, RhiTextureHandle src, uint srcX, uint srcY, uint width, uint height)
    {
        _ = _owner.GetTexture(dst);
        _ = _owner.GetTexture(src);
        _ = dstX;
        _ = dstY;
        _ = srcX;
        _ = srcY;
        _ = width;
        _ = height;
        throw new NotSupportedException("Texture copy and blit commands are deferred to Wave 2.");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        EndRenderingIfActive();
        _disposed = true;
    }

    internal void EndRenderingIfActive()
    {
        if (_rendering)
        {
            _owner.Native.CmdEndRendering(_commandBuffer);
            _rendering = false;
        }
    }

    private void EnsureCanDraw()
    {
        if (!_rendering || !_boundPipeline.IsValid || !_activeTarget.IsValid)
        {
            throw new InvalidOperationException("A graphics pipeline and color target must be bound before drawing.");
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
