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
        uint accelSlotToFree = uint.MaxValue,
        uint bufferSlotToFree = 0,
        uint textureSlotToFree = 0)
    {
        if (comPtr == null &&
            pipelineSlotToFree == 0 &&
            bindlessSlotToFree == uint.MaxValue &&
            bindlessUavSlotToFree == uint.MaxValue &&
            accelSlotToFree == uint.MaxValue &&
            bufferSlotToFree == 0 &&
            textureSlotToFree == 0)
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
            AccelSlotToFree = accelSlotToFree,
            BufferSlotToFree = bufferSlotToFree,
            TextureSlotToFree = textureSlotToFree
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
                    ReleaseGpuResource((IUnknown*)entry.ComObjectPtr);
                }
                if (entry.PipelineSlotToFree != 0 && _freePipelineSlotCount < MaxPipelines)
                {
                    _freePipelineSlots[_freePipelineSlotCount++] = entry.PipelineSlotToFree;
                }
                if (entry.BindlessSlotToFree != uint.MaxValue)
                {
                    _bindlessSlots.Release((int)entry.BindlessSlotToFree);
                }
                if (entry.BindlessUavSlotToFree != uint.MaxValue)
                {
                    _bindlessSlots.Release((int)entry.BindlessUavSlotToFree);
                }
                if (entry.AccelSlotToFree != uint.MaxValue)
                {
                    _accelStructures.Release(entry.AccelSlotToFree);
                }
                if (entry.BufferSlotToFree != 0)
                {
                    _buffers.Release(entry.BufferSlotToFree);
                }
                if (entry.TextureSlotToFree != 0)
                {
                    _textures.Release(entry.TextureSlotToFree);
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
}
