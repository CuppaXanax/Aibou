using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Memory;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_FEATURE_LEVEL;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CPU_PAGE_PROPERTY;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DEPTH_WRITE_MASK;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FEATURE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILL_MODE;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INDIRECT_ARGUMENT_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_MEMORY_POOL;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_LAYOUT;
using static TerraFX.Interop.DirectX.DXGI_ADAPTER_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;

namespace Aibou.Rhi.D3D12;

public sealed unsafe partial class D3D12RhiDevice
{
    private static void ValidateTextureSampleCount(uint sampleCount)
    {
        if (sampleCount is not (1 or 2 or 4 or 8))
        {
            throw new ArgumentOutOfRangeException(nameof(sampleCount), "Texture sample count must be 1, 2, 4, or 8.");
        }
    }

    private bool SupportsSampleCount(RhiFormat format, uint sampleCount)
    {
        if (sampleCount == 1)
        {
            return true;
        }

        D3D12_FEATURE_DATA_MULTISAMPLE_QUALITY_LEVELS query = new()
        {
            Format = ToDxgiFormat(format),
            SampleCount = sampleCount,
            Flags = 0
        };
        return _device->CheckFeatureSupport(
            D3D12_FEATURE_MULTISAMPLE_QUALITY_LEVELS,
            &query,
            (uint)sizeof(D3D12_FEATURE_DATA_MULTISAMPLE_QUALITY_LEVELS)) >= 0 &&
            query.NumQualityLevels > 0;
    }

    private uint GetMaxSceneSampleCount()
    {
        foreach (uint sampleCount in new uint[] { 8, 4, 2 })
        {
            if (SupportsSampleCount(RhiFormat.R16G16B16A16_Float, sampleCount) &&
                SupportsSampleCount(RhiFormat.R16G16_Float, sampleCount) &&
                SupportsSampleCount(RhiFormat.D24_UNorm_S8_UInt, sampleCount))
            {
                return sampleCount;
            }
        }

        return 1;
    }

    private void ValidatePipelineSampleCount(uint sampleCount, ReadOnlySpan<RhiFormat> colorFormats, RhiFormat depthFormat, bool usesDepth)
    {
        ValidateTextureSampleCount(sampleCount);
        foreach (RhiFormat format in colorFormats)
        {
            if (!SupportsSampleCount(format, sampleCount))
            {
                throw new NotSupportedException($"The D3D12 device does not support {sampleCount} samples for color format {format}.");
            }
        }

        if (usesDepth && !SupportsSampleCount(depthFormat, sampleCount))
        {
            throw new NotSupportedException($"The D3D12 device does not support {sampleCount} samples for depth format {depthFormat}.");
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "D3D12 resource creation populates the native output pointer.")]
    private ID3D12Resource* CreateRawBufferResource(ulong sizeBytes, D3D12_HEAP_TYPE heapType, D3D12_RESOURCE_STATES initialState, D3D12_RESOURCE_FLAGS flags)
    {
        var heapProps = new D3D12_HEAP_PROPERTIES
        {
            Type = heapType,
            CPUPageProperty = D3D12_CPU_PAGE_PROPERTY_UNKNOWN,
            MemoryPoolPreference = D3D12_MEMORY_POOL_UNKNOWN
        };
        var resDesc = new D3D12_RESOURCE_DESC
        {
            Dimension = D3D12_RESOURCE_DIMENSION_BUFFER,
            Width = System.Math.Max(256UL, sizeBytes),
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = DXGI_FORMAT_UNKNOWN,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
            Flags = flags
        };
        Guid resGuid = typeof(ID3D12Resource).GUID;
        ID3D12Resource* res = null;
        (MemoryDomain Domain, long Bytes)? allocation = ReserveGpuAllocation(in resDesc, heapType);
        try
        {
            Marshal.ThrowExceptionForHR(_device->CreateCommittedResource(&heapProps, D3D12_HEAP_FLAG_NONE, &resDesc, initialState, null, &resGuid, (void**)&res));
            RegisterGpuAllocation(res, allocation);
        }
        catch
        {
            if (res != null)
            {
                res->Release();
            }

            RollbackGpuAllocation(allocation);
            throw;
        }

        return res;
    }

    private (MemoryDomain Domain, long Bytes)? ReserveGpuAllocation(
        in D3D12_RESOURCE_DESC desc,
        D3D12_HEAP_TYPE heapType)
    {
        if (_budgets is null)
        {
            return null;
        }

        ulong allocationBytes = GetResourceAllocationBytes(in desc);
        long bytes = checked((long)allocationBytes);
        MemoryDomain domain = heapType == D3D12_HEAP_TYPE_DEFAULT
            ? MemoryDomain.GpuResident
            : MemoryDomain.GpuUpload;
        _gpuAllocations.EnsureCapacity(_gpuAllocations.Count + 1);
        _budgets.RecordAllocation(domain, bytes);
        return (domain, bytes);
    }

    private ulong GetResourceAllocationBytes(in D3D12_RESOURCE_DESC desc)
    {
        D3D12_RESOURCE_DESC resourceDesc = desc;
        return _device->GetResourceAllocationInfo(0, 1, &resourceDesc).SizeInBytes;
    }

    private void RegisterGpuAllocation(ID3D12Resource* resource, (MemoryDomain Domain, long Bytes)? allocation)
    {
        if (allocation is { } reserved)
        {
            _gpuAllocations.Add((nint)resource, reserved);
        }
    }

    private void RollbackGpuAllocation((MemoryDomain Domain, long Bytes)? allocation)
    {
        if (allocation is { } reserved)
        {
            _budgets!.RecordRelease(reserved.Domain, reserved.Bytes);
        }
    }

    private void ReleaseGpuResource(IUnknown* resource)
    {
        if (resource == null)
        {
            return;
        }

        nint pointer = (nint)resource;
        resource->Release();
        if (_gpuAllocations.Remove(pointer, out var allocation))
        {
            _budgets!.RecordRelease(allocation.Domain, allocation.Bytes);
        }
    }
    /// <summary>Creates a GPU buffer.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "D3D12 Map populates the native output pointer.")]
    public RhiBufferHandle CreateBuffer(in RhiBufferDesc desc)
    {
        bool needsSrv = (desc.Usage & RhiBufferUsage.ShaderResource) != 0 && desc.StructureStrideBytes > 0;
        if (needsSrv)
        {
            _bindlessSlots.EnsureAvailable(1);
        }

        ulong alignedSize = (desc.Usage & RhiBufferUsage.Constant) != 0
            ? (desc.SizeBytes + 255UL) & ~255UL
            : System.Math.Max(16UL, desc.SizeBytes);

        D3D12_HEAP_TYPE heapType = desc.HeapType switch
        {
            RhiHeapType.Upload => D3D12_HEAP_TYPE_UPLOAD,
            RhiHeapType.Readback => D3D12_HEAP_TYPE_READBACK,
            _ => D3D12_HEAP_TYPE_DEFAULT
        };

        D3D12_RESOURCE_STATES initialState = heapType switch
        {
            D3D12_HEAP_TYPE_UPLOAD => D3D12_RESOURCE_STATE_GENERIC_READ,
            D3D12_HEAP_TYPE_READBACK => D3D12_RESOURCE_STATE_COPY_DEST,
            _ => D3D12_RESOURCE_STATE_COMMON
        };

        D3D12_RESOURCE_FLAGS flags = (desc.Usage & RhiBufferUsage.UnorderedAccess) != 0
            ? D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS
            : D3D12_RESOURCE_FLAG_NONE;

        ID3D12Resource* res = CreateRawBufferResource(alignedSize, heapType, initialState, flags);
        void* mappedPtr = null;
        BindlessDescriptorIndex bindless = BindlessDescriptorIndex.Invalid;
        try
        {
            ulong gpuVa = res->GetGPUVirtualAddress();
            if (desc.HeapType == RhiHeapType.Upload)
            {
                var emptyRange = new D3D12_RANGE { Begin = 0, End = 0 };
                Marshal.ThrowExceptionForHR(res->Map(0, &emptyRange, &mappedPtr));
            }

            if (needsSrv)
            {
                uint slot = (uint)_bindlessSlots.Allocate();
                var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
                {
                    Format = DXGI_FORMAT_UNKNOWN,
                    ViewDimension = D3D12_SRV_DIMENSION_BUFFER,
                    Shader4ComponentMapping = TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
                    Buffer = new D3D12_BUFFER_SRV
                    {
                        FirstElement = 0,
                        NumElements = (uint)(desc.SizeBytes / desc.StructureStrideBytes),
                        StructureByteStride = desc.StructureStrideBytes
                    }
                };
                _device->CreateShaderResourceView(res, &srvDesc, GetSrvCpuHandle(slot));
                bindless = new BindlessDescriptorIndex(slot);
            }

            uint id = _buffers.Allocate();
            _buffers[id] = new BufferEntry
            {
                Resource = res,
                MappedPtr = mappedPtr,
                GpuVirtualAddress = gpuVa,
                SizeBytes = alignedSize,
                State = initialState,
                HeapType = desc.HeapType,
                Usage = desc.Usage,
                BindlessIndex = bindless,
                Active = true
            };

            return new RhiBufferHandle(id);
        }
        catch
        {
            if (mappedPtr != null)
            {
                res->Unmap(0, null);
            }

            if (bindless.IsValid)
            {
                _bindlessSlots.Release((int)bindless.Index);
            }

            ReleaseGpuResource((IUnknown*)res);
            throw;
        }
    }

    /// <summary>Copies bytes from a completed readback buffer without waiting for the GPU.</summary>
    public bool TryCopyReadbackBuffer(RhiBufferHandle handle, Span<byte> destination, ulong sourceOffsetBytes = 0)
    {
        if (!handle.IsValid || handle.Value >= _buffers.HandleLimit)
        {
            return false;
        }

        ref var entry = ref _buffers[handle.Value];
        if (!entry.Active || entry.HeapType != RhiHeapType.Readback)
        {
            return false;
        }

        ulong byteCount = (ulong)destination.Length;
        if (sourceOffsetBytes > entry.SizeBytes || byteCount > entry.SizeBytes - sourceOffsetBytes)
        {
            return false;
        }

        if (destination.IsEmpty)
        {
            return true;
        }

        var readRange = new D3D12_RANGE
        {
            Begin = checked((nuint)sourceOffsetBytes),
            End = checked((nuint)(sourceOffsetBytes + byteCount))
        };
        void* mapped = null;
        Marshal.ThrowExceptionForHR(entry.Resource->Map(0, &readRange, &mapped));
        try
        {
            new ReadOnlySpan<byte>((byte*)mapped + sourceOffsetBytes, destination.Length).CopyTo(destination);
        }
        finally
        {
            var writtenRange = new D3D12_RANGE { Begin = 0, End = 0 };
            entry.Resource->Unmap(0, &writtenRange);
        }

        return true;
    }

    /// <summary>Destroys a buffer after GPU use retires.</summary>
    public void DestroyBuffer(RhiBufferHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _buffers.HandleLimit)
        {
            return;
        }

        ref var entry = ref _buffers[handle.Value];
        if (!entry.Active)
        {
            return;
        }

        _computeShaderResourceBuffers.Remove(handle.Value);
        entry.Active = false;
        if (entry.AccelerationStructureRefCount > 0)
        {
            entry.DestroyRequested = true;
            return;
        }
        FinalizeBufferDestroy(handle.Value, ref entry);
    }
    /// <summary>Creates a GPU texture.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "D3D12 resource creation populates the native output pointer.")]
    public RhiTextureHandle CreateTexture(in RhiTextureDesc desc)
    {
        ValidateTextureSampleCount(desc.SampleCount);
        if (desc.SampleCount > 1 &&
            (desc.MipLevels != 1 || desc.ArraySize != 1 ||
             (desc.Usage & RhiTextureUsage.UnorderedAccess) != 0 ||
             (desc.Usage & (RhiTextureUsage.RenderTarget | RhiTextureUsage.DepthStencil)) == 0))
        {
            throw new ArgumentException("Multisampled textures require one mip, one slice, and cannot have unordered-access usage.", nameof(desc));
        }
        if (!SupportsSampleCount(desc.Format, desc.SampleCount))
        {
            throw new NotSupportedException($"The D3D12 device does not support {desc.SampleCount} samples for texture format {desc.Format}.");
        }

        DXGI_FORMAT dxgiFormat = ToDxgiFormat(desc.Format);
        bool depthWithSrv = (desc.Format == RhiFormat.D32_Float || desc.Format == RhiFormat.D16_UNorm) &&
                            (desc.Usage & RhiTextureUsage.DepthStencil) != 0 &&
                            (desc.Usage & RhiTextureUsage.ShaderResource) != 0;
        bool needsSrv = (desc.Usage & RhiTextureUsage.ShaderResource) != 0 &&
                        ((desc.Usage & RhiTextureUsage.DepthStencil) == 0 || depthWithSrv);
        bool needsUav = (desc.Usage & RhiTextureUsage.UnorderedAccess) != 0;
        _bindlessSlots.EnsureAvailable((needsSrv ? 1 : 0) + (needsUav ? 1 : 0));
        DXGI_FORMAT resourceFormat = depthWithSrv
            ? (desc.Format == RhiFormat.D16_UNorm ? DXGI_FORMAT_R16_TYPELESS : DXGI_FORMAT_R32_TYPELESS)
            : dxgiFormat;
        D3D12_RESOURCE_FLAGS flags = D3D12_RESOURCE_FLAG_NONE;
        if ((desc.Usage & RhiTextureUsage.RenderTarget) != 0)
        {
            _rtvSlots.EnsureAvailable(1);
            flags |= D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;
        }

        if ((desc.Usage & RhiTextureUsage.DepthStencil) != 0)
        {
            _dsvSlots.EnsureAvailable(1);
            flags |= D3D12_RESOURCE_FLAG_ALLOW_DEPTH_STENCIL;
        }

        if (needsUav)
        {
            flags |= D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS;
        }

        D3D12_RESOURCE_STATES initialState = (desc.Usage & RhiTextureUsage.DepthStencil) != 0
            ? D3D12_RESOURCE_STATE_DEPTH_WRITE
            : (desc.Usage & RhiTextureUsage.RenderTarget) != 0
                ? D3D12_RESOURCE_STATE_RENDER_TARGET
                : D3D12_RESOURCE_STATE_COMMON;

        var heapProps = new D3D12_HEAP_PROPERTIES { Type = D3D12_HEAP_TYPE_DEFAULT };
        var resDesc = new D3D12_RESOURCE_DESC
        {
            Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D,
            Width = desc.Width,
            Height = desc.Height,
            DepthOrArraySize = (ushort)desc.ArraySize,
            MipLevels = (ushort)desc.MipLevels,
            Format = resourceFormat,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = desc.SampleCount, Quality = 0 },
            Layout = D3D12_TEXTURE_LAYOUT_UNKNOWN,
            Flags = flags
        };

        D3D12_CLEAR_VALUE clearVal = default;
        D3D12_CLEAR_VALUE* pClear = null;
        if ((desc.Usage & RhiTextureUsage.DepthStencil) != 0)
        {
            clearVal.Format = dxgiFormat;
            clearVal.DepthStencil = new D3D12_DEPTH_STENCIL_VALUE { Depth = 1.0f, Stencil = 0 };
            pClear = &clearVal;
        }
        else if ((desc.Usage & RhiTextureUsage.RenderTarget) != 0)
        {
            clearVal.Format = dxgiFormat;
            clearVal.Color[0] = 0f;
            clearVal.Color[1] = 0f;
            clearVal.Color[2] = 0f;
            clearVal.Color[3] = 1f;
            pClear = &clearVal;
        }

        Guid resGuid = typeof(ID3D12Resource).GUID;
        ID3D12Resource* res = null;
        (MemoryDomain Domain, long Bytes)? allocation = ReserveGpuAllocation(in resDesc, D3D12_HEAP_TYPE_DEFAULT);
        try
        {
            Marshal.ThrowExceptionForHR(_device->CreateCommittedResource(&heapProps, D3D12_HEAP_FLAG_NONE, &resDesc, initialState, pClear, &resGuid, (void**)&res));
            RegisterGpuAllocation(res, allocation);
        }
        catch
        {
            if (res != null)
            {
                res->Release();
            }

            RollbackGpuAllocation(allocation);
            throw;
        }

        int rtvIdx = -1;
        int dsvIdx = -1;
        BindlessDescriptorIndex bindless = BindlessDescriptorIndex.Invalid;
        BindlessDescriptorIndex bindlessUav = BindlessDescriptorIndex.Invalid;
        try
        {
            if ((desc.Usage & RhiTextureUsage.RenderTarget) != 0)
            {
                rtvIdx = _rtvSlots.Allocate();
                _device->CreateRenderTargetView(res, null, GetRtvCpuHandle(rtvIdx));
            }

            if ((desc.Usage & RhiTextureUsage.DepthStencil) != 0)
            {
                dsvIdx = _dsvSlots.Allocate();
                var dsvDesc = new D3D12_DEPTH_STENCIL_VIEW_DESC
                {
                    Format = dxgiFormat,
                    ViewDimension = desc.SampleCount > 1
                        ? D3D12_DSV_DIMENSION.D3D12_DSV_DIMENSION_TEXTURE2DMS
                        : D3D12_DSV_DIMENSION.D3D12_DSV_DIMENSION_TEXTURE2D
                };
                _device->CreateDepthStencilView(res, &dsvDesc, GetDsvCpuHandle(dsvIdx));
            }

            if (needsSrv)
            {
                uint slot = (uint)_bindlessSlots.Allocate();
                var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
                {
                    Format = depthWithSrv
                        ? (desc.Format == RhiFormat.D16_UNorm ? DXGI_FORMAT_R16_UNORM : DXGI_FORMAT_R32_FLOAT)
                        : dxgiFormat,
                    ViewDimension = desc.SampleCount > 1
                        ? D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2DMS
                        : D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D,
                    Shader4ComponentMapping = TerraFX.Interop.DirectX.D3D12.D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
                    Texture2D = new D3D12_TEX2D_SRV { MipLevels = desc.MipLevels }
                };
                _device->CreateShaderResourceView(res, &srvDesc, GetSrvCpuHandle(slot));
                bindless = new BindlessDescriptorIndex(slot);
            }

            if (needsUav)
            {
                uint slot = (uint)_bindlessSlots.Allocate();
                var uavDesc = new D3D12_UNORDERED_ACCESS_VIEW_DESC
                {
                    Format = dxgiFormat,
                    ViewDimension = D3D12_UAV_DIMENSION.D3D12_UAV_DIMENSION_TEXTURE2D
                };
                _device->CreateUnorderedAccessView(res, null, &uavDesc, GetSrvCpuHandle(slot));
                bindlessUav = new BindlessDescriptorIndex(slot);
            }

            uint id = _textures.Allocate();
            _textures[id] = new TextureEntry
            {
                Resource = res,
                Width = desc.Width,
                Height = desc.Height,
                MipLevels = desc.MipLevels,
                SampleCount = desc.SampleCount,
                Format = desc.Format,
                Usage = desc.Usage,
                RtvIndex = rtvIdx,
                DsvIndex = dsvIdx,
                BindlessIndex = bindless,
                BindlessUavIndex = bindlessUav,
                CurrentState = initialState,
                Active = true
            };

            return new RhiTextureHandle(id);
        }
        catch
        {
            if (bindless.IsValid)
            {
                _bindlessSlots.Release((int)bindless.Index);
            }

            if (bindlessUav.IsValid)
            {
                _bindlessSlots.Release((int)bindlessUav.Index);
            }

            if (rtvIdx >= 0)
            {
                _rtvSlots.Release(rtvIdx);
            }

            if (dsvIdx >= 0)
            {
                _dsvSlots.Release(dsvIdx);
            }

            ReleaseGpuResource((IUnknown*)res);
            throw;
        }
    }
    /// <summary>Destroys a texture after GPU use retires.</summary>
    public void DestroyTexture(RhiTextureHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _textures.HandleLimit)
        {
            return;
        }

        ref var entry = ref _textures[handle.Value];
        if (!entry.Active)
        {
            return;
        }

        if (entry.Resource != null)
        {
            EnqueueDeferredRelease(
                (IUnknown*)entry.Resource,
                bindlessSlotToFree: entry.BindlessIndex.Index,
                bindlessUavSlotToFree: entry.BindlessUavIndex.Index,
                textureSlotToFree: handle.Value);
            entry.Resource = null;
        }
        // RTV and DSV descriptors are copied during recording, unlike shader-visible descriptors.
        if (entry.RtvIndex >= 0)
        {
            _rtvSlots.Release(entry.RtvIndex);
        }
        if (entry.DsvIndex >= 0)
        {
            _dsvSlots.Release(entry.DsvIndex);
        }
        entry.Active = false;
    }
    /// <summary>Uploads pixels to mip level zero of a texture.</summary>
    public void UploadTexture2D(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height)
        => UploadTextureMip(handle, rgbaPixels, width, height, 0);
    /// <summary>Uploads a sub-region of a texture.</summary>
    public void UploadTextureRegion2D(
        RhiTextureHandle handle,
        ReadOnlySpan<byte> rgbaPixels,
        uint x,
        uint y,
        uint width,
        uint height,
        uint sourceRowStrideBytes = 0)
    {
        if (width == 0 || height == 0)
        {
            return;
        }

        if (!handle.IsValid || handle.Value >= _textures.HandleLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(handle), "Invalid texture handle.");
        }

        ref var entry = ref _textures[handle.Value];
        if (!entry.Active || entry.Resource == null)
        {
            throw new ArgumentException("Texture handle is not active.", nameof(handle));
        }

        if ((ulong)x + width > entry.Width)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Upload region exceeds texture width.");
        }

        if ((ulong)y + height > entry.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Upload region exceeds texture height.");
        }

        uint bytesPerPixel = GetBytesPerPixel(entry.Format);
        uint dstRowBytes = width * bytesPerPixel;
        uint srcStride = sourceRowStrideBytes == 0 ? dstRowBytes : sourceRowStrideBytes;
        if (srcStride < dstRowBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceRowStrideBytes), "Source row stride must be at least width * bytesPerPixel.");
        }

        ulong requiredSourceBytes = ((ulong)(height - 1) * srcStride) + dstRowBytes;
        if ((ulong)rgbaPixels.Length < requiredSourceBytes)
        {
            throw new ArgumentException("Source pixel span is smaller than required for the specified region and stride.", nameof(rgbaPixels));
        }

        _currentFrameUploadBytes += (ulong)dstRowBytes * height;
        uint rowPitch = (dstRowBytes + 255u) & ~255u;
        ulong uploadSize = (ulong)rowPitch * height;

        ID3D12Resource* staging = CreateRawBufferResource(uploadSize, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_RESOURCE_FLAG_NONE);
        void* mapped = null;
        bool mappedSuccessfully = false;
        try
        {
            var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
            Marshal.ThrowExceptionForHR(staging->Map(0, &readRange, &mapped));
            mappedSuccessfully = true;
            fixed (byte* src = rgbaPixels)
            {
                for (uint row = 0; row < height; row++)
                {
                    Buffer.MemoryCopy(
                        src + ((nuint)row * srcStride),
                        (byte*)mapped + ((nuint)row * rowPitch),
                        rowPitch,
                        dstRowBytes);
                }
            }
            staging->Unmap(0, null);
            mappedSuccessfully = false;

            ID3D12Resource* texRes = entry.Resource;
            DXGI_FORMAT texFmt = ToDxgiFormat(entry.Format);
            D3D12_RESOURCE_STATES stateBefore = entry.CurrentState;
            const D3D12_RESOURCE_STATES srvState = D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;

            ExecuteImmediateUpload(cmd =>
            {
                if (stateBefore != D3D12_RESOURCE_STATE_COPY_DEST)
                {
                    var toCopy = new D3D12_RESOURCE_BARRIER
                    {
                        Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                        Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                        {
                            pResource = texRes,
                            Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                            StateBefore = stateBefore,
                            StateAfter = D3D12_RESOURCE_STATE_COPY_DEST
                        }
                    };
                    cmd->ResourceBarrier(1, &toCopy);
                }

                var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = texRes,
                    Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                    SubresourceIndex = 0
                };
                var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = staging,
                    Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                    PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                    {
                        Offset = 0,
                        Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                        {
                            Format = texFmt,
                            Width = width,
                            Height = height,
                            Depth = 1,
                            RowPitch = rowPitch
                        }
                    }
                };
                cmd->CopyTextureRegion(&dstLoc, x, y, 0, &srcLoc, null);

                var toSrv = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = texRes,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = D3D12_RESOURCE_STATE_COPY_DEST,
                        StateAfter = srvState
                    }
                };
                cmd->ResourceBarrier(1, &toSrv);
            });

            entry.CurrentState = srvState;
        }
        finally
        {
            if (mappedSuccessfully)
            {
                staging->Unmap(0, null);
            }

            ReleaseGpuResource((IUnknown*)staging);
        }
    }
    /// <summary>Uploads pixels to a texture mip level.</summary>
    public void UploadTextureMip(RhiTextureHandle handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel)
    {
        _currentFrameUploadBytes += (ulong)rgbaPixels.Length;
        ref var entry = ref _textures[handle.Value];
        uint bytesPerPixel = GetBytesPerPixel(entry.Format);
        uint srcRowBytes = width * bytesPerPixel;
        uint rowPitch = (srcRowBytes + 255u) & ~255u;
        ulong uploadSize = (ulong)rowPitch * height;

        ID3D12Resource* staging = CreateRawBufferResource(uploadSize, D3D12_HEAP_TYPE_UPLOAD, D3D12_RESOURCE_STATE_GENERIC_READ, D3D12_RESOURCE_FLAG_NONE);
        void* mapped = null;
        bool mappedSuccessfully = false;
        try
        {
            var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
            Marshal.ThrowExceptionForHR(staging->Map(0, &readRange, &mapped));
            mappedSuccessfully = true;
            fixed (byte* src = rgbaPixels)
            {
                for (uint y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy(src + y * srcRowBytes, (byte*)mapped + y * rowPitch, rowPitch, srcRowBytes);
                }
            }
            staging->Unmap(0, null);
            mappedSuccessfully = false;

            ID3D12Resource* texRes = entry.Resource;
            DXGI_FORMAT texFmt = ToDxgiFormat(entry.Format);
            D3D12_RESOURCE_STATES stateBefore = entry.CurrentState;
            const D3D12_RESOURCE_STATES srvState = D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
            ExecuteImmediateUpload(cmd =>
            {
                var toCopy = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = texRes,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = stateBefore,
                        StateAfter = D3D12_RESOURCE_STATE_COPY_DEST
                    }
                };
                cmd->ResourceBarrier(1, &toCopy);

                var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = texRes,
                    Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                    SubresourceIndex = mipLevel
                };
                var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = staging,
                    Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                    PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                    {
                        Offset = 0,
                        Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                        {
                            Format = texFmt,
                            Width = width,
                            Height = height,
                            Depth = 1,
                            RowPitch = rowPitch
                        }
                    }
                };
                cmd->CopyTextureRegion(&dstLoc, 0, 0, 0, &srcLoc, null);

                var toSrv = toCopy;
                toSrv.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
                toSrv.Transition.StateAfter = srvState;
                cmd->ResourceBarrier(1, &toSrv);
            });

            entry.CurrentState = srvState;
        }
        finally
        {
            if (mappedSuccessfully)
            {
                staging->Unmap(0, null);
            }

            ReleaseGpuResource((IUnknown*)staging);
        }
    }

    /// <summary>Uploads compressed BC blocks to a texture mip level.</summary>
    public void UploadCompressedTextureMip(
        RhiTextureHandle handle,
        ReadOnlySpan<byte> blocks,
        uint width,
        uint height,
        uint mipLevel)
    {
        if (!handle.IsValid || handle.Value >= _textures.HandleLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(handle), "Invalid texture handle.");
        }

        ref var entry = ref _textures[handle.Value];
        if (!entry.Active || entry.Resource == null ||
            entry.Format is not (RhiFormat.BC4_UNorm or RhiFormat.BC5_UNorm or RhiFormat.BC7_UNorm or RhiFormat.BC7_UNorm_Srgb))
        {
            throw new ArgumentException("Compressed upload requires an active BC4, BC5, or BC7 texture.", nameof(handle));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(mipLevel, entry.MipLevels);
        uint expectedWidth = Math.Max(1, entry.Width >> (int)mipLevel);
        uint expectedHeight = Math.Max(1, entry.Height >> (int)mipLevel);
        uint blockBytes = entry.Format == RhiFormat.BC4_UNorm ? 8u : 16u;
        uint blockColumns = (width + 3) / 4;
        uint blockRows = (height + 3) / 4;
        uint sourceRowBytes = blockColumns * blockBytes;
        ulong expectedBytes = (ulong)sourceRowBytes * blockRows;
        if (width != expectedWidth || height != expectedHeight || (ulong)blocks.Length != expectedBytes)
        {
            throw new ArgumentException("Compressed mip dimensions and block byte count must match the texture mip.", nameof(blocks));
        }

        _currentFrameUploadBytes += (ulong)blocks.Length;
        uint rowPitch = (sourceRowBytes + 255u) & ~255u;
        ulong uploadSize = (ulong)rowPitch * blockRows;
        ID3D12Resource* staging = CreateRawBufferResource(
            uploadSize,
            D3D12_HEAP_TYPE_UPLOAD,
            D3D12_RESOURCE_STATE_GENERIC_READ,
            D3D12_RESOURCE_FLAG_NONE);
        try
        {
            void* mapped = null;
            var readRange = new D3D12_RANGE { Begin = 0, End = 0 };
            Marshal.ThrowExceptionForHR(staging->Map(0, &readRange, &mapped));
            fixed (byte* source = blocks)
            {
                for (uint row = 0; row < blockRows; row++)
                {
                    Buffer.MemoryCopy(
                        source + row * sourceRowBytes,
                        (byte*)mapped + row * rowPitch,
                        rowPitch,
                        sourceRowBytes);
                }
            }

            staging->Unmap(0, null);
            ID3D12Resource* texture = entry.Resource;
            DXGI_FORMAT format = ToDxgiFormat(entry.Format);
            D3D12_RESOURCE_STATES before = entry.CurrentState;
            const D3D12_RESOURCE_STATES shaderResourceState =
                D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
            ExecuteImmediateUpload(commandList =>
            {
                var toCopy = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = texture,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = before,
                        StateAfter = D3D12_RESOURCE_STATE_COPY_DEST
                    }
                };
                commandList->ResourceBarrier(1, &toCopy);
                var destination = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = texture,
                    Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                    SubresourceIndex = mipLevel
                };
                var source = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = staging,
                    Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                    PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                    {
                        Offset = 0,
                        Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                        {
                            Format = format,
                            Width = width,
                            Height = height,
                            Depth = 1,
                            RowPitch = rowPitch
                        }
                    }
                };
                commandList->CopyTextureRegion(&destination, 0, 0, 0, &source, null);
                var toShaderResource = toCopy;
                toShaderResource.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_DEST;
                toShaderResource.Transition.StateAfter = shaderResourceState;
                commandList->ResourceBarrier(1, &toShaderResource);
            });
            entry.CurrentState = shaderResourceState;
        }
        finally
        {
            ReleaseGpuResource((IUnknown*)staging);
        }
    }
}
