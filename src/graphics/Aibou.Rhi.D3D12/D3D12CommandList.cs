using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_CLEAR_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_BARRIER_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_BARRIER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;

namespace Aibou.Rhi.D3D12;

internal sealed unsafe class D3D12CommandList : IRhiCommandList
{
    private readonly D3D12RhiDevice _device;
    internal ID3D12GraphicsCommandList* Native;
    internal ID3D12GraphicsCommandList4* Native4;
    private ID3D12GraphicsCommandList6* _native6;
    internal bool IsOpen;
    private RhiPipelineKind? _boundKind;
    private RhiPipelineHandle _boundPipeline;
    private uint _boundAttachmentSampleCount = 1;
    private bool _hasBoundAttachments;
    private D3D_PRIMITIVE_TOPOLOGY _boundTopology;
    private RhiBufferHandle _boundVb;
    private uint _boundVbSlot = uint.MaxValue;
    private uint _boundVbOffset;
    private uint _boundVbStride;
    private RhiBufferHandle _boundIb;
    private RhiFormat _boundIbFormat;
    private uint _boundIbOffset;
    private ID3D12RootSignature* _graphicsBoundRootSignature;
    private ID3D12RootSignature* _computeBoundRootSignature;
    private readonly Stack<D3D12RhiDevice.ProfileScopeHandle> _openProfileScopes = [];
    private readonly List<D3D12RhiDevice.ProfileScopeRecord> _completedProfileScopes = [];

    public RhiQueueType QueueType { get; }
    internal bool HasFrameStartTimestamp { get; set; }
    internal IReadOnlyList<D3D12RhiDevice.ProfileScopeRecord> CompletedProfileScopes => _completedProfileScopes;
    internal bool BelongsTo(D3D12RhiDevice device) => ReferenceEquals(_device, device);

    internal void PushOpenProfileScope(D3D12RhiDevice.ProfileScopeHandle handle) => _openProfileScopes.Push(handle);
    internal bool TryPopOpenProfileScope(out D3D12RhiDevice.ProfileScopeHandle handle) => _openProfileScopes.TryPop(out handle);
    internal void AddCompletedProfileScope(D3D12RhiDevice.ProfileScopeRecord record) => _completedProfileScopes.Add(record);

    public void BeginProfileScope(string name) => _device.BeginProfileScope(this, name);

    public void EndProfileScope() => _device.EndProfileScope(this);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "COM QueryInterface populates cl6 via address-of (&).")]
    public D3D12CommandList(D3D12RhiDevice device, RhiQueueType queueType, ID3D12GraphicsCommandList* native)
    {
        _device = device;
        QueueType = queueType;
        Native = native;

        if (native != null)
        {
            Guid cl4Guid = typeof(ID3D12GraphicsCommandList4).GUID;
            ID3D12GraphicsCommandList4* cl4 = null;
            if (native->QueryInterface(&cl4Guid, (void**)&cl4) >= 0 && cl4 != null)
            {
                Native4 = cl4;
            }

            Guid cl6Guid = typeof(ID3D12GraphicsCommandList6).GUID;
            ID3D12GraphicsCommandList6* cl6 = null;
            if (native->QueryInterface(&cl6Guid, (void**)&cl6) >= 0 && cl6 != null)
            {
                _native6 = cl6;
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Interoperability", "CA1416:Validate platform compatibility", Justification = "ID3D12GraphicsCommandList4 is dynamically obtained via COM QueryInterface.")]
    internal void ReleaseNative()
    {
        if (_native6 != null)
        {
            _native6->Release();
            _native6 = null;
        }
        if (Native4 != null)
        {
            Native4->Release();
            Native4 = null;
        }
        if (Native != null)
        {
            Native->Release();
            Native = null;
        }
    }

    public void Reset(ID3D12CommandAllocator* allocator)
    {
        int hr = Native->Reset(allocator, null);
        Marshal.ThrowExceptionForHR(hr);
        IsOpen = true;
        _boundKind = null;
        _boundPipeline = RhiPipelineHandle.Invalid;
        _boundTopology = D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_UNDEFINED;
        _boundVb = RhiBufferHandle.Invalid;
        _boundVbSlot = uint.MaxValue;
        _boundVbOffset = 0;
        _boundVbStride = 0;
        _boundIb = RhiBufferHandle.Invalid;
        _boundIbFormat = default;
        _boundIbOffset = 0;
        _graphicsBoundRootSignature = null;
        _computeBoundRootSignature = null;
        HasFrameStartTimestamp = false;
        _openProfileScopes.Clear();
        _completedProfileScopes.Clear();

        if (QueueType != RhiQueueType.Transfer)
        {
            ID3D12DescriptorHeap* heap = _device.ShaderVisibleSrvHeap;
            Native->SetDescriptorHeaps(1, &heap);
            var heapStart = _device.ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
            if (QueueType == RhiQueueType.Graphics)
            {
                Native->SetGraphicsRootSignature(_device.RootSignature);
                _graphicsBoundRootSignature = _device.RootSignature;
                Native->SetGraphicsRootDescriptorTable(4, heapStart);
                Native->SetGraphicsRootDescriptorTable(11, heapStart);
                Native->SetGraphicsRootDescriptorTable(7, heapStart);
                _boundKind = RhiPipelineKind.Graphics;
            }
            else
            {
                Native->SetComputeRootSignature(_device.RootSignature);
                _computeBoundRootSignature = _device.RootSignature;
                Native->SetComputeRootDescriptorTable(4, heapStart);
                Native->SetComputeRootDescriptorTable(7, heapStart);
                _boundKind = RhiPipelineKind.Compute;
            }
        }
    }

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        int hr = Native->Close();
        if (hr < 0)
        {
            throw new InvalidOperationException($"Failed to close the {QueueType} D3D12 command list (HRESULT 0x{hr:X8}).");
        }
        IsOpen = false;
    }

    public void ResourceBarrier(ReadOnlySpan<RhiResourceBarrier> barriers)
    {
        if (barriers.IsEmpty)
        {
            return;
        }

        int count = barriers.Length;
        D3D12_RESOURCE_BARRIER* nativeBarriers = stackalloc D3D12_RESOURCE_BARRIER[count];
        int valid = 0;

        for (int i = 0; i < count; i++)
        {
            ref readonly var b = ref barriers[i];
            ID3D12Resource* res = b.Texture.IsValid
                ? _device.GetTextureResource(b.Texture)
                : _device.GetBufferResource(b.Buffer);

            if (res == null)
            {
                continue;
            }

            if (b.Before == b.After)
            {
                if (b.Before == RhiResourceState.UnorderedAccess)
                {
                    nativeBarriers[valid++] = new D3D12_RESOURCE_BARRIER
                    {
                        Type = D3D12_RESOURCE_BARRIER_TYPE_UAV,
                        Flags = D3D12_RESOURCE_BARRIER_FLAG_NONE,
                        Anonymous = new D3D12_RESOURCE_BARRIER._Anonymous_e__Union
                        {
                            UAV = new D3D12_RESOURCE_UAV_BARRIER { pResource = res }
                        }
                    };
                }
                continue;
            }

            nativeBarriers[valid] = new D3D12_RESOURCE_BARRIER
            {
                Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                Flags = D3D12_RESOURCE_BARRIER_FLAG_NONE,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = res,
                    Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                    StateBefore = ToQueueCompatibleState(b.Before),
                    StateAfter = ToQueueCompatibleState(b.After)
                }
            };
            valid++;
            if (b.Texture.IsValid)
            {
                _device.SetTextureState(b.Texture, b.After);
            }
            else
            {
                _device.SetBufferState(b.Buffer, ToQueueCompatibleState(b.After));
                if (QueueType == RhiQueueType.Compute && b.After == RhiResourceState.ShaderResource)
                {
                    _device.TrackComputeShaderResourceBuffer(b.Buffer);
                }
            }
        }

        if (valid > 0)
        {
            Native->ResourceBarrier((uint)valid, nativeBarriers);
        }
    }

    private D3D12_RESOURCE_STATES ToQueueCompatibleState(RhiResourceState state) =>
        QueueType == RhiQueueType.Compute && state == RhiResourceState.ShaderResource
            ? D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE
            : D3D12RhiDevice.ToD3D12State(state);

    public void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(colorTargets.Length, D3D12RhiDevice.ColorAttachmentLimit, nameof(colorTargets));
        _boundKind = RhiPipelineKind.Graphics;
        uint sampleCount = colorTargets.IsEmpty
            ? depthTarget.IsValid ? _device.GetTextureInfo(depthTarget).SampleCount : 1
            : _device.GetTextureInfo(colorTargets[0]).SampleCount;
        for (int i = 1; i < colorTargets.Length; i++)
        {
            if (_device.GetTextureInfo(colorTargets[i]).SampleCount != sampleCount)
            {
                throw new ArgumentException("All color attachments must have the same sample count.", nameof(colorTargets));
            }
        }
        if (depthTarget.IsValid && _device.GetTextureInfo(depthTarget).SampleCount != sampleCount)
        {
            throw new ArgumentException("Color and depth attachments must have the same sample count.", nameof(depthTarget));
        }
        _boundAttachmentSampleCount = sampleCount;
        _hasBoundAttachments = colorTargets.Length > 0 || depthTarget.IsValid;
        D3D12_CPU_DESCRIPTOR_HANDLE* rtvs = stackalloc D3D12_CPU_DESCRIPTOR_HANDLE[D3D12RhiDevice.ColorAttachmentLimit];
        uint count = (uint)colorTargets.Length;
        for (int i = 0; i < count; i++)
        {
            rtvs[i] = _device.GetRtvHandle(colorTargets[i]);
        }

        if (depthTarget.IsValid)
        {
            var dsv = _device.GetDsvHandle(depthTarget);
            Native->OMSetRenderTargets(count, count > 0 ? rtvs : null, BOOL.FALSE, &dsv);
        }
        else
        {
            Native->OMSetRenderTargets(count, count > 0 ? rtvs : null, BOOL.FALSE, null);
        }
    }

    public void ClearRenderTarget(RhiTextureHandle target, Color4 color)
    {
        var rtv = _device.GetRtvHandle(target);
        float* rgba = stackalloc float[4] { color.R, color.G, color.B, color.A };
        Native->ClearRenderTargetView(rtv, rgba, 0, null);
    }

    public void ClearDepthStencil(RhiTextureHandle target, float depth = 1f, byte stencil = 0)
    {
        var dsv = _device.GetDsvHandle(target);
        var flags = _device.GetTextureFormat(target) == RhiFormat.D24_UNorm_S8_UInt
            ? D3D12_CLEAR_FLAG_DEPTH | D3D12_CLEAR_FLAG_STENCIL
            : D3D12_CLEAR_FLAG_DEPTH;
        Native->ClearDepthStencilView(dsv, flags, depth, stencil, 0, null);
    }

    public void SetViewport(in RhiViewport viewport)
    {
        var vp = new D3D12_VIEWPORT
        {
            TopLeftX = viewport.X,
            TopLeftY = viewport.Y,
            Width = viewport.Width,
            Height = viewport.Height,
            MinDepth = viewport.MinDepth,
            MaxDepth = viewport.MaxDepth
        };
        Native->RSSetViewports(1, &vp);
    }

    public void SetScissor(in RhiScissorRect scissor)
    {
        var rect = new RECT
        {
            left = scissor.Left,
            top = scissor.Top,
            right = scissor.Right,
            bottom = scissor.Bottom
        };
        Native->RSSetScissorRects(1, &rect);
    }

    public void SetPipeline(RhiPipelineHandle pipeline)
    {
        if (pipeline == _boundPipeline && !pipeline.IsValid)
        {
            return;
        }

        PipelineEntry entry = _device.GetPipeline(pipeline);
        if (_hasBoundAttachments && entry.Kind == RhiPipelineKind.Graphics &&
            entry.SampleCount != _boundAttachmentSampleCount)
        {
            throw new ArgumentException("The graphics pipeline sample count does not match the active attachments.", nameof(pipeline));
        }
        if (pipeline == _boundPipeline)
        {
            return;
        }

        _boundPipeline = pipeline;

        Native->SetPipelineState(entry.Pso);

        bool isCompute = entry.Kind == RhiPipelineKind.Compute;
        ID3D12RootSignature* rootSignature = entry.RootSignature != null ? entry.RootSignature : _device.RootSignature;
        bool sharedSignature = rootSignature == _device.RootSignature;
        if (isCompute && _computeBoundRootSignature != rootSignature)
        {
            Native->SetComputeRootSignature(rootSignature);
            if (sharedSignature)
            {
                var heapStart = _device.ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
                Native->SetComputeRootDescriptorTable(4, heapStart);
                Native->SetComputeRootDescriptorTable(7, heapStart);
            }
            _computeBoundRootSignature = rootSignature;
        }
        else if (!isCompute && _graphicsBoundRootSignature != rootSignature)
        {
            Native->SetGraphicsRootSignature(rootSignature);
            if (sharedSignature)
            {
                var heapStart = _device.ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
                Native->SetGraphicsRootDescriptorTable(4, heapStart);
                Native->SetGraphicsRootDescriptorTable(11, heapStart);
                Native->SetGraphicsRootDescriptorTable(7, heapStart);
            }
            _graphicsBoundRootSignature = rootSignature;
        }

        _boundKind = entry.Kind;
        if (entry.Kind == RhiPipelineKind.Graphics && entry.Topology != _boundTopology)
        {
            Native->IASetPrimitiveTopology(entry.Topology);
            _boundTopology = entry.Topology;
        }
    }

    public void SetStencilReference(uint reference) => Native->OMSetStencilRef(reference);

    public void SetBlendConstant(Color4 factor)
    {
        float* rgba = stackalloc float[4] { factor.R, factor.G, factor.B, factor.A };
        Native->OMSetBlendFactor(rgba);
    }

    public void SetRootConstants(uint rootSlot, ReadOnlySpan<uint> values)
    {
        if (values.IsEmpty)
        {
            return;
        }

        fixed (uint* ptr = values)
        {
            if (_boundKind == RhiPipelineKind.Compute || QueueType == RhiQueueType.Compute)
            {
                Native->SetComputeRoot32BitConstants(rootSlot, (uint)values.Length, ptr, 0);
            }
            else
            {
                Native->SetGraphicsRoot32BitConstants(rootSlot, (uint)values.Length, ptr, 0);
            }
        }
    }

    public void SetConstantBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0)
    {
        ulong gpuAddr = _device.GetBufferGpuAddress(buffer) + offsetBytes;
        if (_boundKind == RhiPipelineKind.Compute || QueueType == RhiQueueType.Compute)
        {
            Native->SetComputeRootConstantBufferView(rootSlot, gpuAddr);
        }
        else
        {
            Native->SetGraphicsRootConstantBufferView(rootSlot, gpuAddr);
        }
    }

    public void SetShaderResourceBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0)
    {
        ulong gpuAddr = _device.GetBufferGpuAddress(buffer) + offsetBytes;
        uint nativeRootSlot = rootSlot == 17u ? D3D12RhiDevice.SkinInfluenceParameter : rootSlot;
        if (_boundKind == RhiPipelineKind.Compute || QueueType == RhiQueueType.Compute)
        {
            Native->SetComputeRootShaderResourceView(nativeRootSlot, gpuAddr);
        }
        else
        {
            Native->SetGraphicsRootShaderResourceView(nativeRootSlot, gpuAddr);
        }
    }

    public void SetUnorderedAccessBuffer(uint rootSlot, RhiBufferHandle buffer, ulong offsetBytes = 0)
    {
        ulong gpuAddr = _device.GetBufferGpuAddress(buffer) + offsetBytes;
        if (_boundKind == RhiPipelineKind.Compute || QueueType == RhiQueueType.Compute)
        {
            Native->SetComputeRootUnorderedAccessView(rootSlot, gpuAddr);
        }
        else
        {
            Native->SetGraphicsRootUnorderedAccessView(rootSlot, gpuAddr);
        }
    }

    public void SetTexture(uint slot, RhiTextureHandle texture)
    {
        // Direct3D 12 uses bindless SRV descriptor heap indices passed via root constants.
    }

    public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RhiShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        if (shaderBinding.Kind != RhiBindingKind.UniformBuffer || shaderBinding.ByteSize == 0)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} is not inline constants.", nameof(binding));
        }
        if ((ulong)values.Length * sizeof(uint) != shaderBinding.ByteSize)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} requires exactly {shaderBinding.ByteSize} bytes.", nameof(values));
        }

        ShaderBindingEntry entry = GetShaderBindingEntry(pipeline, group, binding);
        if (entry.ParameterKind == ShaderBindingParameterKind.RootConstants)
        {
            uint count = (uint)values.Length;
            fixed (uint* valuePtr = values)
            {
                if (IsComputeBinding())
                {
                    Native->SetComputeRoot32BitConstants(entry.RootParameter, count, valuePtr, 0);
                }
                else
                {
                    Native->SetGraphicsRoot32BitConstants(entry.RootParameter, count, valuePtr, 0);
                }
            }
        }
        else
        {
            ulong gpuAddress = _device.UploadShaderConstants(values, shaderBinding.ByteSize);
            if (IsComputeBinding())
            {
                Native->SetComputeRootConstantBufferView(entry.RootParameter, gpuAddress);
            }
            else
            {
                Native->SetGraphicsRootConstantBufferView(entry.RootParameter, gpuAddress);
            }
        }
    }

    public void SetShaderBuffer(uint group, uint binding, RhiBindingKind kind, RhiBufferHandle buffer, ulong offsetBytes = 0)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RhiShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        if (shaderBinding.Kind != kind || kind is not (
            RhiBindingKind.UniformBuffer or RhiBindingKind.ReadOnlyStorageBuffer or RhiBindingKind.ReadWriteStorageBuffer) ||
            (kind == RhiBindingKind.UniformBuffer && shaderBinding.ByteSize != 0))
        {
            throw new ArgumentException($"Shader binding {group}:{binding} does not accept a {kind} buffer.", nameof(kind));
        }
        if (!shaderBinding.HasDynamicOffset && offsetBytes != 0)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} does not declare a dynamic offset.", nameof(offsetBytes));
        }
        if (!_device.IsBufferActive(buffer))
        {
            throw new ArgumentException("The shader buffer handle is invalid or inactive.", nameof(buffer));
        }

        ref readonly BufferEntry info = ref _device.GetBufferInfo(buffer);
        if (!info.Active || info.Resource == null)
        {
            throw new ArgumentException("The shader buffer handle is not active.", nameof(buffer));
        }
        if (offsetBytes >= info.SizeBytes || (offsetBytes & 3) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offsetBytes), "The shader buffer offset must be in range and four-byte aligned.");
        }

        ShaderBindingEntry entry = GetShaderBindingEntry(pipeline, group, binding);
        switch (kind)
        {
            case RhiBindingKind.UniformBuffer:
                if ((info.Usage & RhiBufferUsage.Constant) == 0 || (offsetBytes & 255) != 0)
                {
                    throw new ArgumentException("A uniform buffer requires constant usage and a 256-byte aligned offset.", nameof(buffer));
                }
                if (IsComputeBinding())
                {
                    Native->SetComputeRootConstantBufferView(entry.RootParameter, info.GpuVirtualAddress + offsetBytes);
                }
                else
                {
                    Native->SetGraphicsRootConstantBufferView(entry.RootParameter, info.GpuVirtualAddress + offsetBytes);
                }
                break;
            case RhiBindingKind.ReadOnlyStorageBuffer:
                if ((info.Usage & RhiBufferUsage.ShaderResource) == 0)
                {
                    throw new ArgumentException("A read-only storage buffer requires shader-resource usage.", nameof(buffer));
                }
                if (IsComputeBinding())
                {
                    Native->SetComputeRootShaderResourceView(entry.RootParameter, info.GpuVirtualAddress + offsetBytes);
                }
                else
                {
                    Native->SetGraphicsRootShaderResourceView(entry.RootParameter, info.GpuVirtualAddress + offsetBytes);
                }
                break;
            case RhiBindingKind.ReadWriteStorageBuffer:
                if ((info.Usage & RhiBufferUsage.UnorderedAccess) == 0)
                {
                    throw new ArgumentException("A read-write storage buffer requires unordered-access usage.", nameof(buffer));
                }
                if (IsComputeBinding())
                {
                    Native->SetComputeRootUnorderedAccessView(entry.RootParameter, info.GpuVirtualAddress + offsetBytes);
                }
                else
                {
                    Native->SetGraphicsRootUnorderedAccessView(entry.RootParameter, info.GpuVirtualAddress + offsetBytes);
                }
                break;
        }
    }

    public void SetShaderTexture(uint group, uint binding, RhiTextureHandle texture, bool writable = false)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RhiShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        if ((writable && shaderBinding.Kind != RhiBindingKind.StorageTexture2D) ||
            (!writable && shaderBinding.Kind is not (RhiBindingKind.Texture2D or RhiBindingKind.DepthTexture2D)))
        {
            throw new ArgumentException($"Shader binding {group}:{binding} is not a compatible {(writable ? "writable" : "sampled")} texture.", nameof(writable));
        }
        if (!_device.IsTextureActive(texture))
        {
            throw new ArgumentException("The shader texture handle is invalid or inactive.", nameof(texture));
        }

        ref readonly TextureEntry info = ref _device.GetTextureInfo(texture);
        if (!info.Active || info.Resource == null)
        {
            throw new ArgumentException("The shader texture handle is not active.", nameof(texture));
        }
        ShaderBindingEntry entry = GetShaderBindingEntry(pipeline, group, binding);
        BindlessDescriptorIndex descriptor;
        if (writable)
        {
            if ((info.Usage & RhiTextureUsage.UnorderedAccess) == 0)
            {
                throw new ArgumentException("A writable texture requires unordered-access usage.", nameof(texture));
            }
            if (shaderBinding.StorageFormat != RhiFormat.Unknown && shaderBinding.StorageFormat != info.Format)
            {
                throw new ArgumentException($"Storage texture {group}:{binding} requires {shaderBinding.StorageFormat}, got {info.Format}.", nameof(texture));
            }
            descriptor = info.BindlessUavIndex;
            if (entry.ParameterKind != ShaderBindingParameterKind.StorageTexture)
            {
                throw new InvalidOperationException("The active shader layout has an invalid storage-texture parameter.");
            }
        }
        else
        {
            if ((info.Usage & RhiTextureUsage.ShaderResource) == 0)
            {
                throw new ArgumentException("A sampled texture requires shader-resource usage.", nameof(texture));
            }
            ValidateTextureSampleType(info.Format, shaderBinding.Kind, shaderBinding.SampleType);
            descriptor = info.BindlessIndex;
            if (entry.ParameterKind != ShaderBindingParameterKind.SampledTexture)
            {
                throw new InvalidOperationException("The active shader layout has an invalid sampled-texture parameter.");
            }
        }

        D3D12_GPU_DESCRIPTOR_HANDLE table = _device.GetShaderVisibleGpuHandle(descriptor);
        if (IsComputeBinding())
        {
            Native->SetComputeRootDescriptorTable(entry.RootParameter, table);
        }
        else
        {
            Native->SetGraphicsRootDescriptorTable(entry.RootParameter, table);
        }
    }

    public void SetShaderSampler(uint group, uint binding, RhiBindingSamplerType sampler)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RhiShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        RhiBindingSamplerType expected = shaderBinding.Kind == RhiBindingKind.ComparisonSampler
            ? RhiBindingSamplerType.Comparison
            : shaderBinding.SamplerType;
        if (shaderBinding.Kind is not (RhiBindingKind.Sampler or RhiBindingKind.ComparisonSampler) ||
            expected != sampler)
        {
            throw new ArgumentException($"Shader binding {group}:{binding} does not accept a {sampler} sampler.", nameof(sampler));
        }
    }

    private PipelineEntry GetShaderLayoutPipeline()
    {
        if (!_boundPipeline.IsValid)
        {
            throw new InvalidOperationException("Set a pipeline with a generated shader layout before binding shader resources.");
        }
        PipelineEntry pipeline = _device.GetPipeline(_boundPipeline);
        if (pipeline.ShaderLayout is null)
        {
            throw new InvalidOperationException("The active pipeline does not use a generated shader layout.");
        }
        return pipeline;
    }

    private static ShaderBindingEntry GetShaderBindingEntry(PipelineEntry pipeline, uint group, uint binding)
    {
        foreach (ShaderBindingEntry entry in pipeline.ShaderBindings!)
        {
            if (entry.Group == group && entry.Binding == binding)
            {
                return entry;
            }
        }
        throw new InvalidOperationException($"Active D3D12 layout does not declare binding {group}:{binding}.");
    }

    private bool IsComputeBinding() => _boundKind == RhiPipelineKind.Compute || QueueType == RhiQueueType.Compute;

    private static void ValidateTextureSampleType(
        RhiFormat format,
        RhiBindingKind kind,
        RhiBindingSampleType sampleType)
    {
        bool depth = format is RhiFormat.D16_UNorm or RhiFormat.D32_Float or RhiFormat.D24_UNorm_S8_UInt;
        bool unsigned = format is RhiFormat.R8_UInt or RhiFormat.R16_UInt or RhiFormat.R32_UInt;
        bool floating = !depth && !unsigned;
        if ((kind == RhiBindingKind.DepthTexture2D) != depth ||
            (sampleType == RhiBindingSampleType.Depth && !depth) ||
            ((sampleType is RhiBindingSampleType.Float or RhiBindingSampleType.UnfilterableFloat) && !floating) ||
            (sampleType == RhiBindingSampleType.Uint && !unsigned) ||
            sampleType == RhiBindingSampleType.Sint)
        {
            throw new ArgumentException($"Texture format {format} is incompatible with shader sample type {sampleType}.");
        }
    }

    public void SetVertexBuffer(uint slot, RhiBufferHandle buffer, uint strideBytes, uint offsetBytes = 0)
    {
        if (slot == _boundVbSlot && buffer == _boundVb && offsetBytes == _boundVbOffset && strideBytes == _boundVbStride)
        {
            return;
        }

        _boundVbSlot = slot;
        _boundVb = buffer;
        _boundVbOffset = offsetBytes;
        _boundVbStride = strideBytes;

        ref readonly var info = ref _device.GetBufferInfo(buffer);
        var vbv = new D3D12_VERTEX_BUFFER_VIEW
        {
            BufferLocation = info.GpuVirtualAddress + offsetBytes,
            SizeInBytes = (uint)(info.SizeBytes - offsetBytes),
            StrideInBytes = strideBytes
        };
        Native->IASetVertexBuffers(slot, 1, &vbv);
    }

    public void SetIndexBuffer(RhiBufferHandle buffer, RhiFormat format = RhiFormat.R32_UInt, uint offsetBytes = 0)
    {
        if (buffer == _boundIb && format == _boundIbFormat && offsetBytes == _boundIbOffset)
        {
            return;
        }

        _boundIb = buffer;
        _boundIbFormat = format;
        _boundIbOffset = offsetBytes;

        ref readonly var info = ref _device.GetBufferInfo(buffer);
        var ibv = new D3D12_INDEX_BUFFER_VIEW
        {
            BufferLocation = info.GpuVirtualAddress + offsetBytes,
            SizeInBytes = (uint)(info.SizeBytes - offsetBytes),
            Format = D3D12RhiDevice.ToDxgiFormat(format)
        };
        Native->IASetIndexBuffer(&ibv);
    }

    public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0)
        => Native->DrawIndexedInstanced(indexCount, instanceCount, startIndex, baseVertex, startInstance);

    public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0)
        => Native->DrawInstanced(vertexCount, instanceCount, startVertex, startInstance);

    public void DrawIndexedIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0)
    {
        ID3D12Resource* res = _device.GetBufferResource(argsBuffer);
        Native->ExecuteIndirect(_device.DrawIndexedIndirectSignature, maxCommandCount, res, argsOffsetBytes, null, 0);
    }

    public void DrawIndirect(RhiBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0)
    {
        ID3D12Resource* res = _device.GetBufferResource(argsBuffer);
        Native->ExecuteIndirect(_device.DrawIndirectSignature, maxCommandCount, res, argsOffsetBytes, null, 0);
    }

    public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ)
        => Native->Dispatch(groupCountX, groupCountY, groupCountZ);

    public void DispatchIndirect(RhiBufferHandle argsBuffer, uint argsOffsetBytes = 0)
    {
        ID3D12Resource* res = _device.GetBufferResource(argsBuffer);
        Native->ExecuteIndirect(_device.DispatchIndirectSignature, 1, res, argsOffsetBytes, null, 0);
    }

    public void DispatchMesh(uint groupCountX, uint groupCountY, uint groupCountZ)
    {
        if (_native6 == null)
        {
            throw new NotSupportedException("ID3D12GraphicsCommandList6 is unavailable on this adapter.");
        }

        Debug.Assert(
            groupCountX <= 65535u &&
            groupCountY <= 65535u &&
            groupCountZ <= 65535u &&
            (ulong)groupCountX * groupCountY * groupCountZ <= (1UL << 22),
            "DispatchMesh group counts exceed D3D12 limits.");

        _native6->DispatchMesh(groupCountX, groupCountY, groupCountZ);
    }

    public void CopyBuffer(RhiBufferHandle dst, ulong dstOffset, RhiBufferHandle src, ulong srcOffset, ulong sizeBytes)
    {
        Native->CopyBufferRegion(_device.GetBufferResource(dst), dstOffset, _device.GetBufferResource(src), srcOffset, sizeBytes);
    }

    public void CopyTexture(RhiTextureHandle dst, RhiTextureHandle src)
    {
        Native->CopyResource(_device.GetTextureResource(dst), _device.GetTextureResource(src));
    }

    public void ResolveTexture(RhiTextureHandle dst, RhiTextureHandle src)
    {
        ref readonly TextureEntry destination = ref _device.GetTextureInfo(dst);
        ref readonly TextureEntry source = ref _device.GetTextureInfo(src);
        if (source.SampleCount <= 1 || destination.SampleCount != 1 ||
            source.Width != destination.Width || source.Height != destination.Height ||
            source.Format != destination.Format ||
            source.CurrentState != D3D12_RESOURCE_STATE_RESOLVE_SOURCE ||
            destination.CurrentState != D3D12_RESOURCE_STATE_RESOLVE_DEST ||
            (source.Usage & RhiTextureUsage.RenderTarget) == 0 ||
            (destination.Usage & RhiTextureUsage.RenderTarget) == 0 ||
            (source.Usage & RhiTextureUsage.DepthStencil) != 0 ||
            (destination.Usage & RhiTextureUsage.DepthStencil) != 0)
        {
            throw new ArgumentException("Texture resolve requires a multisampled color source and a matching single-sample color destination.");
        }

        Native->ResolveSubresource(
            _device.GetTextureResource(dst), 0,
            _device.GetTextureResource(src), 0,
            D3D12RhiDevice.ToDxgiFormat(source.Format));
    }

    public void CopyTextureRegion(RhiTextureHandle dst, uint dstX, uint dstY, RhiTextureHandle src, uint srcX, uint srcY, uint width, uint height)
    {
        if (width == 0 || height == 0)
        {
            return;
        }

        var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
        {
            pResource = _device.GetTextureResource(dst),
            Type = D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
            SubresourceIndex = 0
        };
        var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
        {
            pResource = _device.GetTextureResource(src),
            Type = D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
            SubresourceIndex = 0
        };
        var srcBox = new D3D12_BOX
        {
            left = srcX,
            top = srcY,
            front = 0,
            right = srcX + width,
            bottom = srcY + height,
            back = 1
        };
        Native->CopyTextureRegion(&dstLoc, dstX, dstY, 0, &srcLoc, &srcBox);
    }
}
