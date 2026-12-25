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
    internal ID3D12Resource* GetBufferResource(RhiBufferHandle h) => _buffers[h.Value].Resource;
    internal ref readonly BufferEntry GetBufferInfo(RhiBufferHandle h) => ref _buffers[h.Value];
    internal bool IsBufferActive(RhiBufferHandle h) => h.IsValid && h.Value < _buffers.HandleLimit && _buffers[h.Value].Active;
    internal ulong GetBufferGpuAddress(RhiBufferHandle h) => _buffers[h.Value].GpuVirtualAddress;
    internal void SetBufferState(RhiBufferHandle h, D3D12_RESOURCE_STATES state) => _buffers[h.Value].State = state;
    private void RetainBufferForAccelerationStructure(RhiBufferHandle handle)
    {
        ref var entry = ref _buffers[handle.Value];
        entry.AccelerationStructureRefCount = checked(entry.AccelerationStructureRefCount + 1);
    }
    private void ReleaseBufferFromAccelerationStructure(RhiBufferHandle handle)
    {
        if (!handle.IsValid || handle.Value >= _buffers.HandleLimit)
        {
            return;
        }
        ref var entry = ref _buffers[handle.Value];
        if (entry.AccelerationStructureRefCount == 0)
        {
            return;
        }
        entry.AccelerationStructureRefCount--;
        if (entry.AccelerationStructureRefCount == 0 && entry.DestroyRequested)
        {
            FinalizeBufferDestroy(handle.Value, ref entry);
        }
    }
    private void FinalizeBufferDestroy(uint handle, ref BufferEntry entry)
    {
        if (entry.Resource != null)
        {
            if (entry.MappedPtr != null)
            {
                entry.Resource->Unmap(0, null);
                entry.MappedPtr = null;
            }
            EnqueueDeferredRelease(
                (IUnknown*)entry.Resource,
                bindlessSlotToFree: entry.BindlessIndex.Index,
                bufferSlotToFree: handle);
            entry.Resource = null;
        }
        entry.GpuVirtualAddress = 0;
        entry.Active = false;
        entry.DestroyRequested = false;
    }
    internal ID3D12Resource* GetTextureResource(RhiTextureHandle h) => _textures[h.Value].Resource;
    internal void SetTextureState(RhiTextureHandle handle, RhiResourceState state) =>
        _textures[handle.Value].CurrentState = ToD3D12State(state);
    internal ref readonly TextureEntry GetTextureInfo(RhiTextureHandle h) => ref _textures[h.Value];
    internal bool IsTextureActive(RhiTextureHandle h) => h.IsValid && h.Value < _textures.HandleLimit && _textures[h.Value].Active;
    internal RhiFormat GetTextureFormat(RhiTextureHandle h) => _textures[h.Value].Format;
    internal D3D12_CPU_DESCRIPTOR_HANDLE GetRtvHandle(RhiTextureHandle h) => GetRtvCpuHandle(_textures[h.Value].RtvIndex);
    internal D3D12_CPU_DESCRIPTOR_HANDLE GetDsvHandle(RhiTextureHandle h) => GetDsvCpuHandle(_textures[h.Value].DsvIndex);
    internal ref readonly PipelineEntry GetPipeline(RhiPipelineHandle h) => ref _pipelines[h.Value];
    internal D3D12_GPU_DESCRIPTOR_HANDLE GetShaderVisibleGpuHandle(BindlessDescriptorIndex index)
    {
        if (!index.IsValid || index.Index >= MaxBindlessDescriptors)
        {
            throw new InvalidOperationException("The shader resource has no allocated D3D12 descriptor.");
        }
        var start = ShaderVisibleSrvHeap->GetGPUDescriptorHandleForHeapStart();
        return new D3D12_GPU_DESCRIPTOR_HANDLE { ptr = start.ptr + (nuint)index.Index * _srvDescriptorSize };
    }
    private D3D12_CPU_DESCRIPTOR_HANDLE GetSrvCpuHandle(uint index)
    {
        var start = ShaderVisibleSrvHeap->GetCPUDescriptorHandleForHeapStart();
        return new D3D12_CPU_DESCRIPTOR_HANDLE { ptr = start.ptr + (nuint)index * _srvDescriptorSize };
    }
    private D3D12_CPU_DESCRIPTOR_HANDLE GetRtvCpuHandle(int index)
    {
        var start = _rtvHeap->GetCPUDescriptorHandleForHeapStart();
        return new D3D12_CPU_DESCRIPTOR_HANDLE { ptr = start.ptr + (nuint)index * _rtvDescriptorSize };
    }
    private D3D12_CPU_DESCRIPTOR_HANDLE GetDsvCpuHandle(int index)
    {
        var start = _dsvHeap->GetCPUDescriptorHandleForHeapStart();
        return new D3D12_CPU_DESCRIPTOR_HANDLE { ptr = start.ptr + (nuint)index * _dsvDescriptorSize };
    }
}
