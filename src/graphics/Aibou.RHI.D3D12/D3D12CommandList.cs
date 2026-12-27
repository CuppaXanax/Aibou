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

namespace Aibou.RHI.D3D12;

internal sealed unsafe class D3D12CommandList : IRHICommandList
{
    private readonly D3D12RHIDevice _device;
    internal ID3D12GraphicsCommandList* Native;
    internal ID3D12GraphicsCommandList4* Native4;
    private ID3D12GraphicsCommandList6* _native6;
    internal bool IsOpen;
    private RHIPipelineKind? _boundKind;
    private RHIPipelineHandle _boundPipeline;
    private uint _boundAttachmentSampleCount = 1;
    private bool _hasBoundAttachments;
    private D3D_PRIMITIVE_TOPOLOGY _boundTopology;
    private RHIBufferHandle _boundVb;
    private uint _boundVbSlot = uint.MaxValue;
    private uint _boundVbOffset;
    private uint _boundVbStride;
    private RHIBufferHandle _boundIb;
    private RHIFormat _boundIbFormat;
    private uint _boundIbOffset;
    private ID3D12RootSignature* _graphicsBoundRootSignature;
    private ID3D12RootSignature* _computeBoundRootSignature;
    private readonly Stack<D3D12RHIDevice.ProfileScopeHandle> _openProfileScopes = [];
    private readonly List<D3D12RHIDevice.ProfileScopeRecord> _completedProfileScopes = [];

    public RHIQueueType QueueType { get; }
    internal bool HasFrameStartTimestamp { get; set; }
    internal IReadOnlyList<D3D12RHIDevice.ProfileScopeRecord> CompletedProfileScopes => _completedProfileScopes;
    internal bool BelongsTo(D3D12RHIDevice device) => ReferenceEquals(_device, device);

    internal void PushOpenProfileScope(D3D12RHIDevice.ProfileScopeHandle handle) => _openProfileScopes.Push(handle);
    internal bool TryPopOpenProfileScope(out D3D12RHIDevice.ProfileScopeHandle handle) => _openProfileScopes.TryPop(out handle);
    internal void AddCompletedProfileScope(D3D12RHIDevice.ProfileScopeRecord record) => _completedProfileScopes.Add(record);

    public void BeginProfileScope(string name) => _device.BeginProfileScope(this, name);

    public void EndProfileScope() => _device.EndProfileScope(this);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1508:Avoid dead conditional code", Justification = "COM QueryInterface populates cl6 via address-of (&).")]
    public D3D12CommandList(D3D12RHIDevice device, RHIQueueType queueType, ID3D12GraphicsCommandList* native)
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
        _boundPipeline = RHIPipelineHandle.Invalid;
        _boundTopology = D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_UNDEFINED;
        _boundVb = RHIBufferHandle.Invalid;
        _boundVbSlot = uint.MaxValue;
        _boundVbOffset = 0;
        _boundVbStride = 0;
        _boundIb = RHIBufferHandle.Invalid;
        _boundIbFormat = default;
        _boundIbOffset = 0;
        _graphicsBoundRootSignature = null;
        _computeBoundRootSignature = null;
        HasFrameStartTimestamp = false;
        _openProfileScopes.Clear();
        _completedProfileScopes.Clear();

        if (QueueType != RHIQueueType.Transfer)
        {
            ID3D12DescriptorHeap* heap = _device.ShaderVisibleSrvHeap;
            Native->SetDescriptorHeaps(1, &heap);
            var heapStart = _device.ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
            if (QueueType == RHIQueueType.Graphics)
            {
                Native->SetGraphicsRootSignature(_device.RootSignature);
                _graphicsBoundRootSignature = _device.RootSignature;
                Native->SetGraphicsRootDescriptorTable(4, heapStart);
                Native->SetGraphicsRootDescriptorTable(11, heapStart);
                Native->SetGraphicsRootDescriptorTable(7, heapStart);
                _boundKind = RHIPipelineKind.Graphics;
            }
            else
            {
                Native->SetComputeRootSignature(_device.RootSignature);
                _computeBoundRootSignature = _device.RootSignature;
                Native->SetComputeRootDescriptorTable(4, heapStart);
                Native->SetComputeRootDescriptorTable(7, heapStart);
                _boundKind = RHIPipelineKind.Compute;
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

    public void ResourceBarrier(ReadOnlySpan<RHIResourceBarrier> barriers)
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
                if (b.Before == RHIResourceState.UnorderedAccess)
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
                if (QueueType == RHIQueueType.Compute && b.After == RHIResourceState.ShaderResource)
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

    private D3D12_RESOURCE_STATES ToQueueCompatibleState(RHIResourceState state) =>
        QueueType == RHIQueueType.Compute && state == RHIResourceState.ShaderResource
            ? D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE
            : D3D12RHIDevice.ToD3D12State(state);

    public void SetRenderTargets(ReadOnlySpan<RHITextureHandle> colorTargets, RHITextureHandle depthTarget = default)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(colorTargets.Length, D3D12RHIDevice.ColorAttachmentLimit, nameof(colorTargets));
        _boundKind = RHIPipelineKind.Graphics;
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
        D3D12_CPU_DESCRIPTOR_HANDLE* rtvs = stackalloc D3D12_CPU_DESCRIPTOR_HANDLE[D3D12RHIDevice.ColorAttachmentLimit];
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

    public void ClearRenderTarget(RHITextureHandle target, Color4 color)
    {
        var rtv = _device.GetRtvHandle(target);
        float* rgba = stackalloc float[4] { color.R, color.G, color.B, color.A };
        Native->ClearRenderTargetView(rtv, rgba, 0, null);
    }

    public void ClearDepthStencil(RHITextureHandle target, float depth = 1f, byte stencil = 0)
    {
        var dsv = _device.GetDsvHandle(target);
        var flags = _device.GetTextureFormat(target) == RHIFormat.D24_UNorm_S8_UInt
            ? D3D12_CLEAR_FLAG_DEPTH | D3D12_CLEAR_FLAG_STENCIL
            : D3D12_CLEAR_FLAG_DEPTH;
        Native->ClearDepthStencilView(dsv, flags, depth, stencil, 0, null);
    }

    public void SetViewport(in RHIViewport viewport)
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

    public void SetScissor(in RHIScissorRect scissor)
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

    public void SetPipeline(RHIPipelineHandle pipeline)
    {
        if (pipeline == _boundPipeline && !pipeline.IsValid)
        {
            return;
        }

        PipelineEntry entry = _device.GetPipeline(pipeline);
        if (_hasBoundAttachments && entry.Kind == RHIPipelineKind.Graphics &&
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

        bool isCompute = entry.Kind == RHIPipelineKind.Compute;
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
        if (entry.Kind == RHIPipelineKind.Graphics && entry.Topology != _boundTopology)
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
            if (_boundKind == RHIPipelineKind.Compute || QueueType == RHIQueueType.Compute)
            {
                Native->SetComputeRoot32BitConstants(rootSlot, (uint)values.Length, ptr, 0);
            }
            else
            {
                Native->SetGraphicsRoot32BitConstants(rootSlot, (uint)values.Length, ptr, 0);
            }
        }
    }

    public void SetConstantBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        ulong gpuAddr = _device.GetBufferGpuAddress(buffer) + offsetBytes;
        if (_boundKind == RHIPipelineKind.Compute || QueueType == RHIQueueType.Compute)
        {
            Native->SetComputeRootConstantBufferView(rootSlot, gpuAddr);
        }
        else
        {
            Native->SetGraphicsRootConstantBufferView(rootSlot, gpuAddr);
        }
    }

    public void SetShaderResourceBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        ulong gpuAddr = _device.GetBufferGpuAddress(buffer) + offsetBytes;
        uint nativeRootSlot = rootSlot == 17u ? D3D12RHIDevice.SkinInfluenceParameter : rootSlot;
        if (_boundKind == RHIPipelineKind.Compute || QueueType == RHIQueueType.Compute)
        {
            Native->SetComputeRootShaderResourceView(nativeRootSlot, gpuAddr);
        }
        else
        {
            Native->SetGraphicsRootShaderResourceView(nativeRootSlot, gpuAddr);
        }
    }

    public void SetUnorderedAccessBuffer(uint rootSlot, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        ulong gpuAddr = _device.GetBufferGpuAddress(buffer) + offsetBytes;
        if (_boundKind == RHIPipelineKind.Compute || QueueType == RHIQueueType.Compute)
        {
            Native->SetComputeRootUnorderedAccessView(rootSlot, gpuAddr);
        }
        else
        {
            Native->SetGraphicsRootUnorderedAccessView(rootSlot, gpuAddr);
        }
    }

    public void SetTexture(uint slot, RHITextureHandle texture)
    {
        // Direct3D 12 uses bindless SRV descriptor heap indices passed via root constants.
    }

    public void SetShaderConstants(uint group, uint binding, ReadOnlySpan<uint> values)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RHIShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        if (shaderBinding.Kind != RHIBindingKind.UniformBuffer || shaderBinding.ByteSize == 0)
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

    public void SetShaderBuffer(uint group, uint binding, RHIBindingKind kind, RHIBufferHandle buffer, ulong offsetBytes = 0)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RHIShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        if (shaderBinding.Kind != kind || kind is not (
            RHIBindingKind.UniformBuffer or RHIBindingKind.ReadOnlyStorageBuffer or RHIBindingKind.ReadWriteStorageBuffer) ||
            (kind == RHIBindingKind.UniformBuffer && shaderBinding.ByteSize != 0))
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
            case RHIBindingKind.UniformBuffer:
                if ((info.Usage & RHIBufferUsage.Constant) == 0 || (offsetBytes & 255) != 0)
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
            case RHIBindingKind.ReadOnlyStorageBuffer:
                if ((info.Usage & RHIBufferUsage.ShaderResource) == 0)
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
            case RHIBindingKind.ReadWriteStorageBuffer:
                if ((info.Usage & RHIBufferUsage.UnorderedAccess) == 0)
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

    public void SetShaderTexture(uint group, uint binding, RHITextureHandle texture, bool writable = false)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RHIShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        if ((writable && shaderBinding.Kind != RHIBindingKind.StorageTexture2D) ||
            (!writable && shaderBinding.Kind is not (RHIBindingKind.Texture2D or RHIBindingKind.DepthTexture2D)))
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
            if ((info.Usage & RHITextureUsage.UnorderedAccess) == 0)
            {
                throw new ArgumentException("A writable texture requires unordered-access usage.", nameof(texture));
            }
            if (shaderBinding.StorageFormat != RHIFormat.Unknown && shaderBinding.StorageFormat != info.Format)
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
            if ((info.Usage & RHITextureUsage.ShaderResource) == 0)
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

    public void SetShaderSampler(uint group, uint binding, RHIBindingSamplerType sampler)
    {
        PipelineEntry pipeline = GetShaderLayoutPipeline();
        RHIShaderBinding shaderBinding = pipeline.ShaderLayout!.GetBinding(group, binding);
        RHIBindingSamplerType expected = shaderBinding.Kind == RHIBindingKind.ComparisonSampler
            ? RHIBindingSamplerType.Comparison
            : shaderBinding.SamplerType;
        if (shaderBinding.Kind is not (RHIBindingKind.Sampler or RHIBindingKind.ComparisonSampler) ||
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

    private bool IsComputeBinding() => _boundKind == RHIPipelineKind.Compute || QueueType == RHIQueueType.Compute;

    private static void ValidateTextureSampleType(
        RHIFormat format,
        RHIBindingKind kind,
        RHIBindingSampleType sampleType)
    {
        bool depth = format is RHIFormat.D16_UNorm or RHIFormat.D32_Float or RHIFormat.D24_UNorm_S8_UInt;
        bool unsigned = format is RHIFormat.R8_UInt or RHIFormat.R16_UInt or RHIFormat.R32_UInt;
        bool floating = !depth && !unsigned;
        if ((kind == RHIBindingKind.DepthTexture2D) != depth ||
            (sampleType == RHIBindingSampleType.Depth && !depth) ||
            ((sampleType is RHIBindingSampleType.Float or RHIBindingSampleType.UnfilterableFloat) && !floating) ||
            (sampleType == RHIBindingSampleType.Uint && !unsigned) ||
            sampleType == RHIBindingSampleType.Sint)
        {
            throw new ArgumentException($"Texture format {format} is incompatible with shader sample type {sampleType}.");
        }
    }

    public void SetVertexBuffer(uint slot, RHIBufferHandle buffer, uint strideBytes, uint offsetBytes = 0)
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

    public void SetIndexBuffer(RHIBufferHandle buffer, RHIFormat format = RHIFormat.R32_UInt, uint offsetBytes = 0)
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
            Format = D3D12RHIDevice.ToDxgiFormat(format)
        };
        Native->IASetIndexBuffer(&ibv);
    }

    public void DrawIndexedInstanced(uint indexCount, uint instanceCount = 1, uint startIndex = 0, int baseVertex = 0, uint startInstance = 0)
        => Native->DrawIndexedInstanced(indexCount, instanceCount, startIndex, baseVertex, startInstance);

    public void DrawInstanced(uint vertexCount, uint instanceCount = 1, uint startVertex = 0, uint startInstance = 0)
        => Native->DrawInstanced(vertexCount, instanceCount, startVertex, startInstance);

    public void DrawIndexedIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount, uint argsOffsetBytes = 0)
    {
        ID3D12Resource* res = _device.GetBufferResource(argsBuffer);
        Native->ExecuteIndirect(_device.DrawIndexedIndirectSignature, maxCommandCount, res, argsOffsetBytes, null, 0);
    }

    public void DrawIndirect(RHIBufferHandle argsBuffer, uint maxCommandCount = 1, uint argsOffsetBytes = 0)
    {
        ID3D12Resource* res = _device.GetBufferResource(argsBuffer);
        Native->ExecuteIndirect(_device.DrawIndirectSignature, maxCommandCount, res, argsOffsetBytes, null, 0);
    }

    public void Dispatch(uint groupCountX, uint groupCountY, uint groupCountZ)
        => Native->Dispatch(groupCountX, groupCountY, groupCountZ);

    public void DispatchIndirect(RHIBufferHandle argsBuffer, uint argsOffsetBytes = 0)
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

    public void CopyBuffer(RHIBufferHandle dst, ulong dstOffset, RHIBufferHandle src, ulong srcOffset, ulong sizeBytes)
    {
        Native->CopyBufferRegion(_device.GetBufferResource(dst), dstOffset, _device.GetBufferResource(src), srcOffset, sizeBytes);
    }

    public void CopyTexture(RHITextureHandle dst, RHITextureHandle src)
    {
        Native->CopyResource(_device.GetTextureResource(dst), _device.GetTextureResource(src));
    }

    public void ResolveTexture(RHITextureHandle dst, RHITextureHandle src)
    {
        ref readonly TextureEntry destination = ref _device.GetTextureInfo(dst);
        ref readonly TextureEntry source = ref _device.GetTextureInfo(src);
        if (source.SampleCount <= 1 || destination.SampleCount != 1 ||
            source.Width != destination.Width || source.Height != destination.Height ||
            source.Format != destination.Format ||
            source.CurrentState != D3D12_RESOURCE_STATE_RESOLVE_SOURCE ||
            destination.CurrentState != D3D12_RESOURCE_STATE_RESOLVE_DEST ||
            (source.Usage & RHITextureUsage.RenderTarget) == 0 ||
            (destination.Usage & RHITextureUsage.RenderTarget) == 0 ||
            (source.Usage & RHITextureUsage.DepthStencil) != 0 ||
            (destination.Usage & RHITextureUsage.DepthStencil) != 0)
        {
            throw new ArgumentException("Texture resolve requires a multisampled color source and a matching single-sample color destination.");
        }

        Native->ResolveSubresource(
            _device.GetTextureResource(dst), 0,
            _device.GetTextureResource(src), 0,
            D3D12RHIDevice.ToDxgiFormat(source.Format));
    }

    public void CopyTextureRegion(RHITextureHandle dst, uint dstX, uint dstY, RHITextureHandle src, uint srcX, uint srcY, uint width, uint height)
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
