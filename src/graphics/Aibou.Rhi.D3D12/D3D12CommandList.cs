using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D12_CLEAR_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_BARRIER_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_BARRIER_TYPE;

namespace Aibou.Rhi.D3D12;

internal sealed unsafe class D3D12CommandList : IRhiCommandList
{
    private readonly D3D12RhiDevice _device;
    internal ID3D12GraphicsCommandList* Native;
    internal ID3D12GraphicsCommandList4* Native4;
    private ID3D12GraphicsCommandList6* _native6;
    internal bool IsOpen;
    private RhiPipelineKind? _boundKind;
    private bool _graphicsRootSigBound;
    private bool _computeRootSigBound;
    private RhiPipelineHandle _boundPipeline;
    private D3D_PRIMITIVE_TOPOLOGY _boundTopology;
    private RhiBufferHandle _boundVb;
    private uint _boundVbSlot = uint.MaxValue;
    private uint _boundVbOffset;
    private uint _boundVbStride;
    private RhiBufferHandle _boundIb;
    private RhiFormat _boundIbFormat;
    private uint _boundIbOffset;

    public RhiQueueType QueueType { get; }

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
        _graphicsRootSigBound = false;
        _computeRootSigBound = false;
        _boundPipeline = RhiPipelineHandle.Invalid;
        _boundTopology = D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_UNDEFINED;
        _boundVb = RhiBufferHandle.Invalid;
        _boundVbSlot = uint.MaxValue;
        _boundVbOffset = 0;
        _boundVbStride = 0;
        _boundIb = RhiBufferHandle.Invalid;
        _boundIbFormat = default;
        _boundIbOffset = 0;

        if (QueueType != RhiQueueType.Transfer)
        {
            ID3D12DescriptorHeap* heap = _device.ShaderVisibleSrvHeap;
            Native->SetDescriptorHeaps(1, &heap);
            var heapStart = _device.ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
            if (QueueType == RhiQueueType.Graphics)
            {
                Native->SetGraphicsRootSignature(_device.RootSignature);
                Native->SetGraphicsRootDescriptorTable(4, heapStart);
                Native->SetGraphicsRootDescriptorTable(11, heapStart);
                Native->SetGraphicsRootDescriptorTable(7, heapStart);
                _graphicsRootSigBound = true;
                _boundKind = RhiPipelineKind.Graphics;
            }
            else
            {
                Native->SetComputeRootSignature(_device.RootSignature);
                Native->SetComputeRootDescriptorTable(4, heapStart);
                Native->SetComputeRootDescriptorTable(7, heapStart);
                _computeRootSigBound = true;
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
        Marshal.ThrowExceptionForHR(hr);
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
                    StateBefore = D3D12RhiDevice.ToD3D12State(b.Before),
                    StateAfter = D3D12RhiDevice.ToD3D12State(b.After)
                }
            };
            valid++;
        }

        if (valid > 0)
        {
            Native->ResourceBarrier((uint)valid, nativeBarriers);
        }
    }

    public void SetRenderTargets(ReadOnlySpan<RhiTextureHandle> colorTargets, RhiTextureHandle depthTarget = default)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(colorTargets.Length, D3D12RhiDevice.ColorAttachmentLimit, nameof(colorTargets));
        _boundKind = RhiPipelineKind.Graphics;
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
        if (pipeline == _boundPipeline)
        {
            return;
        }

        _boundPipeline = pipeline;

        var entry = _device.GetPipeline(pipeline);
        Native->SetPipelineState(entry.Pso);

        bool isCompute = entry.Kind == RhiPipelineKind.Compute;
        if (isCompute && !_computeRootSigBound)
        {
            var heapStart = _device.ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
            Native->SetComputeRootSignature(_device.RootSignature);
            Native->SetComputeRootDescriptorTable(4, heapStart);
            Native->SetComputeRootDescriptorTable(7, heapStart);
            _computeRootSigBound = true;
        }
        else if (!isCompute && !_graphicsRootSigBound)
        {
            var heapStart = _device.ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
            Native->SetGraphicsRootSignature(_device.RootSignature);
            Native->SetGraphicsRootDescriptorTable(4, heapStart);
            Native->SetGraphicsRootDescriptorTable(11, heapStart);
            Native->SetGraphicsRootDescriptorTable(7, heapStart);
            _graphicsRootSigBound = true;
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
