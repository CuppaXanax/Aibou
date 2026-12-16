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
    private void EnqueueDeferredRelease(
        IUnknown* comPtr,
        uint pipelineSlotToFree = 0,
        uint bindlessSlotToFree = uint.MaxValue,
        uint bindlessUavSlotToFree = uint.MaxValue,
        uint accelSlotToFree = uint.MaxValue)
    {
        if (comPtr == null &&
            pipelineSlotToFree == 0 &&
            bindlessSlotToFree == uint.MaxValue &&
            bindlessUavSlotToFree == uint.MaxValue &&
            accelSlotToFree == uint.MaxValue)
        {
            return;
        }
        if (_deferredReleaseCount >= MaxDeferredReleases)
        {
            WaitIdle();
            FlushDeferredReleases(ulong.MaxValue);
        }
        _deferredReleases[_deferredReleaseCount++] = new DeferredReleaseEntry
        {
            ComObjectPtr = (nint)comPtr,
            RetireFenceValue = _fenceValue + 1,
            PipelineSlotToFree = pipelineSlotToFree,
            BindlessSlotToFree = bindlessSlotToFree,
            BindlessUavSlotToFree = bindlessUavSlotToFree,
            AccelSlotToFree = accelSlotToFree
        };
    }
    private void FlushDeferredReleases(ulong completedFenceValue)
    {
        int write = 0;
        for (int i = 0; i < _deferredReleaseCount; i++)
        {
            ref var entry = ref _deferredReleases[i];
            if (entry.RetireFenceValue <= completedFenceValue)
            {
                if (entry.ComObjectPtr != 0)
                {
                    ((IUnknown*)entry.ComObjectPtr)->Release();
                }
                if (entry.PipelineSlotToFree != 0 && _freePipelineSlotCount < MaxPipelines)
                {
                    _freePipelineSlots[_freePipelineSlotCount++] = entry.PipelineSlotToFree;
                }
                if (entry.BindlessSlotToFree != uint.MaxValue)
                {
                    FreeBindlessSlot(entry.BindlessSlotToFree);
                }
                if (entry.BindlessUavSlotToFree != uint.MaxValue)
                {
                    FreeBindlessSlot(entry.BindlessUavSlotToFree);
                }
                if (entry.AccelSlotToFree != uint.MaxValue && _freeAccelSlotCount < MaxAccelStructures)
                {
                    _freeAccelSlots[_freeAccelSlotCount++] = entry.AccelSlotToFree;
                }
            }
            else
            {
                _deferredReleases[write++] = entry;
            }
        }
        _deferredReleaseCount = write;
    }
    private uint AllocatePipelineSlot()
    {
        if (_freePipelineSlotCount > 0)
        {
            return _freePipelineSlots[--_freePipelineSlotCount];
        }

        if (_nextPipelineHandle < MaxPipelines)
        {
            return _nextPipelineHandle++;
        }

        FlushDeferredReleases(_fence->GetCompletedValue());
        if (_freePipelineSlotCount > 0)
        {
            return _freePipelineSlots[--_freePipelineSlotCount];
        }

        if (_deferredReleaseCount > 0)
        {
            WaitIdle();
            FlushDeferredReleases(ulong.MaxValue);
            if (_freePipelineSlotCount > 0)
            {
                return _freePipelineSlots[--_freePipelineSlotCount];
            }
        }

        throw new InvalidOperationException("D3D12 pipeline table exhausted.");
    }
    private uint AllocateBindlessSlot()
    {
        if (_freeBindlessSlotCount > 0)
        {
            return _freeBindlessSlots[--_freeBindlessSlotCount];
        }
        if (_nextBindlessIndex >= MaxBindlessDescriptors)
        {
            throw new InvalidOperationException("D3D12 bindless descriptor heap exhausted.");
        }
        return _nextBindlessIndex++;
    }
    private void FreeBindlessSlot(uint slot)
    {
        if (slot < MaxBindlessDescriptors && _freeBindlessSlotCount < (int)MaxBindlessDescriptors)
        {
            _freeBindlessSlots[_freeBindlessSlotCount++] = slot;
        }
    }
    private uint AllocateAccelSlot()
    {
        if (_freeAccelSlotCount > 0)
        {
            return _freeAccelSlots[--_freeAccelSlotCount];
        }
        if (_nextAccelHandle >= MaxAccelStructures)
        {
            throw new InvalidOperationException("D3D12 acceleration structure table exhausted.");
        }
        return _nextAccelHandle++;
    }
}
