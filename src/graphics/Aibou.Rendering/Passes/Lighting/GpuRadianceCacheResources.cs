using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Phase-separated, race-free GPU-resident adaptive spatial-hash radiance cache resources:
/// - Two double-buffered 256x128 RGBA32F snapshot textures (512 KB each): previous snapshot is read-only SRV during tracing;
///   next snapshot is written exclusively by the single-writer resolve compute pass.
/// - One 256x128 RGBA32F staging texture (512 KB) + one 128x128 R32_UInt atomic claim texture (64 KB)
///   guaranteeing at most one winning lane per cache entry writes proposals during PathTraceCS.
/// Total explicit VRAM: 1,638,400 bytes (1.56 MB), zero CPU readback.
/// </summary>
internal sealed class GpuRadianceCacheResources : IDisposable
{
    internal const uint InvalidDescriptorIndex = uint.MaxValue;
    internal const uint EntryCount = 16384u;
    internal const uint TextureWidth = 256u; // 128 entries * 2 texels/entry per row
    internal const uint TextureHeight = 128u; // 128 rows = 16,384 entries
    internal const ulong SnapshotSizeBytes = (ulong)TextureWidth * TextureHeight * 16UL; // 512 KB
    internal const ulong ClaimSizeBytes = (ulong)EntryCount * sizeof(uint); // 64 KB
    internal const ulong TotalSizeBytes = SnapshotSizeBytes * 3UL + ClaimSizeBytes; // 1,638,400 bytes

    private const int SnapshotBufferCount = 2;
    private const int MaxTraceBarriers = 3;
    private const int ResolveCompleteBarriers = 2;

    private static readonly Vector4[] ZeroSnapshotData = new Vector4[TextureWidth * TextureHeight];

    private readonly IRhiDevice _device;
    private readonly RhiTextureHandle[] _snapshots = new RhiTextureHandle[SnapshotBufferCount];
    private readonly RhiResourceState[] _snapshotStates = new RhiResourceState[SnapshotBufferCount];
    private RhiTextureHandle _staging;
    private RhiResourceState _stagingState;
    private RhiBufferHandle _claims;
    private RhiResourceState _claimsState;
    private uint _readIndex;
    private bool _hasValidSnapshot;
    private bool _claimsInitialized;
    private bool _needsClear;

    internal GpuRadianceCacheResources(IRhiDevice device)
    {
        _device = device;
    }

    internal bool IsAllocated => _snapshots[0].IsValid && _snapshots[1].IsValid && _staging.IsValid && _claims.IsValid;

    internal uint ResolveClearMode => !_claimsInitialized ? 2u : (_needsClear || !_hasValidSnapshot ? 1u : 0u);

    internal uint ReadSnapshotSrvIndex =>
        IsAllocated && _hasValidSnapshot && !_needsClear
            ? _device.GetBindlessIndex(_snapshots[_readIndex]).Index
            : InvalidDescriptorIndex;

    internal uint ResolvePrevSrvIndex =>
        IsAllocated
            ? _device.GetBindlessIndex(_snapshots[_readIndex]).Index
            : InvalidDescriptorIndex;

    internal uint ResolveNextUavIndex =>
        IsAllocated
            ? _device.GetBindlessUavIndex(_snapshots[1u - _readIndex]).Index
            : InvalidDescriptorIndex;

    internal uint StagingUavIndex =>
        IsAllocated && _claimsInitialized ? _device.GetBindlessUavIndex(_staging).Index : InvalidDescriptorIndex;

    internal uint StagingSrvIndex =>
        IsAllocated ? _device.GetBindlessIndex(_staging).Index : InvalidDescriptorIndex;

    internal RhiBufferHandle ClaimsBuffer => _claims;

    internal ulong ResidentBytes => IsAllocated ? TotalSizeBytes : 0UL;

    internal void EnsureAllocated()
    {
        if (IsAllocated)
        {
            return;
        }

        for (int i = 0; i < SnapshotBufferCount; i++)
        {
            _snapshots[i] = _device.CreateTexture(new RhiTextureDesc(
                TextureWidth,
                TextureHeight,
                RhiFormat.R32G32B32A32_Float,
                RhiTextureUsage.UnorderedAccess | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
                DebugName: i == 0 ? "DynamicLightingRadianceCacheSnap0" : "DynamicLightingRadianceCacheSnap1"));
            _device.UploadTexture2D(
                _snapshots[i],
                MemoryMarshal.AsBytes(ZeroSnapshotData.AsSpan()),
                TextureWidth,
                TextureHeight);
            _snapshotStates[i] = RhiResourceState.ShaderResource;
        }

        _staging = _device.CreateTexture(new RhiTextureDesc(
            TextureWidth,
            TextureHeight,
            RhiFormat.R32G32B32A32_Float,
            RhiTextureUsage.UnorderedAccess | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
            DebugName: "DynamicLightingRadianceCacheStaging"));
        _device.UploadTexture2D(
            _staging,
            MemoryMarshal.AsBytes(ZeroSnapshotData.AsSpan()),
            TextureWidth,
            TextureHeight);
        _stagingState = RhiResourceState.ShaderResource;

        _claims = _device.CreateBuffer(new RhiBufferDesc(
            ClaimSizeBytes,
            RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource,
            RhiHeapType.Default,
            sizeof(uint)));
        _claimsState = RhiResourceState.Common;

        _readIndex = 0u;
        _hasValidSnapshot = false;
        _claimsInitialized = false;
        _needsClear = true;
    }

    internal void Invalidate()
    {
        _needsClear = true;
        _hasValidSnapshot = false;
    }

    internal void PrepareForTrace(IRhiCommandList cmd)
    {
        if (!IsAllocated)
        {
            return;
        }

        Span<RhiResourceBarrier> barriers = stackalloc RhiResourceBarrier[MaxTraceBarriers];
        int count = 0;
        if (_snapshotStates[_readIndex] != RhiResourceState.ShaderResource)
        {
            barriers[count++] = RhiResourceBarrier.Transition(_snapshots[_readIndex], _snapshotStates[_readIndex], RhiResourceState.ShaderResource);
            _snapshotStates[_readIndex] = RhiResourceState.ShaderResource;
        }

        if (_stagingState != RhiResourceState.UnorderedAccess)
        {
            barriers[count++] = RhiResourceBarrier.Transition(_staging, _stagingState, RhiResourceState.UnorderedAccess);
            _stagingState = RhiResourceState.UnorderedAccess;
        }

        if (_claimsState != RhiResourceState.UnorderedAccess)
        {
            barriers[count++] = RhiResourceBarrier.Transition(_claims, _claimsState, RhiResourceState.UnorderedAccess);
            _claimsState = RhiResourceState.UnorderedAccess;
        }

        if (count > 0)
        {
            cmd.ResourceBarrier(barriers[..count]);
        }
    }

    internal void PrepareForResolve(IRhiCommandList cmd)
    {
        if (!IsAllocated)
        {
            return;
        }

        uint writeIndex = 1u - _readIndex;
        Span<RhiResourceBarrier> barriers = stackalloc RhiResourceBarrier[MaxTraceBarriers];
        int count = 0;
        if (_stagingState != RhiResourceState.ShaderResource)
        {
            barriers[count++] = RhiResourceBarrier.Transition(_staging, _stagingState, RhiResourceState.ShaderResource);
            _stagingState = RhiResourceState.ShaderResource;
        }

        if (_snapshotStates[writeIndex] != RhiResourceState.UnorderedAccess)
        {
            barriers[count++] = RhiResourceBarrier.Transition(_snapshots[writeIndex], _snapshotStates[writeIndex], RhiResourceState.UnorderedAccess);
            _snapshotStates[writeIndex] = RhiResourceState.UnorderedAccess;
        }

        // Claims stays UnorderedAccess across PathTraceCS -> RadianceCacheResolveCS; emit explicit UAV barrier.
        barriers[count++] = RhiResourceBarrier.Transition(_claims, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);

        cmd.ResourceBarrier(barriers[..count]);
    }

    internal void PrepareForNextTraceWave(IRhiCommandList cmd)
    {
        if (!IsAllocated)
        {
            return;
        }

        Span<RhiResourceBarrier> barriers =
        [
            RhiResourceBarrier.Transition(_staging, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess),
            RhiResourceBarrier.Transition(_claims, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess)
        ];
        cmd.ResourceBarrier(barriers);
    }

    internal void CompleteResolve(IRhiCommandList cmd)
    {
        if (!IsAllocated)
        {
            return;
        }

        uint writeIndex = 1u - _readIndex;
        Span<RhiResourceBarrier> barriers = stackalloc RhiResourceBarrier[ResolveCompleteBarriers];
        barriers[0] = RhiResourceBarrier.Transition(_snapshots[writeIndex], RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
        barriers[1] = RhiResourceBarrier.Transition(_claims, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);
        _snapshotStates[writeIndex] = RhiResourceState.ShaderResource;
        cmd.ResourceBarrier(barriers);

        _readIndex = writeIndex;
        _claimsInitialized = true;
        _hasValidSnapshot = true;
        _needsClear = false;
    }

    public void Dispose()
    {
        for (int i = 0; i < SnapshotBufferCount; i++)
        {
            if (_snapshots[i].IsValid)
            {
                _device.DestroyTexture(_snapshots[i]);
                _snapshots[i] = RhiTextureHandle.Invalid;
            }
        }

        if (_staging.IsValid)
        {
            _device.DestroyTexture(_staging);
            _staging = RhiTextureHandle.Invalid;
        }

        if (_claims.IsValid)
        {
            _device.DestroyBuffer(_claims);
            _claims = RhiBufferHandle.Invalid;
        }

        _claimsInitialized = false;
        _hasValidSnapshot = false;
        _needsClear = true;
    }
}
