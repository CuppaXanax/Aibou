using Aibou.Core.Math;

namespace Aibou.RHI.Vulkan;

/// <summary>Records Vulkan graphics commands for one active frame.</summary>
public sealed unsafe class VulkanCommandList : IRHICommandList, IDisposable
{
    private readonly VulkanRHIDevice _owner;
    private readonly VulkanRHIDevice.ShaderBindingScratch _scratch;
    private readonly nint _commandBuffer;
    private RHIQueueType _queueType;
    private readonly List<RHITextureHandle> _colorTargets = [];
    private readonly uint[] _rootConstants = new uint[VulkanBindingAbi.RootConstantsSizeBytes / sizeof(uint)];
    private readonly Stack<VulkanRHIDevice.ProfileQuery> _profileScopeQueries = [];
    private readonly List<VulkanRHIDevice.ProfileQuery> _submittedProfileQueries = [];
    private readonly VulkanRHIDevice.BufferResource?[] _set0Buffers = new VulkanRHIDevice.BufferResource?[VulkanBindingAbi.ExplicitBufferCount];
    private readonly ulong[] _set0Offsets = new ulong[VulkanBindingAbi.ExplicitBufferCount];
    private RHIPipelineHandle _boundPipeline;
    private VulkanRHIDevice.PipelineResource? _boundPipelineResource;
    private VulkanRHIDevice.ShaderBindingValue[] _shaderBindingValues => _scratch.Values;
    private uint[] _shaderDynamicOffsets => _scratch.Offsets;
    private RHITextureHandle _depthTarget;
    private ulong _descriptorSet;
    private uint _rootOffset;
    private bool _rendering;
    private uint _activeAttachmentSampleCount = 1;
    private bool _disposed;
    private bool _submitted;
    private bool _open = true;
    private bool _set0Dirty = true;
    private bool _shaderLayoutDirty = true;
    private RHIPipelineKind _boundPipelineKind;

    internal VulkanCommandList(
        VulkanRHIDevice owner,
        nint commandBuffer,
        RHIQueueType queueType,
        int frameSlot,
        ulong frameIndex,
        VulkanRHIDevice.ShaderBindingScratch scratch,
        int submissionOrder)
    {
        _owner = owner;
        _scratch = scratch;
        _commandBuffer = commandBuffer;
        _queueType = queueType;
        FrameSlot = frameSlot;
        FrameIndex = frameIndex;
        SubmissionOrder = submissionOrder;
        _set0Buffers[0] = _owner.RootConstantsResource;
        Span<uint> zeroedConstants = stackalloc uint[VulkanBindingAbi.RootConstantsSizeBytes / sizeof(uint)];
        _rootOffset = _owner.AllocateRootConstants(zeroedConstants);
    }

    /// <inheritdoc />
    public RHIQueueType QueueType => _queueType;

    internal VulkanRHIDevice Owner => _owner;
    internal nint CommandBuffer => _commandBuffer;
    internal bool IsOpen => _open && !_submitted && !_disposed;
    internal int FrameSlot { get; private set; }
    internal ulong FrameIndex { get; private set; }
    internal int SubmissionOrder { get; private set; }
    internal IReadOnlyList<VulkanRHIDevice.ProfileQuery> SubmittedProfileQueries => _submittedProfileQueries;
    internal bool IsDisposed => _disposed;

    internal void ResetForAcquire(RHIQueueType queueType, int frameSlot, ulong frameIndex, int submissionOrder)
    {
        if (_open && !_submitted && !_disposed)
        {
            throw new InvalidOperationException("A Vulkan command list cannot be reused before it is submitted or abandoned.");
        }

        _queueType = queueType;
        FrameSlot = frameSlot;
        FrameIndex = frameIndex;
        SubmissionOrder = submissionOrder;
        _boundPipeline = default;
        _boundPipelineResource = null;
        _depthTarget = default;
        _descriptorSet = 0;
        _rendering = false;
        _disposed = false;
        _submitted = false;
        _open = true;
        _set0Dirty = true;
        _shaderLayoutDirty = true;
        _boundPipelineKind = default;
        _colorTargets.Clear();
        _profileScopeQueries.Clear();
        _submittedProfileQueries.Clear();
        Array.Clear(_rootConstants);
        Array.Clear(_set0Buffers);
        Array.Clear(_set0Offsets);
        Array.Clear(_scratch.Values);
        Array.Clear(_scratch.Offsets);
        _set0Buffers[0] = _owner.RootConstantsResource;
        Span<uint> zeroedConstants = stackalloc uint[VulkanBindingAbi.RootConstantsSizeBytes / sizeof(uint)];
        _rootOffset = _owner.AllocateRootConstants(zeroedConstants);
    }

    internal void EndRenderingForRayTracing()
    {
        ThrowIfDisposed();
        EndRenderingIfActive();
    }

    /// <inheritdoc />
    public void BeginProfileScope(string name)
    {
        ThrowIfDisposed();
        VulkanRHIDevice.ProfileQuery query = _owner.BeginProfileScope(_commandBuffer, _queueType, name);
        _profileScopeQueries.Push(query);
    }

    /// <inheritdoc />
    public void EndProfileScope()
    {
        ThrowIfDisposed();
        if (_profileScopeQueries.Count == 0)
        {
            throw new InvalidOperationException("There is no open Vulkan GPU profile scope.");
        }

        VulkanRHIDevice.ProfileQuery query = _profileScopeQueries.Pop();
        _owner.EndProfileScope(_commandBuffer, query);
        if (query.StartQuery != uint.MaxValue)
        {
            _submittedProfileQueries.Add(query);
        }
    }

    /// <inheritdoc />
    public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers)
    {
        ThrowIfDisposed();
        EndRenderingIfActive();
        foreach (ref readonly RHIResourceBarrier barrier in barriers)
        {
            if (barrier.Texture.IsValid)
            {
                VulkanRHIDevice.TextureResource texture = _owner.GetTexture(barrier.Texture);
                uint layout = ToImageLayout(barrier.After);
                _owner.RecordImageBarrier(_commandBuffer, texture, layout);
            }
            else if (barrier.Buffer.IsValid)
            {
                VulkanRHIDevice.BufferResource buffer = _owner.GetBuffer(barrier.Buffer);
                (ulong sourceStage, ulong sourceAccess) = ToBufferState(barrier.Before);
                (ulong destinationStage, ulong destinationAccess) = ToBufferState(barrier.After);
                _owner.RecordBufferTransition(_commandBuffer, buffer, sourceStage, sourceAccess, destinationStage, destinationAccess);
            }
        }
    }

    /// <summary>Orders prior GPU writes before host reads from a mapped buffer.</summary>
    public void BarrierBufferForHostRead(RHIBufferHandle handle)
    {
        ThrowIfDisposed();
        EndRenderingIfActive();
        VulkanRHIDevice.BufferResource buffer = _owner.GetBuffer(handle);
        _owner.RecordBufferTransition(
            _commandBuffer,
            buffer,
            VulkanNative.PipelineStage2Transfer,
            VulkanNative.Access2TransferWrite,
            VulkanNative.PipelineStage2Host,
            VulkanNative.Access2HostRead);
    }

    /// <inheritdoc />
    public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget = default)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(colorTargets.Length, VulkanRHIDevice.ColorAttachmentLimit, nameof(colorTargets));

        if (colorTargets.IsEmpty && !depthTarget.IsValid)
        {
            throw new ArgumentException("At least one color or depth target must be set.", nameof(colorTargets));
        }

        EndRenderingIfActive();
        uint width = uint.MaxValue;
        uint height = uint.MaxValue;
        uint attachmentSampleCount = 0;
        VulkanNative.VkRenderingAttachmentInfo* attachments = stackalloc VulkanNative.VkRenderingAttachmentInfo[Math.Max(1, colorTargets.Length)];
        for (int index = 0; index < colorTargets.Length; index++)
        {
            VulkanRHIDevice.TextureResource target = _owner.GetTexture(colorTargets[index]);
            if (target.Format is RHIFormat.D32_Float or RHIFormat.D24_UNorm_S8_UInt or RHIFormat.D16_UNorm
                || (target.Usage & VulkanNative.ImageColorAttachment) == 0)
            {
                throw new ArgumentException("Color attachments must be color render-target textures.", nameof(colorTargets));
            }

            ValidateTargetDimensions(target, ref width, ref height);
            if (attachmentSampleCount != 0 && attachmentSampleCount != target.SampleCount)
            {
                throw new ArgumentException("All render attachments must have the same sample count.", nameof(colorTargets));
            }
            attachmentSampleCount = target.SampleCount;
            _owner.RecordImageBarrier(_commandBuffer, target, VulkanNative.ImageLayoutColorAttachment);
            attachments[index] = CreateRenderingAttachment(target.AttachmentView, VulkanNative.ImageLayoutColorAttachment);
        }

        VulkanNative.VkRenderingAttachmentInfo depthAttachment = default;
        VulkanNative.VkRenderingAttachmentInfo stencilAttachment = default;
        VulkanNative.VkRenderingAttachmentInfo* depthAttachmentPointer = null;
        VulkanNative.VkRenderingAttachmentInfo* stencilAttachmentPointer = null;
        if (depthTarget.IsValid)
        {
            VulkanRHIDevice.TextureResource depth = _owner.GetTexture(depthTarget);
            if ((depth.Usage & VulkanNative.ImageDepthStencilAttachment) == 0
                || depth.Format is not (RHIFormat.D32_Float or RHIFormat.D24_UNorm_S8_UInt or RHIFormat.D16_UNorm))
            {
                throw new ArgumentException("The depth target must have depth/stencil attachment usage.", nameof(depthTarget));
            }

            ValidateTargetDimensions(depth, ref width, ref height);
            if (attachmentSampleCount != 0 && attachmentSampleCount != depth.SampleCount)
            {
                throw new ArgumentException("Color and depth attachments must have the same sample count.", nameof(depthTarget));
            }
            attachmentSampleCount = depth.SampleCount;
            _owner.RecordImageBarrier(_commandBuffer, depth, VulkanNative.ImageLayoutDepthStencilAttachment);
            depthAttachment = CreateRenderingAttachment(depth.AttachmentView, VulkanNative.ImageLayoutDepthStencilAttachment);
            depthAttachmentPointer = &depthAttachment;
            if (depth.Format == RHIFormat.D24_UNorm_S8_UInt)
            {
                stencilAttachment = depthAttachment;
                stencilAttachmentPointer = &stencilAttachment;
            }
        }

        VulkanNative.VkRenderingInfo renderingInfo = new()
        {
            sType = VulkanNative.StructureRenderingInfo,
            renderArea = new VulkanNative.VkRect2D
            {
                extent = new VulkanNative.VkExtent2D { width = width, height = height }
            },
            layerCount = 1,
            colorAttachmentCount = (uint)colorTargets.Length,
            pColorAttachments = colorTargets.IsEmpty ? null : attachments,
            pDepthAttachment = depthAttachmentPointer,
            pStencilAttachment = stencilAttachmentPointer
        };
        _owner.Native.CmdBeginRendering(_commandBuffer, &renderingInfo);
        _colorTargets.Clear();
        _colorTargets.AddRange(colorTargets);
        _depthTarget = depthTarget;
        _activeAttachmentSampleCount = attachmentSampleCount;
        _rendering = true;
    }

    /// <inheritdoc />
    public void ClearRenderTarget(RHITextureHandle target, Color4 color)
    {
        ThrowIfDisposed();
        if (!_rendering || !_colorTargets.Contains(target))
        {
            throw new InvalidOperationException("The render target must be active before it can be cleared.");
        }

        VulkanRHIDevice.TextureResource texture = _owner.GetTexture(target);
        int colorAttachmentIndex = _colorTargets.IndexOf(target);
        if (colorAttachmentIndex < 0)
        {
            throw new InvalidOperationException("The render target must be active before it can be cleared.");
        }

        VulkanNative.VkClearAttachment attachment = new()
        {
            aspectMask = VulkanNative.ImageAspectColor,
            colorAttachment = (uint)colorAttachmentIndex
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
    public void ClearDepthStencil(RHITextureHandle target, float depth = 1.0f, byte stencil = 0)
    {
        ThrowIfDisposed();
        if (!_rendering || _depthTarget != target)
        {
            throw new InvalidOperationException("The depth/stencil target must be active before it can be cleared.");
        }

        VulkanRHIDevice.TextureResource texture = _owner.GetTexture(target);
        VulkanNative.VkClearAttachment attachment = new()
        {
            aspectMask = texture.Format == RHIFormat.D24_UNorm_S8_UInt
                ? VulkanNative.ImageAspectDepth | VulkanNative.ImageAspectStencil
                : VulkanNative.ImageAspectDepth,
            colorAttachment = 0
        };
        attachment.clearValue.float32[0] = depth;
        attachment.clearValue.uint32[1] = stencil;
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
    public void SetViewport(in RHIViewport viewport)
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
    public void SetScissor(in RHIScissorRect scissor)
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
    public void SetPipeline(RHIPipelineHandle pipeline)
    {
        ThrowIfDisposed();
        VulkanRHIDevice.PipelineResource resource = _owner.GetPipeline(pipeline);
        if (_rendering && resource.Kind == RHIPipelineKind.Graphics &&
            resource.SampleCount != _activeAttachmentSampleCount)
        {
            throw new ArgumentException("The graphics pipeline sample count does not match the active attachments.", nameof(pipeline));
        }
        if (!ReferenceEquals(_boundPipelineResource, resource))
        {
            int bindingCount = resource.ShaderLayout?.Bindings.Length ?? 0;
            if (_shaderBindingValues.Length < bindingCount)
            {
                _scratch.Values = new VulkanRHIDevice.ShaderBindingValue[bindingCount];
                _scratch.Offsets = new uint[bindingCount];
            }
            Array.Clear(_shaderBindingValues);
        }
        uint bindPoint = resource.Kind == RHIPipelineKind.Compute
            ? VulkanNative.PipelineBindPointCompute
            : VulkanNative.PipelineBindPointGraphics;
        _owner.Native.CmdBindPipeline(_commandBuffer, bindPoint, resource.Pipeline);
        _boundPipeline = pipeline;
        _boundPipelineResource = resource;
        _boundPipelineKind = resource.Kind;
        _set0Dirty = true;
        _shaderLayoutDirty = true;
        float* blendConstants = stackalloc float[4] { 0, 0, 0, 0 };
        _owner.Native.CmdSetBlendConstants(_commandBuffer, blendConstants);
    }

    /// <inheritdoc />
    public void SetStencilReference(uint reference)
    {
        ThrowIfDisposed();
        _owner.Native.CmdSetStencilReference(_commandBuffer, 3, reference);
    }

    /// <inheritdoc />
    public void SetBlendConstant(Color4 factor)
    {
        ThrowIfDisposed();
        float* values = stackalloc float[4] { factor.R, factor.G, factor.B, factor.A };
        _owner.Native.CmdSetBlendConstants(_commandBuffer, values);
    }

    /// <inheritdoc />
    public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values)
    {
        ThrowIfDisposed();
        EnsureLegacyLayout();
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
        _set0Buffers[0] = _owner.RootConstantsResource;
        _set0Offsets[0] = 0;
        _set0Dirty = true;
    }

    /// <inheritdoc />
    public void SetConstantBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        ThrowIfDisposed();
        EnsureLegacyLayout();
        int bindingIndex = rootSlot switch
        {
            1 => 1,
            8 => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(rootSlot), "Vulkan ABI v2 maps root CBV slots 1 and 8 to b1 and b2.")
        };

        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(buffer);
        _set0Buffers[bindingIndex] = resource;
        _set0Offsets[bindingIndex] = offsetBytes;
        _set0Dirty = true;
    }

    /// <inheritdoc />
    public void SetShaderResourceBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        ThrowIfDisposed();
        EnsureLegacyLayout();
        int bindingIndex = rootSlot switch
        {
            0 => 3,
            2 => 3,
            3 => 4,
            9 => 5,
            10 => 6,
            12 => 7,
            17 => 8,
            _ => throw new ArgumentOutOfRangeException(nameof(rootSlot), "Vulkan ABI v2 maps root SRV slots 2, 3, 9, 10, 12, and 17 to t0 through t5.")
        };

        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(buffer);
        _set0Buffers[bindingIndex] = resource;
        _set0Offsets[bindingIndex] = offsetBytes;
        _set0Dirty = true;
    }

    /// <inheritdoc />
    public void SetUnorderedAccessBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        ThrowIfDisposed();
        EnsureLegacyLayout();
        int bindingIndex = rootSlot switch
        {
            0 or 5 => VulkanBindingAbi.UnorderedAccessStart,
            6 => VulkanBindingAbi.UnorderedAccessStart + 1,
            _ => throw new ArgumentOutOfRangeException(nameof(rootSlot), "Vulkan ABI v2 maps root UAV slots 5 and 6 to u0 and u1.")
        };

        _set0Buffers[bindingIndex] = _owner.GetBuffer(buffer);
        _set0Offsets[bindingIndex] = offsetBytes;
        _set0Dirty = true;
    }

    /// <inheritdoc />
    public void SetTexture(uint slot, RHITextureHandle texture)
    {
        ThrowIfDisposed();
        EnsureLegacyLayout();
        _ = slot;
        if (!texture.IsValid)
        {
            return;
        }

        VulkanRHIDevice.TextureResource resource = _owner.GetTexture(texture);
        bool resumeRendering = _rendering;
        int colorTargetCount = _colorTargets.Count;
        Span<RHITextureHandle> colorTargets = stackalloc RHITextureHandle[VulkanRHIDevice.ColorAttachmentLimit];
        _colorTargets.CopyTo(colorTargets);
        RHITextureHandle depthTarget = _depthTarget;
        if (resource.Layout != VulkanNative.ImageLayoutShaderReadOnly)
        {
            EndRenderingIfActive();
        }

        _owner.RecordImageBarrier(_commandBuffer, resource, VulkanNative.ImageLayoutShaderReadOnly);
        _ = _owner.GetBindlessIndex(texture);
        if (resumeRendering && (colorTargetCount > 0 || depthTarget.IsValid) && !_rendering)
        {
            SetRenderTargets(colorTargets[..colorTargetCount], depthTarget);
        }
    }

    /// <inheritdoc />
    public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values)
    {
        ThrowIfDisposed();
        VulkanRHIDevice.ShaderBindingPlan plan = GetShaderBinding(group, binding);
        if (plan.Binding.Kind != RHIBindingKind.UniformBuffer || plan.Binding.ByteSize == 0)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} is not an inline constant block.", nameof(binding));
        }

        if ((ulong)values.Length * sizeof(uint) != plan.Binding.ByteSize)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} requires exactly {plan.Binding.ByteSize} bytes.", nameof(values));
        }

        if (plan.UsesPushConstants)
        {
            VulkanRHIDevice.ShaderPipelineLayoutResource layout = _boundPipelineResource!.ShaderLayout!;
            _owner.RecordPushConstants(
                _commandBuffer,
                layout.PipelineLayout,
                layout.PushConstantStageFlags,
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(values));
            _shaderBindingValues[plan.ValueIndex] = new VulkanRHIDevice.ShaderBindingValue(
                VulkanRHIDevice.ShaderBindingValueKind.InlineConstants,
                null!,
                null!,
                default,
                0,
                plan.Binding.ByteSize,
                0,
                0);
            return;
        }

        ulong offset = _owner.AllocateShaderConstants(values, plan.Binding.ByteSize);
        VulkanRHIDevice.ShaderBindingValue[] shaderValues = _shaderBindingValues;
        shaderValues[plan.ValueIndex] = new VulkanRHIDevice.ShaderBindingValue(
            VulkanRHIDevice.ShaderBindingValueKind.Buffer,
            _owner.RootConstantsResource,
            null!,
            default,
            offset,
            plan.Binding.ByteSize,
            checked((uint)offset),
            0);
        _shaderLayoutDirty = true;
    }

    /// <inheritdoc />
    public void SetShaderBuffer(uint group, uint binding, RHIBindingKind kind, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        ThrowIfDisposed();
        VulkanRHIDevice.ShaderBindingPlan plan = GetShaderBinding(group, binding);
        if (kind != plan.Binding.Kind ||
            kind is not (RHIBindingKind.UniformBuffer or RHIBindingKind.ReadOnlyStorageBuffer or RHIBindingKind.ReadWriteStorageBuffer) ||
            plan.Binding.ByteSize != 0)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} is not a matching buffer resource.", nameof(kind));
        }

        if (!plan.Binding.HasDynamicOffset && offsetBytes != 0)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} does not declare a dynamic offset.", nameof(offsetBytes));
        }
        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(buffer);
        RHIBufferUsage requiredUsage = kind switch
        {
            RHIBindingKind.UniformBuffer => RHIBufferUsage.Constant,
            RHIBindingKind.ReadOnlyStorageBuffer => RHIBufferUsage.ShaderResource,
            RHIBindingKind.ReadWriteStorageBuffer => RHIBufferUsage.UnorderedAccess,
            _ => RHIBufferUsage.None
        };
        if ((resource.Usage & requiredUsage) == 0)
        {
            throw new ArgumentException($"Buffer bound at {group}:{binding} does not have {requiredUsage} usage.", nameof(buffer));
        }
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(offsetBytes, resource.Size);
        ulong alignment = kind == RHIBindingKind.UniformBuffer
            ? _owner.MinimumUniformBufferOffsetAlignment
            : _owner.MinimumStorageBufferOffsetAlignment;
        if (offsetBytes % alignment != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offsetBytes), $"Vulkan buffer offsets must be aligned to {alignment} bytes.");
        }

        if (plan.Binding.HasDynamicOffset && offsetBytes > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(offsetBytes), "Vulkan dynamic buffer offsets must fit in 32 bits.");
        }

        ulong rangeLimit = kind == RHIBindingKind.UniformBuffer
            ? _owner.MaximumUniformBufferRange
            : _owner.MaximumStorageBufferRange;
        ulong range = Math.Min(resource.Size - offsetBytes, rangeLimit);
        uint dynamicOffset = plan.Binding.HasDynamicOffset ? checked((uint)offsetBytes) : 0;
        _shaderBindingValues[plan.ValueIndex] = new VulkanRHIDevice.ShaderBindingValue(
            VulkanRHIDevice.ShaderBindingValueKind.Buffer,
            resource,
            null!,
            default,
            offsetBytes,
            range,
            dynamicOffset,
            0);
        _shaderLayoutDirty = true;
    }

    /// <inheritdoc />
    public void SetShaderTexture(uint group, uint binding, RHITextureHandle texture, bool writable = false)
    {
        ThrowIfDisposed();
        VulkanRHIDevice.ShaderBindingPlan plan = GetShaderBinding(group, binding);
        bool isStorage = plan.Binding.Kind == RHIBindingKind.StorageTexture2D;
        if (writable != isStorage ||
            (!writable && plan.Binding.Kind is not (RHIBindingKind.Texture2D or RHIBindingKind.DepthTexture2D)))
        {
            throw new ArgumentException($"Shader binding {group}:{binding} does not match the requested texture access.", nameof(writable));
        }

        VulkanRHIDevice.TextureResource resource = _owner.GetTexture(texture);
        uint requiredUsage = writable ? VulkanNative.ImageStorage : VulkanNative.ImageSampled;
        if ((resource.Usage & requiredUsage) == 0)
        {
            throw new ArgumentException($"Texture bound at {group}:{binding} does not have the required Vulkan image usage.", nameof(texture));
        }

        if (isStorage && plan.Binding.StorageFormat != RHIFormat.Unknown && plan.Binding.StorageFormat != resource.Format)
        {
            throw new ArgumentException($"Storage texture {group}:{binding} requires {plan.Binding.StorageFormat}, got {resource.Format}.", nameof(texture));
        }
        uint targetLayout = writable ? VulkanNative.ImageLayoutGeneral : VulkanNative.ImageLayoutShaderReadOnly;
        bool resumeRendering = _rendering;
        int colorTargetCount = _colorTargets.Count;
        Span<RHITextureHandle> colorTargets = stackalloc RHITextureHandle[VulkanRHIDevice.ColorAttachmentLimit];
        _colorTargets.CopyTo(colorTargets);
        RHITextureHandle depthTarget = _depthTarget;
        if (resource.Layout != targetLayout)
        {
            EndRenderingIfActive();
        }
        _owner.RecordImageBarrier(_commandBuffer, resource, targetLayout);
        if (resumeRendering && (colorTargetCount > 0 || depthTarget.IsValid) && !_rendering)
        {
            SetRenderTargets(colorTargets[..colorTargetCount], depthTarget);
        }

        _shaderBindingValues[plan.ValueIndex] = new VulkanRHIDevice.ShaderBindingValue(
            VulkanRHIDevice.ShaderBindingValueKind.Texture,
            null!,
            resource,
            default,
            0,
            0,
            0,
            targetLayout);
        _shaderLayoutDirty = true;
    }

    /// <inheritdoc />
    public void SetShaderSampler(uint group, uint binding, RHIBindingSamplerType sampler)
    {
        ThrowIfDisposed();
        VulkanRHIDevice.ShaderBindingPlan plan = GetShaderBinding(group, binding);
        RHIBindingSamplerType expected = plan.Binding.Kind == RHIBindingKind.ComparisonSampler
            ? RHIBindingSamplerType.Comparison
            : plan.Binding.SamplerType;
        if (plan.Binding.Kind is not (RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler) ||
            sampler == RHIBindingSamplerType.None || sampler != expected)
        {
            throw new ArgumentException($"Sampler does not match shader binding {group}:{binding}.", nameof(sampler));
        }

        _ = _owner.GetShaderSampler(sampler);
        _shaderBindingValues[plan.ValueIndex] = new VulkanRHIDevice.ShaderBindingValue(
            VulkanRHIDevice.ShaderBindingValueKind.Sampler,
            null!,
            null!,
            sampler,
            0,
            0,
            0,
            0);
        _shaderLayoutDirty = true;
    }

    /// <inheritdoc />
    public void SetVertexBuffer(uint slot, RHIBufferHandle buffer, uint strideBytes, uint offsetBytes = 0)
    {
        ThrowIfDisposed();
        if (slot != 0)
        {
            throw new NotSupportedException("Wave 1 Vulkan supports one vertex-buffer binding at slot 0.");
        }

        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(buffer);
        if (strideBytes == 0 || offsetBytes > resource.Size)
        {
            throw new ArgumentOutOfRangeException(nameof(strideBytes), "Vertex-buffer stride must be non-zero and offset must be within the buffer.");
        }

        ulong nativeBuffer = resource.Buffer;
        ulong offset = offsetBytes;
        _owner.Native.CmdBindVertexBuffers(_commandBuffer, 0, 1, &nativeBuffer, &offset);
    }

    /// <inheritdoc />
    public void SetIndexBuffer(RHIBufferHandle buffer, RHIFormat format = RHIFormat.R32_UInt, uint offsetBytes = 0)
    {
        ThrowIfDisposed();
        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(buffer);
        if (offsetBytes > resource.Size)
        {
            throw new ArgumentOutOfRangeException(nameof(offsetBytes));
        }

        uint indexType = format switch
        {
            RHIFormat.R16_UInt => 0,
            RHIFormat.R32_UInt => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(format), "Vulkan index buffers must use 16- or 32-bit unsigned integers.")
        };
        _owner.Native.CmdBindIndexBuffer(_commandBuffer, resource.Buffer, offsetBytes, indexType);
    }

    /// <inheritdoc />
    public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0)
    {
        ThrowIfDisposed();
        EnsureCanDraw();
        EnsureSet0Bound();
        _owner.Native.CmdDrawIndexed(_commandBuffer, indexCount, instanceCount, startIndex, baseVertex, startInstance);
    }

    /// <inheritdoc />
    public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0)
    {
        ThrowIfDisposed();
        EnsureCanDraw();
        EnsureSet0Bound();
        _owner.Native.CmdDraw(_commandBuffer, vertexCount, instanceCount, startVertex, startInstance);
    }

    /// <inheritdoc />
    public void DrawIndexedIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0)
    {
        ThrowIfDisposed();
        EnsureCanDraw();
        EnsureSet0Bound();
        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(argsBuffer);
        const uint stride = 20;
        if (maxCommandCount == 0 || (argsOffsetBytes & 3) != 0 || argsOffsetBytes > resource.Size
            || (ulong)maxCommandCount * stride > resource.Size - argsOffsetBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(argsOffsetBytes), "The indexed indirect argument range is invalid.");
        }

        _owner.Native.CmdDrawIndexedIndirect(_commandBuffer, resource.Buffer, argsOffsetBytes, maxCommandCount, stride);
    }

    /// <inheritdoc />
    public void DrawIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0)
    {
        ThrowIfDisposed();
        EnsureCanDraw();
        EnsureSet0Bound();
        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(argsBuffer);
        const uint stride = 16;
        if (maxCommandCount == 0 || (argsOffsetBytes & 3) != 0 || argsOffsetBytes > resource.Size
            || (ulong)maxCommandCount * stride > resource.Size - argsOffsetBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(argsOffsetBytes), "The indirect argument range is invalid.");
        }

        _owner.Native.CmdDrawIndirect(_commandBuffer, resource.Buffer, argsOffsetBytes, maxCommandCount, stride);
    }

    /// <inheritdoc />
    public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ)
    {
        ThrowIfDisposed();
        EnsureCanDispatch();
        EnsureSet0Bound();
        _owner.Native.CmdDispatch(_commandBuffer, groupCountX, groupCountY, groupCountZ);
    }

    /// <inheritdoc />
    public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes = 0)
    {
        ThrowIfDisposed();
        EnsureCanDispatch();
        EnsureSet0Bound();
        VulkanRHIDevice.BufferResource resource = _owner.GetBuffer(argsBuffer);
        if ((argsOffsetBytes & 3) != 0 || argsOffsetBytes > resource.Size || sizeof(uint) * 3 > resource.Size - argsOffsetBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(argsOffsetBytes), "The dispatch indirect argument range is invalid.");
        }

        _owner.Native.CmdDispatchIndirect(_commandBuffer, resource.Buffer, argsOffsetBytes);
    }

    /// <inheritdoc />
    public void DispatchMesh(uint groupCountX, uint groupCountY, uint groupCountZ)
    {
        ThrowIfDisposed();
        if (_owner.Capabilities.MeshShaderTier < 1)
        {
            throw new NotSupportedException("This Vulkan adapter does not support VK_EXT_mesh_shader.");
        }
        EnsureCanDraw(mesh: true);
        _boundPipelineResource!.MeshLimits!.Value.Validate(groupCountX, groupCountY, groupCountZ);
        EnsureSet0Bound();
        _owner.Native.CmdDrawMeshTasks(_commandBuffer, groupCountX, groupCountY, groupCountZ);
    }

    /// <inheritdoc />
    public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes)
    {
        ThrowIfDisposed();
        EndRenderingIfActive();
        VulkanRHIDevice.BufferResource destination = _owner.GetBuffer(dst);
        VulkanRHIDevice.BufferResource source = _owner.GetBuffer(src);
        if (srcOffset > source.Size || dstOffset > destination.Size
            || sizeBytes > source.Size - srcOffset || sizeBytes > destination.Size - dstOffset)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "The Vulkan buffer copy range exceeds a resource.");
        }

        VulkanNative.VkBufferCopy region = new() { srcOffset = srcOffset, dstOffset = dstOffset, size = sizeBytes };
        _owner.Native.CmdCopyBuffer(_commandBuffer, source.Buffer, destination.Buffer, 1, &region);
    }

    /// <inheritdoc />
    public void CopyTexture(RHITextureHandle dst, RHITextureHandle src)
    {
        ThrowIfDisposed();
        EndRenderingIfActive();
        VulkanRHIDevice.TextureResource destination = _owner.GetTexture(dst);
        VulkanRHIDevice.TextureResource source = _owner.GetTexture(src);
        if (destination.Width != source.Width || destination.Height != source.Height
            || destination.Format != source.Format || destination.ArraySize != source.ArraySize)
        {
            throw new ArgumentException("Texture copies require matching dimensions, format, and layers.");
        }

        if ((destination.Usage & VulkanNative.ImageTransferDst) == 0)
        {
            throw new NotSupportedException(
                "The Vulkan destination image lacks transfer-destination usage. Swapchain images permit copies only when the surface advertises this usage.");
        }

        if ((source.Usage & VulkanNative.ImageTransferSrc) == 0)
        {
            throw new NotSupportedException("The Vulkan source image was not created with transfer-source usage.");
        }

        uint sourceLayout = source.Layout;
        uint destinationLayout = destination.Layout;
        _owner.RecordImageBarrier(_commandBuffer, source, VulkanNative.ImageLayoutTransferSrc);
        _owner.RecordImageBarrier(_commandBuffer, destination, VulkanNative.ImageLayoutTransferDst);
        VulkanNative.VkImageCopy copy = new()
        {
            srcSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanRHIDevice.GetImageAspectMaskForCommand(source.Format),
                layerCount = source.ArraySize
            },
            dstSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanRHIDevice.GetImageAspectMaskForCommand(destination.Format),
                layerCount = destination.ArraySize
            },
            extent = new VulkanNative.VkExtent3D { width = source.Width, height = source.Height, depth = 1 }
        };
        _owner.Native.CmdCopyImage(
            _commandBuffer,
            source.Image,
            VulkanNative.ImageLayoutTransferSrc,
            destination.Image,
            VulkanNative.ImageLayoutTransferDst,
            1,
            &copy);
        RestoreTextureLayouts(source, sourceLayout, destination, destinationLayout);
    }

    /// <inheritdoc />
    public void ResolveTexture(RHITextureHandle dst, RHITextureHandle src)
    {
        ThrowIfDisposed();
        EndRenderingIfActive();
        VulkanRHIDevice.TextureResource destination = _owner.GetTexture(dst);
        VulkanRHIDevice.TextureResource source = _owner.GetTexture(src);
        if (source.SampleCount <= 1 || destination.SampleCount != 1 ||
            source.Width != destination.Width || source.Height != destination.Height ||
            source.Format != destination.Format ||
            source.Layout != VulkanNative.ImageLayoutTransferSrc ||
            destination.Layout != VulkanNative.ImageLayoutTransferDst ||
            (source.Usage & (VulkanNative.ImageColorAttachment | VulkanNative.ImageTransferSrc)) !=
                (VulkanNative.ImageColorAttachment | VulkanNative.ImageTransferSrc) ||
            (destination.Usage & (VulkanNative.ImageColorAttachment | VulkanNative.ImageTransferDst)) !=
                (VulkanNative.ImageColorAttachment | VulkanNative.ImageTransferDst) ||
            source.Format is RHIFormat.D32_Float or RHIFormat.D24_UNorm_S8_UInt or RHIFormat.D16_UNorm)
        {
            throw new ArgumentException("Texture resolve requires a multisampled color source and a matching single-sample color destination.");
        }

        VulkanNative.VkImageResolve region = new()
        {
            srcSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanNative.ImageAspectColor,
                layerCount = 1
            },
            dstSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanNative.ImageAspectColor,
                layerCount = 1
            },
            extent = new VulkanNative.VkExtent3D
            {
                width = source.Width,
                height = source.Height,
                depth = 1
            }
        };
        _owner.Native.CmdResolveImage(
            _commandBuffer,
            source.Image,
            VulkanNative.ImageLayoutTransferSrc,
            destination.Image,
            VulkanNative.ImageLayoutTransferDst,
            1,
            &region);
    }

    /// <inheritdoc />
    public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height)
    {
        ThrowIfDisposed();
        EndRenderingIfActive();
        VulkanRHIDevice.TextureResource destination = _owner.GetTexture(dst);
        VulkanRHIDevice.TextureResource source = _owner.GetTexture(src);
        if (width == 0 || height == 0 || source.Format != destination.Format
            || srcX > source.Width || srcY > source.Height || width > source.Width - srcX || height > source.Height - srcY
            || dstX > destination.Width || dstY > destination.Height || width > destination.Width - dstX || height > destination.Height - dstY)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The texture copy region or format is invalid.");
        }

        if ((destination.Usage & VulkanNative.ImageTransferDst) == 0)
        {
            throw new NotSupportedException(
                "The Vulkan destination image lacks transfer-destination usage. Swapchain images permit copies only when the surface advertises this usage.");
        }

        if ((source.Usage & VulkanNative.ImageTransferSrc) == 0)
        {
            throw new NotSupportedException("The Vulkan source image was not created with transfer-source usage.");
        }

        uint sourceLayout = source.Layout;
        uint destinationLayout = destination.Layout;
        _owner.RecordImageBarrier(_commandBuffer, source, VulkanNative.ImageLayoutTransferSrc);
        _owner.RecordImageBarrier(_commandBuffer, destination, VulkanNative.ImageLayoutTransferDst);
        VulkanNative.VkImageCopy copy = new()
        {
            srcSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanRHIDevice.GetImageAspectMaskForCommand(source.Format),
                layerCount = 1
            },
            srcOffset = new VulkanNative.VkOffset3D { x = checked((int)srcX), y = checked((int)srcY) },
            dstSubresource = new VulkanNative.VkImageSubresourceLayers
            {
                aspectMask = VulkanRHIDevice.GetImageAspectMaskForCommand(destination.Format),
                layerCount = 1
            },
            dstOffset = new VulkanNative.VkOffset3D { x = checked((int)dstX), y = checked((int)dstY) },
            extent = new VulkanNative.VkExtent3D { width = width, height = height, depth = 1 }
        };
        _owner.Native.CmdCopyImage(
            _commandBuffer,
            source.Image,
            VulkanNative.ImageLayoutTransferSrc,
            destination.Image,
            VulkanNative.ImageLayoutTransferDst,
            1,
            &copy);
        RestoreTextureLayouts(source, sourceLayout, destination, destinationLayout);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        EndRenderingIfActive();
        if (_open && !_submitted)
        {
            _owner.AbandonCommandList(this);
            _open = false;
        }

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

    internal void CloseForSubmit()
    {
        if (!_open || _submitted)
        {
            throw new InvalidOperationException("The Vulkan command list has already been closed.");
        }

        if (_profileScopeQueries.Count != 0)
        {
            throw new InvalidOperationException("End all Vulkan GPU profile scopes before submitting the command list.");
        }

        VulkanNative.Check(_owner.Native.EndCommandBuffer(_commandBuffer), "vkEndCommandBuffer(frame)");
        _open = false;
    }

    internal void MarkSubmitted()
    {
        if (_open || _submitted)
        {
            throw new InvalidOperationException("The Vulkan command list must be closed exactly once before submission.");
        }

        _submitted = true;
    }

    private void EnsureCanDraw(bool mesh = false)
    {
        if (mesh != (_boundPipelineResource?.MeshLimits is not null))
        {
            throw new InvalidOperationException("The draw command must match the bound vertex or mesh pipeline.");
        }
        if (!_rendering || !_boundPipeline.IsValid || _boundPipelineKind != RHIPipelineKind.Graphics
            || (_colorTargets.Count == 0 && !_depthTarget.IsValid))
        {
            throw new InvalidOperationException("A graphics pipeline and render target must be bound before drawing.");
        }
    }

    private void EnsureCanDispatch()
    {
        if (!_boundPipeline.IsValid || _boundPipelineKind != RHIPipelineKind.Compute || _rendering)
        {
            throw new InvalidOperationException("A compute pipeline must be bound outside a rendering pass before dispatch.");
        }
    }

    private void EnsureSet0Bound()
    {
        if (_boundPipelineResource?.ShaderLayout is { } shaderLayout)
        {
            foreach (VulkanRHIDevice.ShaderBindingPlan plan in shaderLayout.Bindings)
            {
                if (plan.UsesPushConstants &&
                    !_shaderBindingValues[plan.ValueIndex].IsSet)
                {
                    throw new InvalidOperationException(
                        $"Inline constants at {plan.Binding.Group}:{plan.Binding.Binding} must be set before using the pipeline.");
                }
            }

            if (!_shaderLayoutDirty)
            {
                return;
            }

            uint shaderBindPoint = _boundPipelineKind == RHIPipelineKind.Compute
                ? VulkanNative.PipelineBindPointCompute
                : VulkanNative.PipelineBindPointGraphics;
            for (uint setIndex = 0; setIndex < shaderLayout.SetLayouts.Length; setIndex++)
            {
                VulkanRHIDevice.ShaderBindingPlan[] plans = shaderLayout.SetBindings[setIndex];
                Span<uint> dynamicOffsets = _shaderDynamicOffsets;
                ulong descriptorSet = _owner.AllocateShaderDescriptorSet(
                    shaderLayout.SetLayouts[setIndex],
                    plans,
                    _shaderBindingValues,
                    dynamicOffsets,
                    out int dynamicOffsetCount);
                _owner.BindShaderDescriptorSet(
                    _commandBuffer,
                    shaderLayout.PipelineLayout,
                    shaderBindPoint,
                    setIndex,
                    descriptorSet,
                    dynamicOffsets[..dynamicOffsetCount]);
            }
            _shaderLayoutDirty = false;
            return;
        }

        if (!_set0Dirty)
        {
            return;
        }

        _descriptorSet = _owner.AllocateCommandDescriptorSet(_set0Buffers, _set0Offsets);
        uint bindPoint = _boundPipelineKind == RHIPipelineKind.Compute
            ? VulkanNative.PipelineBindPointCompute
            : VulkanNative.PipelineBindPointGraphics;
        _owner.RecordBindRootSet(_commandBuffer, _rootOffset, _descriptorSet, bindPoint);
        _set0Dirty = false;
    }

    private VulkanRHIDevice.ShaderBindingPlan GetShaderBinding(uint group, uint binding)
    {
        VulkanRHIDevice.ShaderPipelineLayoutResource? layout = _boundPipelineResource?.ShaderLayout;
        if (layout is null)
        {
            throw new InvalidOperationException("Shader layout setters require a pipeline created with a generated shader layout.");
        }
        for (int index = 0; index < layout.Bindings.Length; index++)
        {
            VulkanRHIDevice.ShaderBindingPlan plan = layout.Bindings[index];
            if (plan.Binding.Group == group && plan.Binding.Binding == binding)
            {
                return plan;
            }
        }
        throw new InvalidOperationException($"Active Vulkan shader layout does not declare binding {group}:{binding}.");
    }

    private void EnsureLegacyLayout()
    {
        if (_boundPipelineResource?.ShaderLayout is not null)
        {
            throw new InvalidOperationException("Use generated shader binding setters with a pipeline that declares ShaderLayout.");
        }
    }

    private static VulkanNative.VkRenderingAttachmentInfo CreateRenderingAttachment(ulong imageView, uint layout) => new()
    {
        sType = VulkanNative.StructureRenderingAttachmentInfo,
        imageView = imageView,
        imageLayout = layout,
        loadOp = VulkanNative.AttachmentLoad,
        storeOp = VulkanNative.AttachmentStore
    };

    private static void ValidateTargetDimensions(VulkanRHIDevice.TextureResource texture, ref uint width, ref uint height)
    {
        if (width == uint.MaxValue)
        {
            width = texture.Width;
            height = texture.Height;
        }
        else if (width != texture.Width || height != texture.Height)
        {
            throw new ArgumentException("All dynamic rendering attachments must have identical dimensions.");
        }
    }

    private void RestoreTextureLayouts(
        VulkanRHIDevice.TextureResource source,
        uint sourceLayout,
        VulkanRHIDevice.TextureResource destination,
        uint destinationLayout)
    {
        _owner.RecordImageBarrier(
            _commandBuffer,
            source,
            sourceLayout == VulkanNative.ImageLayoutUndefined ? VulkanRHIDevice.GetDefaultTextureLayout(source) : sourceLayout);
        _owner.RecordImageBarrier(
            _commandBuffer,
            destination,
            destinationLayout == VulkanNative.ImageLayoutUndefined ? VulkanRHIDevice.GetDefaultTextureLayout(destination) : destinationLayout);
    }

    private static uint ToImageLayout(RHIResourceState state) => state switch
    {
        RHIResourceState.RenderTarget => VulkanNative.ImageLayoutColorAttachment,
        RHIResourceState.DepthWrite => VulkanNative.ImageLayoutDepthStencilAttachment,
        RHIResourceState.DepthRead => VulkanNative.ImageLayoutDepthStencilReadOnly,
        RHIResourceState.ShaderResource => VulkanNative.ImageLayoutShaderReadOnly,
        RHIResourceState.UnorderedAccess or RHIResourceState.Common or RHIResourceState.VertexAndConstantBuffer or
            RHIResourceState.IndexBuffer or RHIResourceState.IndirectArgument => VulkanNative.ImageLayoutGeneral,
        RHIResourceState.CopyDest => VulkanNative.ImageLayoutTransferDst,
        RHIResourceState.CopySource or RHIResourceState.ResolveSource => VulkanNative.ImageLayoutTransferSrc,
        RHIResourceState.ResolveDest => VulkanNative.ImageLayoutTransferDst,
        RHIResourceState.Present => VulkanNative.ImageLayoutPresent,
        RHIResourceState.Undefined => VulkanNative.ImageLayoutUndefined,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    private static (ulong Stage, ulong Access) ToBufferState(RHIResourceState state) => state switch
    {
        RHIResourceState.VertexAndConstantBuffer => (VulkanNative.PipelineStage2VertexInput | VulkanNative.PipelineStage2VertexShader, VulkanNative.Access2VertexAttributeRead | VulkanNative.Access2UniformRead),
        RHIResourceState.IndexBuffer => (VulkanNative.PipelineStage2VertexInput, VulkanNative.Access2IndexRead),
        RHIResourceState.UnorderedAccess => (VulkanNative.PipelineStage2ComputeShader | VulkanNative.PipelineStage2FragmentShader, VulkanNative.Access2ShaderRead | VulkanNative.Access2ShaderWrite),
        RHIResourceState.ShaderResource => (VulkanNative.PipelineStage2VertexShader | VulkanNative.PipelineStage2FragmentShader | VulkanNative.PipelineStage2ComputeShader, VulkanNative.Access2ShaderRead),
        RHIResourceState.IndirectArgument => (VulkanNative.PipelineStage2DrawIndirect, VulkanNative.Access2IndirectCommandRead),
        RHIResourceState.CopyDest => (VulkanNative.PipelineStage2Transfer, VulkanNative.Access2TransferWrite),
        RHIResourceState.CopySource or RHIResourceState.ResolveSource => (VulkanNative.PipelineStage2Transfer, VulkanNative.Access2TransferRead),
        RHIResourceState.ResolveDest => (VulkanNative.PipelineStage2Transfer, VulkanNative.Access2TransferWrite),
        RHIResourceState.Undefined or RHIResourceState.Common or RHIResourceState.Present => (VulkanNative.PipelineStage2AllCommands, 0),
        _ => (VulkanNative.PipelineStage2AllCommands, VulkanNative.Access2MemoryRead | VulkanNative.Access2MemoryWrite)
    };

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
