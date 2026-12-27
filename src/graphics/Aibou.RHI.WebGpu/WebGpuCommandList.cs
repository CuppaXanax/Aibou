using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.RHI.WebGpu;

/// <summary>
/// Implements <see cref="IRHICommandList"/> by encoding commands into a reusable per-frame byte stream with deferred WebGPU render passes and a dynamic-offset uniform ring.
/// </summary>
internal sealed class WebGpuCommandList : IRHICommandList
{
    private const int InitialStreamCapacity = 256 * 1024;
    internal const int MaxColorTargets = 4;
    private const int RootConstantAlignment = 256;
    // Binding indices consumed by command-decoder.ts.
    private const int ConstantBufferCount = 2;
    private const uint FrameConstants = 1;
    private const uint LightingConstants = 8;
    private const uint Bones = 2;
    private const uint PreviousBones = 3;
    private const uint MorphDeltas = 9;
    private const uint SmoothedNormals = 10;
    private const uint ObjectData = 12;
    private const uint LocalShadowData = 16;
    private const uint SkinInfluences = 17;
    private const uint LightProfiles = 18;
    private const int TextureSlotCount = 16;

    private readonly WebGpuRHIDevice _device;
    private byte[] _stream = new byte[InitialStreamCapacity];
    private int _writePos;

    // Deferred render pass state (BeginRenderPass is emitted lazily on the first draw, folding pending clears into loadOp)
    private readonly uint[] _colorTargets = new uint[MaxColorTargets];
    private readonly bool[] _colorClearFlags = new bool[MaxColorTargets];
    private readonly Color4[] _colorClearValues = new Color4[MaxColorTargets];
    private int _colorTargetCount;
    private uint _depthTarget;
    private bool _depthClearFlag;
    private float _depthClearValue = 1.0f;
    private byte _stencilClearValue;
    private bool _renderPassOpen;
    private bool _hasPendingClear;

    // Pending draw-pass state staged before BeginRenderPass opens
    private bool _hasPendingViewport;
    private RHIViewport _pendingViewport;
    private bool _hasPendingScissor;
    private RHIScissorRect _pendingScissor;
    private bool _hasPendingPipeline;
    private uint _pendingPipeline;
    private RHIShaderLayout? _activeShaderLayout;
    private bool _hasPendingStencilRef;
    private uint _pendingStencilRef;
    private bool _hasPendingBlendConstant;
    private Color4 _pendingBlendConstant;
    private bool _hasPendingRootConstants;
    private uint _pendingRootConstSlot;
    private uint _pendingRootConstOffset;
    private uint _pendingRootConstLength;
    private readonly bool[] _hasPendingCb = new bool[ConstantBufferCount];
    private readonly uint[] _pendingCbSlot = new uint[ConstantBufferCount];
    private readonly uint[] _pendingCbHandle = new uint[ConstantBufferCount];
    private readonly ulong[] _pendingCbOffset = new ulong[ConstantBufferCount];
    private readonly bool[] _hasPendingSrv = new bool[LightProfiles + 1];
    private readonly uint[] _pendingSrvHandle = new uint[LightProfiles + 1];
    private readonly ulong[] _pendingSrvOffset = new ulong[LightProfiles + 1];
    private readonly bool[] _hasPendingTex = new bool[TextureSlotCount];
    private readonly uint[] _pendingTexHandle = new uint[TextureSlotCount];
    private bool _hasPendingVb;
    private uint _pendingVbSlot;
    private uint _pendingVbHandle;
    private uint _pendingVbStride;
    private uint _pendingVbOffset;
    private bool _hasPendingIb;
    private uint _pendingIbHandle;
    private RHIFormat _pendingIbFormat;
    private uint _pendingIbOffset;

    public RHIQueueType QueueType { get; }

    public void BeginProfileScope(string name) { }

    public void EndProfileScope() { }

    public WebGpuCommandList(WebGpuRHIDevice device, RHIQueueType queueType)
    {
        _device = device;
        QueueType = queueType;
    }

    internal void Reset()
    {
        _writePos = 0;
        _colorTargetCount = 0;
        _depthTarget = 0;
        _depthClearFlag = false;
        _renderPassOpen = false;
        _hasPendingClear = false;
        ClearPendingDrawState();
    }

    internal ReadOnlySpan<byte> FinishAndGetBytes()
    {
        CloseRenderPassIfNeeded();
        return _stream.AsSpan(0, _writePos);
    }

    private void ClearPendingDrawState()
    {
        _hasPendingViewport = false;
        _hasPendingScissor = false;
        _hasPendingPipeline = false;
        _activeShaderLayout = null;
        _hasPendingStencilRef = false;
        _hasPendingBlendConstant = false;
        _hasPendingRootConstants = false;
        for (int i = 0; i < _hasPendingCb.Length; i++)
        {
            _hasPendingCb[i] = false;
        }

        for (int i = 0; i < _hasPendingSrv.Length; i++)
        {
            _hasPendingSrv[i] = false;
        }

        for (int i = 0; i < _hasPendingTex.Length; i++)
        {
            _hasPendingTex[i] = false;
        }

        _hasPendingVb = false;
        _hasPendingIb = false;
    }

    // WebGPU tracks resource state transitions implicitly per pass
    public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers) { }

    public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget = default)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(colorTargets.Length, MaxColorTargets, nameof(colorTargets));
        CloseRenderPassIfNeeded();

        _colorTargetCount = colorTargets.Length;
        for (int i = 0; i < _colorTargetCount; i++)
        {
            _colorTargets[i] = colorTargets[i].Value;
            _colorClearFlags[i] = false;
            _colorClearValues[i] = default;
        }
        _depthTarget = depthTarget.Value;
        _depthClearFlag = false;
        _depthClearValue = 1.0f;
        _stencilClearValue = 0;
        _hasPendingClear = false;
    }

    public void ClearRenderTarget(RHITextureHandle target, Color4 color)
    {
        if (_renderPassOpen)
        {
            // Mid-pass clears are illegal in WebGPU; close the current pass and stage a fresh pass with loadOp = clear.
            CloseRenderPassIfNeeded();
        }

        for (int i = 0; i < _colorTargetCount; i++)
        {
            if (_colorTargets[i] == target.Value)
            {
                _colorClearFlags[i] = true;
                _colorClearValues[i] = color;
                _hasPendingClear = true;
                return;
            }
        }

        // Implicit target binding when ClearRenderTarget is called without prior SetRenderTargets
        _colorTargetCount = 1;
        _colorTargets[0] = target.Value;
        _colorClearFlags[0] = true;
        _colorClearValues[0] = color;
        _depthTarget = 0;
        _depthClearFlag = false;
        _hasPendingClear = true;
    }

    public void ClearDepthStencil(RHITextureHandle target, float depth = 1f, byte stencil = 0)
    {
        if (_renderPassOpen)
        {
            CloseRenderPassIfNeeded();
        }

        if (_depthTarget == 0)
        {
            _depthTarget = target.Value;
        }

        if (_depthTarget == target.Value)
        {
            _depthClearFlag = true;
            _depthClearValue = depth;
            _stencilClearValue = stencil;
            _hasPendingClear = true;
        }
    }

    public void SetViewport(in RHIViewport viewport)
    {
        if (_renderPassOpen)
        {
            EmitViewport(in viewport);
        }
        else
        {
            _hasPendingViewport = true;
            _pendingViewport = viewport;
        }
    }

    public void SetScissor(in RHIScissorRect scissor)
    {
        if (_renderPassOpen)
        {
            EmitScissor(in scissor);
        }
        else
        {
            _hasPendingScissor = true;
            _pendingScissor = scissor;
        }
    }

    public void SetPipeline(RHIPipelineHandle pipeline)
    {
        _activeShaderLayout = _device.GetPipelineShaderLayout(pipeline.Value);
        if (_renderPassOpen)
        {
            EmitPipeline(pipeline.Value);
        }
        else
        {
            _hasPendingPipeline = true;
            _pendingPipeline = pipeline.Value;
        }
    }

    public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values)
    {
        RHIShaderBinding declared = RequireShaderBinding(group, binding);
        if (declared.Kind != RHIBindingKind.UniformBuffer || declared.ByteSize == 0)
        {
            throw new InvalidOperationException($"Shader binding {group}:{binding} is not an inline constant block.");
        }
        if (values.Length * sizeof(uint) != declared.ByteSize)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} requires exactly {declared.ByteSize / sizeof(uint)} 32-bit values.", nameof(values));
        }

        uint offset = _device.WriteRootConstantsToRing(MemoryMarshal.AsBytes(values), RootConstantAlignment);
        EmitShaderBuffer(group, binding, RHIBindingKind.UniformBuffer, _device.RootConstantRingBuffer.Value, offset);
    }

    public void SetShaderBuffer(uint group, uint binding, RHIBindingKind kind, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        RHIShaderBinding declared = RequireShaderBinding(group, binding);
        if (declared.Kind != kind || kind is not (RHIBindingKind.UniformBuffer or RHIBindingKind.ReadOnlyStorageBuffer or RHIBindingKind.ReadWriteStorageBuffer))
        {
            throw new ArgumentException($"Shader binding {group}:{binding} expects {declared.Kind}, not {kind}.", nameof(kind));
        }
        if (declared.ByteSize != 0)
        {
            throw new ArgumentException($"Inline constant binding {group}:{binding} must use SetShaderConstants.", nameof(kind));
        }
        if (offsetBytes != 0 && !declared.HasDynamicOffset)
        {
            throw new ArgumentException($"Shader buffer binding {group}:{binding} does not allow dynamic offsets.", nameof(offsetBytes));
        }

        EmitShaderBuffer(group, binding, kind, buffer.Value, offsetBytes);
    }

    public void SetShaderTexture(uint group, uint binding, RHITextureHandle texture, bool writable = false)
    {
        RHIShaderBinding declared = RequireShaderBinding(group, binding);
        bool kindMatches = writable
            ? declared.Kind == RHIBindingKind.StorageTexture2D
            : declared.Kind is RHIBindingKind.Texture2D or RHIBindingKind.DepthTexture2D;
        if (!kindMatches)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} expects {declared.Kind}; writable={writable} is incompatible.", nameof(writable));
        }

        EnsureCapacity(14);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetShaderTexture;
        WriteUInt32(group);
        WriteUInt32(binding);
        WriteUInt32(texture.Value);
        _stream[_writePos++] = writable ? (byte)1 : (byte)0;
    }

    public void SetShaderSampler(uint group, uint binding, RHIBindingSamplerType sampler)
    {
        RHIShaderBinding declared = RequireShaderBinding(group, binding);
        if (declared.Kind is not (RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler) || declared.SamplerType != sampler)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} does not declare sampler type {sampler}.", nameof(sampler));
        }

        EnsureCapacity(10);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetShaderSampler;
        WriteUInt32(group);
        WriteUInt32(binding);
        _stream[_writePos++] = (byte)sampler;
    }

    private RHIShaderBinding RequireShaderBinding(uint group, uint binding)
    {
        if (_activeShaderLayout is null)
        {
            throw new InvalidOperationException("Shader-contract bindings require a pipeline with RHIShaderLayout.");
        }

        return _activeShaderLayout.GetBinding(group, binding);
    }

    private void EmitShaderBuffer(uint group, uint binding, RHIBindingKind kind, uint handle, ulong offsetBytes)
    {
        EnsureCapacity(22);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetShaderBuffer;
        WriteUInt32(group);
        WriteUInt32(binding);
        _stream[_writePos++] = (byte)kind;
        WriteUInt32(handle);
        WriteUInt64(offsetBytes);
    }

    public void SetStencilReference(uint reference)
    {
        if (_renderPassOpen)
        {
            EmitStencilReference(reference);
        }
        else
        {
            _hasPendingStencilRef = true;
            _pendingStencilRef = reference;
        }
    }

    public void SetBlendConstant(Color4 factor)
    {
        if (_renderPassOpen)
        {
            EmitBlendConstant(factor);
        }
        else
        {
            _hasPendingBlendConstant = true;
            _pendingBlendConstant = factor;
        }
    }

    public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values)
    {
        if (values.IsEmpty)
        {
            return;
        }

        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(values);
        uint ringOffset = _device.WriteRootConstantsToRing(bytes, RootConstantAlignment);

        if (_renderPassOpen)
        {
            EmitRootConstants(rootSlot, ringOffset, (uint)bytes.Length);
        }
        else
        {
            _hasPendingRootConstants = true;
            _pendingRootConstSlot = rootSlot;
            _pendingRootConstOffset = ringOffset;
            _pendingRootConstLength = (uint)bytes.Length;
        }
    }

    public void SetConstantBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        int idx = rootSlot switch
        {
            FrameConstants => 0,
            LightingConstants => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(rootSlot), rootSlot, "Unsupported WebGPU constant buffer slot.")
        };
        if (_renderPassOpen)
        {
            EmitBufferBinding(WebGpuCommandOpcode.SetConstantBuffer, rootSlot, buffer.Value, offsetBytes);
        }
        else
        {
            _hasPendingCb[idx] = true;
            _pendingCbSlot[idx] = rootSlot;
            _pendingCbHandle[idx] = buffer.Value;
            _pendingCbOffset[idx] = offsetBytes;
        }
    }

    public void SetShaderResourceBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        if (rootSlot is not (Bones or PreviousBones or MorphDeltas or SmoothedNormals or >= ObjectData and <= LocalShadowData or SkinInfluences or LightProfiles))
        {
            throw new ArgumentOutOfRangeException(nameof(rootSlot), rootSlot, "Unsupported WebGPU shader resource slot.");
        }

        if (_renderPassOpen)
        {
            EmitBufferBinding(WebGpuCommandOpcode.SetShaderResourceBuffer, rootSlot, buffer.Value, offsetBytes);
        }
        else
        {
            _hasPendingSrv[rootSlot] = true;
            _pendingSrvHandle[rootSlot] = buffer.Value;
            _pendingSrvOffset[rootSlot] = offsetBytes;
        }
    }

    public void SetUnorderedAccessBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        EmitBufferBinding(WebGpuCommandOpcode.SetUnorderedAccessBuffer, rootSlot, buffer.Value, offsetBytes);
    }

    public void SetTexture(uint slot, RHITextureHandle texture)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, (uint)TextureSlotCount);
        if (_renderPassOpen)
        {
            EmitTexture(slot, texture.Value);
        }
        else
        {
            _hasPendingTex[slot] = true;
            _pendingTexHandle[slot] = texture.Value;
        }
    }

    public void SetVertexBuffer(uint slot, RHIBufferHandle buffer, uint strideBytes, uint offsetBytes = 0)
    {
        if (_renderPassOpen)
        {
            EmitVertexBuffer(slot, buffer.Value, strideBytes, offsetBytes);
        }
        else
        {
            _hasPendingVb = true;
            _pendingVbSlot = slot;
            _pendingVbHandle = buffer.Value;
            _pendingVbStride = strideBytes;
            _pendingVbOffset = offsetBytes;
        }
    }

    public void SetIndexBuffer(RHIBufferHandle buffer, RHIFormat format = RHIFormat.R32_UInt, uint offsetBytes = 0)
    {
        if (_renderPassOpen)
        {
            EmitIndexBuffer(buffer.Value, format, offsetBytes);
        }
        else
        {
            _hasPendingIb = true;
            _pendingIbHandle = buffer.Value;
            _pendingIbFormat = format;
            _pendingIbOffset = offsetBytes;
        }
    }

    public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0)
    {
        EnsureRenderPassOpen();
        EnsureCapacity(21);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.DrawIndexedInstanced;
        WriteUInt32(indexCount);
        WriteUInt32(instanceCount);
        WriteUInt32(startIndex);
        WriteInt32(baseVertex);
        WriteUInt32(startInstance);
    }

    public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0)
    {
        EnsureRenderPassOpen();
        EnsureCapacity(17);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.DrawInstanced;
        WriteUInt32(vertexCount);
        WriteUInt32(instanceCount);
        WriteUInt32(startVertex);
        WriteUInt32(startInstance);
    }

    public void DrawIndexedIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0)
    {
        EnsureRenderPassOpen();
        EnsureCapacity(13);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.DrawIndexedIndirect;
        WriteUInt32(argsBuffer.Value);
        WriteUInt32(maxCommandCount);
        WriteUInt32(argsOffsetBytes);
    }

    public void DrawIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0)
    {
        EnsureRenderPassOpen();
        EnsureCapacity(13);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.DrawIndirect;
        WriteUInt32(argsBuffer.Value);
        WriteUInt32(maxCommandCount);
        WriteUInt32(argsOffsetBytes);
    }

    public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ)
    {
        CloseRenderPassIfNeeded();
        if (_hasPendingPipeline)
        {
            EmitPipeline(_pendingPipeline);
            _hasPendingPipeline = false;
        }
        EnsureCapacity(13);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.Dispatch;
        WriteUInt32(groupCountX);
        WriteUInt32(groupCountY);
        WriteUInt32(groupCountZ);
    }

    public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes = 0)
    {
        CloseRenderPassIfNeeded();
        if (_hasPendingPipeline)
        {
            EmitPipeline(_pendingPipeline);
            _hasPendingPipeline = false;
        }
        EnsureCapacity(9);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.DispatchIndirect;
        WriteUInt32(argsBuffer.Value);
        WriteUInt32(argsOffsetBytes);
    }

    public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes)
    {
        CloseRenderPassIfNeeded();
        EnsureCapacity(33);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.CopyBuffer;
        WriteUInt32(dst.Value);
        WriteUInt64(dstOffset);
        WriteUInt32(src.Value);
        WriteUInt64(srcOffset);
        WriteUInt64(sizeBytes);
    }

    public void CopyTexture(RHITextureHandle dst, RHITextureHandle src)
    {
        CloseRenderPassIfNeeded();
        EnsureCapacity(9);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.CopyTexture;
        WriteUInt32(dst.Value);
        WriteUInt32(src.Value);
    }

    public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height)
    {
        CloseRenderPassIfNeeded();
        EnsureCapacity(33);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.CopyTextureRegion;
        WriteUInt32(dst.Value);
        WriteUInt32(dstX);
        WriteUInt32(dstY);
        WriteUInt32(src.Value);
        WriteUInt32(srcX);
        WriteUInt32(srcY);
        WriteUInt32(width);
        WriteUInt32(height);
    }

    private void EnsureRenderPassOpen()
    {
        if (_renderPassOpen)
        {
            return;
        }

        EmitBeginRenderPass();
        _renderPassOpen = true;
        _hasPendingClear = false;

        if (_hasPendingViewport)
        {
            EmitViewport(in _pendingViewport);
            _hasPendingViewport = false;
        }
        if (_hasPendingScissor)
        {
            EmitScissor(in _pendingScissor);
            _hasPendingScissor = false;
        }
        if (_hasPendingPipeline)
        {
            EmitPipeline(_pendingPipeline);
            _hasPendingPipeline = false;
        }
        if (_hasPendingStencilRef)
        {
            EmitStencilReference(_pendingStencilRef);
            _hasPendingStencilRef = false;
        }
        if (_hasPendingBlendConstant)
        {
            EmitBlendConstant(_pendingBlendConstant);
            _hasPendingBlendConstant = false;
        }
        if (_hasPendingRootConstants)
        {
            EmitRootConstants(_pendingRootConstSlot, _pendingRootConstOffset, _pendingRootConstLength);
            _hasPendingRootConstants = false;
        }
        for (int i = 0; i < _hasPendingCb.Length; i++)
        {
            if (_hasPendingCb[i])
            {
                EmitBufferBinding(WebGpuCommandOpcode.SetConstantBuffer, _pendingCbSlot[i], _pendingCbHandle[i], _pendingCbOffset[i]);
                _hasPendingCb[i] = false;
            }
        }
        for (int i = 0; i < _hasPendingSrv.Length; i++)
        {
            if (_hasPendingSrv[i])
            {
                EmitBufferBinding(WebGpuCommandOpcode.SetShaderResourceBuffer, (uint)i, _pendingSrvHandle[i], _pendingSrvOffset[i]);
                _hasPendingSrv[i] = false;
            }
        }
        for (int i = 0; i < _hasPendingTex.Length; i++)
        {
            if (_hasPendingTex[i])
            {
                EmitTexture((uint)i, _pendingTexHandle[i]);
                _hasPendingTex[i] = false;
            }
        }
        if (_hasPendingVb)
        {
            EmitVertexBuffer(_pendingVbSlot, _pendingVbHandle, _pendingVbStride, _pendingVbOffset);
            _hasPendingVb = false;
        }
        if (_hasPendingIb)
        {
            EmitIndexBuffer(_pendingIbHandle, _pendingIbFormat, _pendingIbOffset);
            _hasPendingIb = false;
        }
    }

    private void CloseRenderPassIfNeeded()
    {
        if (_renderPassOpen)
        {
            EnsureCapacity(1);
            _stream[_writePos++] = (byte)WebGpuCommandOpcode.EndRenderPass;
            _renderPassOpen = false;
        }
        else if (_hasPendingClear)
        {
            EmitBeginRenderPass();
            EnsureCapacity(1);
            _stream[_writePos++] = (byte)WebGpuCommandOpcode.EndRenderPass;
            _hasPendingClear = false;
        }
    }

    private void EmitBeginRenderPass()
    {
        int estimatedBytes = 2 + _colorTargetCount * 21 + 10;
        EnsureCapacity(estimatedBytes);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.BeginRenderPass;
        _stream[_writePos++] = (byte)_colorTargetCount;
        for (int i = 0; i < _colorTargetCount; i++)
        {
            WriteUInt32(_colorTargets[i]);
            bool clear = _colorClearFlags[i];
            _stream[_writePos++] = clear ? (byte)1 : (byte)0;
            if (clear)
            {
                WriteFloat(_colorClearValues[i].R);
                WriteFloat(_colorClearValues[i].G);
                WriteFloat(_colorClearValues[i].B);
                WriteFloat(_colorClearValues[i].A);
                _colorClearFlags[i] = false;
            }
        }
        WriteUInt32(_depthTarget);
        if (_depthTarget != 0)
        {
            _stream[_writePos++] = _depthClearFlag ? (byte)1 : (byte)0;
            if (_depthClearFlag)
            {
                WriteFloat(_depthClearValue);
                _stream[_writePos++] = _stencilClearValue;
                _depthClearFlag = false;
            }
        }
    }

    private void EmitViewport(in RHIViewport vp)
    {
        EnsureCapacity(25);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetViewport;
        WriteFloat(vp.X);
        WriteFloat(vp.Y);
        WriteFloat(vp.Width);
        WriteFloat(vp.Height);
        WriteFloat(vp.MinDepth);
        WriteFloat(vp.MaxDepth);
    }

    private void EmitScissor(in RHIScissorRect s)
    {
        EnsureCapacity(17);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetScissor;
        WriteInt32(s.Left);
        WriteInt32(s.Top);
        WriteInt32(s.Right);
        WriteInt32(s.Bottom);
    }

    private void EmitPipeline(uint handle)
    {
        EnsureCapacity(5);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetPipeline;
        WriteUInt32(handle);
    }

    private void EmitStencilReference(uint reference)
    {
        EnsureCapacity(5);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetStencilReference;
        WriteUInt32(reference);
    }

    private void EmitBlendConstant(Color4 factor)
    {
        EnsureCapacity(17);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetBlendConstant;
        WriteFloat(factor.R);
        WriteFloat(factor.G);
        WriteFloat(factor.B);
        WriteFloat(factor.A);
    }

    private void EmitRootConstants(uint rootSlot, uint ringOffset, uint byteLength)
    {
        EnsureCapacity(13);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetRootConstants;
        WriteUInt32(rootSlot);
        WriteUInt32(ringOffset);
        WriteUInt32(byteLength);
    }

    private void EmitBufferBinding(WebGpuCommandOpcode opcode, uint rootSlot, uint handle, ulong offsetBytes)
    {
        EnsureCapacity(17);
        _stream[_writePos++] = (byte)opcode;
        WriteUInt32(rootSlot);
        WriteUInt32(handle);
        WriteUInt64(offsetBytes);
    }

    private void EmitTexture(uint slot, uint handle)
    {
        EnsureCapacity(9);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetTexture;
        WriteUInt32(slot);
        WriteUInt32(handle);
    }

    private void EmitVertexBuffer(uint slot, uint handle, uint strideBytes, uint offsetBytes)
    {
        EnsureCapacity(17);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetVertexBuffer;
        WriteUInt32(slot);
        WriteUInt32(handle);
        WriteUInt32(strideBytes);
        WriteUInt32(offsetBytes);
    }

    private void EmitIndexBuffer(uint handle, RHIFormat format, uint offsetBytes)
    {
        EnsureCapacity(10);
        _stream[_writePos++] = (byte)WebGpuCommandOpcode.SetIndexBuffer;
        WriteUInt32(handle);
        _stream[_writePos++] = (byte)format;
        WriteUInt32(offsetBytes);
    }

    private void EnsureCapacity(int additionalBytes)
    {
        int required = _writePos + additionalBytes;
        if (required <= _stream.Length)
        {
            return;
        }

        int newSize = _stream.Length * 2;
        while (newSize < required)
        {
            newSize *= 2;
        }

        Array.Resize(ref _stream, newSize);
    }

    private void WriteUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_stream.AsSpan(_writePos, 4), value);
        _writePos += 4;
    }

    private void WriteInt32(int value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(_stream.AsSpan(_writePos, 4), value);
        _writePos += 4;
    }

    private void WriteUInt64(ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(_stream.AsSpan(_writePos, 8), value);
        _writePos += 8;
    }

    private void WriteFloat(float value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(_stream.AsSpan(_writePos, 4), value);
        _writePos += 4;
    }
}
