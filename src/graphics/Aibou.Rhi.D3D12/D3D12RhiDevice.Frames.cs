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
    /// <summary>Begins a frame and retires completed GPU work.</summary>
    public void BeginFrame()
    {
        if (_frameActive)
        {
            // Ensure the previous frame slot's fence is signaled before advancing so we never reset an in-flight command allocator.
            EndFrame();
        }
        _frameActive = true;

        LastFrameUploadBytes = _currentFrameUploadBytes;
        _currentFrameUploadBytes = 0;
        _currentFrameIndex++;
        _frameSlot = (int)(_currentFrameIndex % (ulong)FrameLatency);

        ulong waitVal = _frameFenceValues[_frameSlot];
        if (waitVal != 0 && _fence->GetCompletedValue() < waitVal)
        {
            long waitStart = Stopwatch.GetTimestamp();
            Marshal.ThrowExceptionForHR(_fence->SetEventOnCompletion(waitVal, _fenceEvent));
            _ = Windows.WaitForSingleObject(_fenceEvent, Windows.INFINITE);
            LastFrameFenceWaitMs = (Stopwatch.GetTimestamp() - waitStart) * 1000.0 / Stopwatch.Frequency;
        }
        else
        {
            LastFrameFenceWaitMs = 0.0;
        }

        _shaderConstantUploadOffsets[_frameSlot] = 0;

        // Retire any COM resources whose GPU work has completed
        FlushDeferredReleases(_fence->GetCompletedValue());

        // Read back completed GPU timestamp for this slot if available.
        if (_timestampQueryHeap != null && _timestampReadbackBuffer != null && _currentFrameIndex > (ulong)FrameLatency)
        {
            void* mapped = null;
            int baseIndex = _frameSlot * TimestampSlotsPerFrame;
            int count = _scopeCounts[_frameSlot];
            var range = new D3D12_RANGE
            {
                Begin = (nuint)baseIndex * (nuint)sizeof(ulong),
                End = ((nuint)baseIndex + 2u + (nuint)count * 2u) * (nuint)sizeof(ulong)
            };
            if (_timestampReadbackBuffer->Map(0, &range, &mapped) >= 0)
            {
                ulong* ts = (ulong*)mapped + baseIndex;
                _lastGpuPassCount = 0;
                if (ts[1] > ts[0] && _gpuTimestampFrequency > 0)
                {
                    LastGpuFrameTimeMs = (ts[1] - ts[0]) * 1000.0 / _gpuTimestampFrequency;
                    for (int i = 0; i < count; i++)
                    {
                        ulong start = ts[2 + i * 2];
                        ulong end = ts[3 + i * 2];
                        if (end < start || start < ts[0])
                        {
                            continue;
                        }

                        string? scopeName = _scopeNames[_frameSlot * MaxProfileScopes + i];
                        if (scopeName is null)
                        {
                            continue;
                        }
                        _lastGpuPassTimings[_lastGpuPassCount++] = new GpuPassTiming(
                            scopeName,
                            (start - ts[0]) * 1000.0 / _gpuTimestampFrequency,
                            (end - start) * 1000.0 / _gpuTimestampFrequency);
                    }
                }
                var empty = new D3D12_RANGE { Begin = 0, End = 0 };
                _timestampReadbackBuffer->Unmap(0, &empty);
            }
            _scopeCounts[_frameSlot] = 0;
            _scopeDepth = 0;
            _ignoredScopeDepth = 0;
        }

        Marshal.ThrowExceptionForHR(_graphicsAllocators[_frameSlot]->Reset());
        Marshal.ThrowExceptionForHR(_computeAllocators[_frameSlot]->Reset());
        Marshal.ThrowExceptionForHR(_copyAllocators[_frameSlot]->Reset());
        foreach (ReusableCommandList extra in _extraGraphicsLists)
        {
            Marshal.ThrowExceptionForHR(extra.Allocators[_frameSlot]->Reset());
        }
        foreach (ReusableCommandList extra in _extraComputeLists)
        {
            Marshal.ThrowExceptionForHR(extra.Allocators[_frameSlot]->Reset());
        }
        _graphicsListIndex = 0;
        _computeListIndex = 0;
        _graphicsSubmitted = false;
        _frameStartTimestampRecorded = false;
        AsyncComputeSubmissionsLastFrame = 0;
    }
    /// <summary>Acquires a command list for the specified queue.</summary>
    public IRhiCommandList AcquireCommandList(RhiQueueType queueType = RhiQueueType.Graphics)
    {
        switch (queueType)
        {
            case RhiQueueType.Compute:
                return AcquireQueuedCommandList(RhiQueueType.Compute);
            case RhiQueueType.Transfer:
                _copyCmdList.Reset(_copyAllocators[_frameSlot]);
                return _copyCmdList;
            default:
                D3D12CommandList graphics = AcquireQueuedCommandList(RhiQueueType.Graphics);
                if (_timestampQueryHeap != null && !_frameStartTimestampRecorded)
                {
                    graphics.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP, (uint)(_frameSlot * TimestampSlotsPerFrame));
                    _frameStartTimestampRecorded = true;
                }
                return graphics;
        }
    }

    private D3D12CommandList AcquireQueuedCommandList(RhiQueueType queueType)
    {
        if (queueType == RhiQueueType.Graphics)
        {
            int index = _graphicsListIndex++;
            if (index == 0)
            {
                _graphicsCmdList.Reset(_graphicsAllocators[_frameSlot]);
                return _graphicsCmdList;
            }
            ReusableCommandList extra = GetReusableCommandList(_extraGraphicsLists, index - 1, queueType);
            extra.List.Reset(extra.Allocators[_frameSlot]);
            return extra.List;
        }

        int computeIndex = _computeListIndex++;
        if (computeIndex == 0)
        {
            _computeCmdList.Reset(_computeAllocators[_frameSlot]);
            return _computeCmdList;
        }
        ReusableCommandList computeExtra = GetReusableCommandList(_extraComputeLists, computeIndex - 1, queueType);
        computeExtra.List.Reset(computeExtra.Allocators[_frameSlot]);
        return computeExtra.List;
    }

    private ReusableCommandList GetReusableCommandList(List<ReusableCommandList> pool, int index, RhiQueueType queueType)
    {
        if (index < pool.Count)
        {
            return pool[index];
        }

        var entry = new ReusableCommandList();
        Guid allocatorGuid = typeof(ID3D12CommandAllocator).GUID;
        D3D12_COMMAND_LIST_TYPE nativeType = queueType == RhiQueueType.Compute
            ? D3D12_COMMAND_LIST_TYPE_COMPUTE
            : D3D12_COMMAND_LIST_TYPE_DIRECT;
        for (int slot = 0; slot < FrameLatency; slot++)
        {
            ID3D12CommandAllocator* allocator = null;
            Marshal.ThrowExceptionForHR(_device->CreateCommandAllocator(nativeType, &allocatorGuid, (void**)&allocator));
            entry.Allocators[slot] = allocator;
        }

        Guid listGuid = typeof(ID3D12GraphicsCommandList).GUID;
        ID3D12GraphicsCommandList* native = null;
        Marshal.ThrowExceptionForHR(_device->CreateCommandList(
            0, nativeType, entry.Allocators[0], null, &listGuid, (void**)&native));
        Marshal.ThrowExceptionForHR(native->Close());
        entry.List = new D3D12CommandList(this, queueType, native);
        pool.Add(entry);
        return entry;
    }
    internal void BeginProfileScope(D3D12CommandList commandList, string name)
    {
        if (commandList.QueueType != RhiQueueType.Graphics || _timestampQueryHeap == null)
        {
            return;
        }

        if (_ignoredScopeDepth > 0 || _scopeDepth >= MaxProfileScopes || _scopeCounts[_frameSlot] >= MaxProfileScopes)
        {
            _ignoredScopeDepth++;
            return;
        }

        int scope = _scopeCounts[_frameSlot]++;
        _scopeStack[_scopeDepth++] = scope;
        _scopeNames[_frameSlot * MaxProfileScopes + scope] = name;
        commandList.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP,
            (uint)(_frameSlot * TimestampSlotsPerFrame + 2 + scope * 2));
    }
    internal void EndProfileScope(D3D12CommandList commandList)
    {
        if (commandList.QueueType != RhiQueueType.Graphics || _timestampQueryHeap == null || _scopeDepth == 0)
        {
            if (_ignoredScopeDepth > 0)
            {
                _ignoredScopeDepth--;
            }

            return;
        }

        if (_ignoredScopeDepth > 0)
        {
            _ignoredScopeDepth--;
            return;
        }
        --_scopeDepth;
        int scope = _scopeStack[_scopeDepth];
        commandList.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP,
            (uint)(_frameSlot * TimestampSlotsPerFrame + 3 + scope * 2));
    }
    /// <summary>Submits a recorded command list to its queue.</summary>
    public void Submit(IRhiCommandList commandList)
    {
        var d3dList = (D3D12CommandList)commandList;
        if (d3dList.QueueType == RhiQueueType.Graphics && _timestampQueryHeap != null && _timestampReadbackBuffer != null)
        {
            uint endIdx = (uint)(_frameSlot * TimestampSlotsPerFrame + 1);
            d3dList.Native->EndQuery(_timestampQueryHeap, D3D12_QUERY_TYPE_TIMESTAMP, endIdx);
            d3dList.Native->ResolveQueryData(
                _timestampQueryHeap,
                D3D12_QUERY_TYPE_TIMESTAMP,
                (uint)(_frameSlot * TimestampSlotsPerFrame),
                (uint)(2 + _scopeCounts[_frameSlot] * 2),
                _timestampReadbackBuffer,
                (ulong)(_frameSlot * TimestampSlotsPerFrame * sizeof(ulong)));
        }

        d3dList.Close();
        SynchronizeBeforeQueueSubmit(d3dList.QueueType);
        ID3D12CommandList* raw = (ID3D12CommandList*)d3dList.Native;
        ID3D12CommandQueue* queue = d3dList.QueueType switch
        {
            RhiQueueType.Compute => _computeQueue,
            RhiQueueType.Transfer => _copyQueue,
            _ => _graphicsQueue
        };
        queue->ExecuteCommandLists(1, &raw);
        _computeSubmitted |= d3dList.QueueType == RhiQueueType.Compute;
        if (d3dList.QueueType == RhiQueueType.Compute)
        {
            AsyncComputeSubmissionsLastFrame++;
        }
        _copySubmitted |= d3dList.QueueType == RhiQueueType.Transfer;
        _graphicsSubmitted |= d3dList.QueueType == RhiQueueType.Graphics;
    }

    private void SynchronizeBeforeQueueSubmit(RhiQueueType queueType)
    {
        if (queueType == RhiQueueType.Compute && _graphicsSubmitted)
        {
            ulong value = ++_fenceValue;
            Marshal.ThrowExceptionForHR(_graphicsQueue->Signal(_fence, value));
            Marshal.ThrowExceptionForHR(_computeQueue->Wait(_fence, value));
            _graphicsSubmitted = false;
        }
    }

    /// <inheritdoc />
    void IRhiDevice.SynchronizeQueues(RhiQueueType producer, RhiQueueType consumer)
    {
        if (producer == consumer)
        {
            return;
        }

        if (producer == RhiQueueType.Compute && consumer == RhiQueueType.Graphics)
        {
            ulong value = ++_fenceValue;
            Marshal.ThrowExceptionForHR(_computeQueue->Signal(_computeFence, value));
            Marshal.ThrowExceptionForHR(_graphicsQueue->Wait(_computeFence, value));
            _computeSubmitted = false;
            RecordComputeBufferStateTransitions(
                D3D12_RESOURCE_STATES.D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
                D3D12_RESOURCE_STATES.D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATES.D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        }
        else if (producer == RhiQueueType.Graphics && consumer == RhiQueueType.Compute)
        {
            RecordComputeBufferStateTransitions(
                D3D12_RESOURCE_STATES.D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE | D3D12_RESOURCE_STATES.D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE,
                D3D12_RESOURCE_STATES.D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
            ulong value = ++_fenceValue;
            Marshal.ThrowExceptionForHR(_graphicsQueue->Signal(_fence, value));
            Marshal.ThrowExceptionForHR(_computeQueue->Wait(_fence, value));
            _graphicsSubmitted = false;
        }
        else
        {
            throw new NotSupportedException("D3D12 cross-queue synchronization is only implemented between graphics and compute.");
        }
    }

    private void RecordComputeBufferStateTransitions(
        D3D12_RESOURCE_STATES before,
        D3D12_RESOURCE_STATES after)
    {
        int transitionCount = 0;
        foreach (uint handle in _computeShaderResourceBuffers)
        {
            if (handle < _buffers.HandleLimit)
            {
                ref BufferEntry entry = ref _buffers[handle];
                if (entry.Active && entry.Resource != null && entry.State == before)
                {
                    transitionCount++;
                }
            }
        }
        if (transitionCount == 0)
        {
            return;
        }

        var cmd = (D3D12CommandList)AcquireCommandList(RhiQueueType.Graphics);
        foreach (uint handle in _computeShaderResourceBuffers)
        {
            if (handle >= _buffers.HandleLimit)
            {
                continue;
            }
            ref BufferEntry entry = ref _buffers[handle];
            if (!entry.Active || entry.Resource == null || entry.State != before)
            {
                continue;
            }

            var barrier = new D3D12_RESOURCE_BARRIER
            {
                Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                Flags = D3D12_RESOURCE_BARRIER_FLAGS.D3D12_RESOURCE_BARRIER_FLAG_NONE,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = entry.Resource,
                    Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                    StateBefore = before,
                    StateAfter = after
                }
            };
            cmd.Native->ResourceBarrier(1, &barrier);
            SetBufferState(new RhiBufferHandle(handle), after);
        }
        Submit(cmd);
    }
    /// <summary>Ends the current frame and signals its fence.</summary>
    public void EndFrame()
    {
        ulong signalValue = SignalAllQueues();
        _frameFenceValues[_frameSlot] = signalValue;
        _frameActive = false;
    }
    /// <summary>Waits until all submitted GPU work has completed.</summary>
    public void WaitIdle()
    {
        ulong signalValue = SignalAllQueues();
        ulong completed = _fence->GetCompletedValue();
        if (completed == ulong.MaxValue)
        {
            int reason = _device->GetDeviceRemovedReason();
            throw new InvalidOperationException($"D3D12 device removed (GetDeviceRemovedReason = 0x{reason:X8}).");
        }
        if (completed < signalValue)
        {
            Marshal.ThrowExceptionForHR(_fence->SetEventOnCompletion(signalValue, _fenceEvent));
            _ = Windows.WaitForSingleObject(_fenceEvent, Windows.INFINITE);
            if (_fence->GetCompletedValue() == ulong.MaxValue)
            {
                int reason = _device->GetDeviceRemovedReason();
                throw new InvalidOperationException($"D3D12 device removed during WaitIdle (GetDeviceRemovedReason = 0x{reason:X8}).");
            }
        }
    }

    private ulong SignalAllQueues()
    {
        // Only graphics advances the retirement fence, after both other queues finish this frame.
        ulong value = ++_fenceValue;
        if (_copySubmitted)
        {
            Marshal.ThrowExceptionForHR(_copyQueue->Signal(_copyFence, value));
            Marshal.ThrowExceptionForHR(_graphicsQueue->Wait(_copyFence, value));
            _copySubmitted = false;
        }
        if (_computeSubmitted)
        {
            Marshal.ThrowExceptionForHR(_computeQueue->Signal(_computeFence, value));
            Marshal.ThrowExceptionForHR(_graphicsQueue->Wait(_computeFence, value));
            _computeSubmitted = false;
        }
        Marshal.ThrowExceptionForHR(_graphicsQueue->Signal(_fence, value));
        return value;
    }
    /// <summary>Reads a texture into a tightly packed RGBA buffer.</summary>
    public bool TryReadbackTexture2D(RhiTextureHandle texture, Span<byte> destinationRgba, out uint width, out uint height)
    {
        ref var entry = ref _textures[texture.Value];
        width = entry.Width;
        height = entry.Height;
        uint bytesPerPixel = entry.Format == RhiFormat.R8_UNorm ? 1u : 4u;
        uint rowBytes = width * bytesPerPixel;
        uint rowPitch = (rowBytes + 255u) & ~255u;
        ulong totalSize = (ulong)rowPitch * height;
        if ((uint)destinationRgba.Length < rowBytes * height)
        {
            return false;
        }

        WaitIdle();
        ID3D12Resource* readback = CreateRawBufferResource(totalSize, D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_FLAG_NONE);
        bool mappedSuccessfully = false;
        try
        {
            ID3D12Resource* srcRes = entry.Resource;
            DXGI_FORMAT srcFmt = ToDxgiFormat(entry.Format);
            D3D12_RESOURCE_STATES readbackState = (entry.Usage & RhiTextureUsage.RenderTarget) != 0
                ? D3D12_RESOURCE_STATE_RENDER_TARGET
                : entry.CurrentState;
            uint w = width;
            uint h = height;
            ExecuteImmediateUpload(cmd =>
            {
                var toCopy = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = srcRes,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = readbackState,
                        StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE
                    }
                };
                cmd->ResourceBarrier(1, &toCopy);

                var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = srcRes,
                    Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                    SubresourceIndex = 0
                };
                var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
                {
                    pResource = readback,
                    Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                    PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                    {
                        Offset = 0,
                        Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                        {
                            Format = srcFmt,
                            Width = w,
                            Height = h,
                            Depth = 1,
                            RowPitch = rowPitch
                        }
                    }
                };
                cmd->CopyTextureRegion(&dstLoc, 0, 0, 0, &srcLoc, null);

                var backToRt = toCopy;
                backToRt.Transition.StateBefore = D3D12_RESOURCE_STATE_COPY_SOURCE;
                backToRt.Transition.StateAfter = readbackState;
                cmd->ResourceBarrier(1, &backToRt);
            });

            void* mapped = null;
            Marshal.ThrowExceptionForHR(readback->Map(0, null, &mapped));
            mappedSuccessfully = true;
            fixed (byte* dst = destinationRgba)
            {
                for (uint y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy((byte*)mapped + y * rowPitch, dst + y * rowBytes, rowBytes, rowBytes);
                }
            }
            var empty = new D3D12_RANGE { Begin = 0, End = 0 };
            readback->Unmap(0, &empty);
            mappedSuccessfully = false;
            return true;
        }
        finally
        {
            if (mappedSuccessfully)
            {
                var empty = new D3D12_RANGE { Begin = 0, End = 0 };
                readback->Unmap(0, &empty);
            }

            ReleaseGpuResource((IUnknown*)readback);
        }
    }
    /// <summary>Reads an RGBA16F texture into tightly packed, non-clamped half-float channels.</summary>
    public bool TryReadbackRgba16Float(RhiTextureHandle texture, Span<Half> destinationRgba, out uint width, out uint height)
    {
        ref var entry = ref _textures[texture.Value];
        width = entry.Width;
        height = entry.Height;
        if (entry.Format != RhiFormat.R16G16B16A16_Float ||
            (entry.Usage & RhiTextureUsage.CopySrc) == 0)
        {
            return false;
        }

        ulong pixelCount = (ulong)width * height;
        if (pixelCount > (ulong)destinationRgba.Length / 4)
        {
            return false;
        }

        ulong rowBytes = (ulong)width * 8;
        if (rowBytes > uint.MaxValue - 255UL)
        {
            return false;
        }

        if (_frameActive)
        {
            throw new InvalidOperationException("Submit and end the active frame before reading back a texture.");
        }

        uint rowPitch = (uint)((rowBytes + 255UL) & ~255UL);
        ulong totalSize = (ulong)rowPitch * height;
        WaitIdle();
        ID3D12Resource* readback = CreateRawBufferResource(totalSize, D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_FLAG_NONE);
        bool mappedSuccessfully = false;
        try
        {
            ID3D12Resource* srcRes = entry.Resource;
            D3D12_RESOURCE_STATES readbackState = entry.CurrentState;
            uint w = width;
            uint h = height;
            ExecuteImmediateRgba16Readback(srcRes, readback, w, h, rowPitch, readbackState);

            void* mapped = null;
            Marshal.ThrowExceptionForHR(readback->Map(0, null, &mapped));
            mappedSuccessfully = true;
            fixed (Half* dst = destinationRgba)
            {
                for (uint y = 0; y < height; y++)
                {
                    long offset = checked((long)((ulong)y * rowPitch));
                    Buffer.MemoryCopy((byte*)mapped + offset, (byte*)dst + checked((long)((ulong)y * rowBytes)),
                        checked((long)rowBytes), checked((long)rowBytes));
                }
            }
            var empty = new D3D12_RANGE { Begin = 0, End = 0 };
            readback->Unmap(0, &empty);
            mappedSuccessfully = false;
            return true;
        }
        finally
        {
            if (mappedSuccessfully)
            {
                var empty = new D3D12_RANGE { Begin = 0, End = 0 };
                readback->Unmap(0, &empty);
            }

            ReleaseGpuResource((IUnknown*)readback);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1508", Justification = "D3D12 command creation APIs populate native output pointers.")]
    private void ExecuteImmediateRgba16Readback(
        ID3D12Resource* source,
        ID3D12Resource* readback,
        uint width,
        uint height,
        uint rowPitch,
        D3D12_RESOURCE_STATES restoreState)
    {
        Guid allocGuid = typeof(ID3D12CommandAllocator).GUID;
        Guid listGuid = typeof(ID3D12GraphicsCommandList).GUID;
        ID3D12CommandAllocator* alloc = null;
        ID3D12GraphicsCommandList* list = null;
        try
        {
            Marshal.ThrowExceptionForHR(_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, &allocGuid, (void**)&alloc));
            Marshal.ThrowExceptionForHR(_device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, alloc, null, &listGuid, (void**)&list));

            if (restoreState != D3D12_RESOURCE_STATE_COPY_SOURCE)
            {
                var toCopy = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = source,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = restoreState,
                        StateAfter = D3D12_RESOURCE_STATE_COPY_SOURCE
                    }
                };
                list->ResourceBarrier(1, &toCopy);
            }

            var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = source,
                Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                SubresourceIndex = 0
            };
            var dstLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = readback,
                Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                {
                    Offset = 0,
                    Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                    {
                        Format = DXGI_FORMAT_R16G16B16A16_FLOAT,
                        Width = width,
                        Height = height,
                        Depth = 1,
                        RowPitch = rowPitch
                    }
                }
            };
            list->CopyTextureRegion(&dstLoc, 0, 0, 0, &srcLoc, null);

            if (restoreState != D3D12_RESOURCE_STATE_COPY_SOURCE)
            {
                var restore = new D3D12_RESOURCE_BARRIER
                {
                    Type = D3D12_RESOURCE_BARRIER_TYPE.D3D12_RESOURCE_BARRIER_TYPE_TRANSITION,
                    Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                    {
                        pResource = source,
                        Subresource = TerraFX.Interop.DirectX.D3D12.D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
                        StateBefore = D3D12_RESOURCE_STATE_COPY_SOURCE,
                        StateAfter = restoreState
                    }
                };
                list->ResourceBarrier(1, &restore);
            }

            Marshal.ThrowExceptionForHR(list->Close());
            ID3D12CommandList* raw = (ID3D12CommandList*)list;
            _graphicsQueue->ExecuteCommandLists(1, &raw);
            WaitIdle();
        }
        finally
        {
            if (list != null)
            {
                list->Release();
            }

            if (alloc != null)
            {
                alloc->Release();
            }
        }
    }

    private void ExecuteImmediateUpload(ImmediateRecordCallback record)
    {
        Guid allocGuid = typeof(ID3D12CommandAllocator).GUID;
        Guid listGuid = typeof(ID3D12GraphicsCommandList).GUID;
        ID3D12CommandAllocator* alloc = null;
        ID3D12GraphicsCommandList* list = null;
        try
        {
            Marshal.ThrowExceptionForHR(_device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, &allocGuid, (void**)&alloc));
            Marshal.ThrowExceptionForHR(_device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, alloc, null, &listGuid, (void**)&list));
            record(list);
            Marshal.ThrowExceptionForHR(list->Close());
            ID3D12CommandList* raw = (ID3D12CommandList*)list;
            _graphicsQueue->ExecuteCommandLists(1, &raw);
            WaitIdle();
        }
        finally
        {
            if (list != null)
            {
                list->Release();
            }

            if (alloc != null)
            {
                alloc->Release();
            }
        }
    }
}
