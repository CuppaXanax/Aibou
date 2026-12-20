using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Rhi;

namespace Aibou.Rendering;

internal sealed class BonePaletteAllocator : IDisposable
{
    internal const int DefaultMaxSkinnedPalettesPerFrame = 1024;
    internal const int DefaultMatricesPerPalette = 128;
    private const int MinimumDirectHandleSlots = 1024;
    internal const int DirectSlotsPerPalette = 2;
    internal const int MatrixAlignment = 4;
    internal const ulong BoneMatrixSizeBytes = 64UL;
    internal const int MaxMatrixCapacity = int.MaxValue / (int)BoneMatrixSizeBytes;

    private readonly int _maxPalettesPerFrame;
    private readonly int _maxBonesPerFrame;
    private readonly IRhiDevice _device;
    private readonly Matrix4x4[] _currStaging;
    private readonly Matrix4x4[] _prevStaging;
    private readonly RhiBufferHandle[] _currBoneBuffers = new RhiBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly RhiBufferHandle[] _prevBoneBuffers = new RhiBufferHandle[RendererResourceSet.FrameSlotCount];
    private readonly int[] _handleToSlot;
    private readonly uint[] _handleToFrameTag;
    private readonly DeformationHandle[] _overflowHandles;
    private readonly int[] _overflowSlots;
    private int _overflowCount;
    private uint _frameTag;
    private int _frameSkinCursor;
    private int _boneMatrixCursor;
    private int _currentFrameSlot;

    internal int MaxSkinnedPalettesPerFrame => _maxPalettesPerFrame;
    internal int UniqueSkinnedPalettesLastFrame => _frameSkinCursor;
    internal int BoneMatrixCountLastFrame => _boneMatrixCursor;
    internal int MaxBonesPerFrame => _maxBonesPerFrame;
    internal int PaletteLimitDropsLastFrame { get; private set; }
    internal int MatrixLimitDropsLastFrame { get; private set; }
    internal int SkinnedDrawsDroppedLastFrame => PaletteLimitDropsLastFrame + MatrixLimitDropsLastFrame;
    internal RhiBufferHandle CurrentBuffer => _currBoneBuffers[_currentFrameSlot];
    internal RhiBufferHandle PreviousBuffer => _prevBoneBuffers[_currentFrameSlot];

    internal BonePaletteAllocator(IRhiDevice device, int maxPalettesPerFrame = DefaultMaxSkinnedPalettesPerFrame,
        int maxMatricesPerFrame = 0)
    {
        _device = device;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPalettesPerFrame);
        _maxPalettesPerFrame = maxPalettesPerFrame;
        _maxBonesPerFrame = maxMatricesPerFrame == 0
            ? checked(_maxPalettesPerFrame * DefaultMatricesPerPalette)
            : maxMatricesPerFrame;
        _currStaging = new Matrix4x4[_maxBonesPerFrame];
        _prevStaging = new Matrix4x4[_maxBonesPerFrame];
        int directCapacity = System.Math.Max(MinimumDirectHandleSlots, checked(_maxPalettesPerFrame * DirectSlotsPerPalette));
        _handleToSlot = new int[directCapacity];
        _handleToFrameTag = new uint[directCapacity];
        _overflowHandles = new DeformationHandle[_maxPalettesPerFrame];
        _overflowSlots = new int[_maxPalettesPerFrame];
    }

    internal void Initialize()
    {
        ulong bufferBytes = (ulong)_maxBonesPerFrame * BoneMatrixSizeBytes;
        for (int i = 0; i < _currBoneBuffers.Length; i++)
        {
            _currBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                bufferBytes, RhiBufferUsage.ShaderResource, RhiHeapType.Upload,
                StructureStrideBytes: (uint)BoneMatrixSizeBytes, DebugName: $"CurrBones_{i}"));
            _prevBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                bufferBytes, RhiBufferUsage.ShaderResource, RhiHeapType.Upload,
                StructureStrideBytes: (uint)BoneMatrixSizeBytes, DebugName: $"PrevBones_{i}"));
        }
    }

    internal void BeginFrame(int slot)
    {
        _currentFrameSlot = slot;
        _frameSkinCursor = 0;
        _boneMatrixCursor = 0;
        _overflowCount = 0;
        PaletteLimitDropsLastFrame = 0;
        MatrixLimitDropsLastFrame = 0;
        _frameTag++;
        if (_frameTag == 0)
        {
            Array.Clear(_handleToFrameTag);
            _frameTag = 1;
        }
    }

    // Count dispatch failures, not the earlier staging probe for the same palette.
    internal void DropDraw()
    {
        if (_frameSkinCursor >= _maxPalettesPerFrame)
        {
            PaletteLimitDropsLastFrame++;
        }
        else
        {
            MatrixLimitDropsLastFrame++;
        }
    }

    internal ulong GetBonePaletteOffset(DeformationHandle handle, in DeformationFrameData data) =>
        GetBonePaletteOffsetCore(data.SharedPose.IsValid ? data.SharedPose : handle, in data);

    internal void FlushUploads()
    {
        if (_boneMatrixCursor == 0)
        {
            return;
        }

        ReadOnlySpan<Matrix4x4> curr = _currStaging.AsSpan(0, _boneMatrixCursor);
        ReadOnlySpan<Matrix4x4> prev = _prevStaging.AsSpan(0, _boneMatrixCursor);
        _device.UploadBufferData(_currBoneBuffers[_currentFrameSlot], curr);
        _device.UploadBufferData(_prevBoneBuffers[_currentFrameSlot], prev);
    }

    public void Dispose()
    {
        for (int i = 0; i < _currBoneBuffers.Length; i++)
        {
            if (_currBoneBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_currBoneBuffers[i]);
            }

            if (_prevBoneBuffers[i].IsValid)
            {
                _device.DestroyBuffer(_prevBoneBuffers[i]);
            }
        }
    }

    private ulong GetBonePaletteOffsetCore(DeformationHandle handle, in DeformationFrameData data)
    {
        uint idx = handle.Value;
        if (idx < (uint)_handleToSlot.Length)
        {
            if (_handleToFrameTag[idx] == _frameTag)
            {
                return (ulong)_handleToSlot[idx] * BoneMatrixSizeBytes;
            }

            if (_frameSkinCursor >= _maxPalettesPerFrame)
            {
                return ulong.MaxValue;
            }

            int matrixIndex = _boneMatrixCursor;
            if (!TryStagePalette(in data))
            {
                return ulong.MaxValue;
            }

            _handleToSlot[idx] = matrixIndex;
            _handleToFrameTag[idx] = _frameTag;
            _frameSkinCursor++;
            return (ulong)matrixIndex * BoneMatrixSizeBytes;
        }

        for (int i = 0; i < _overflowCount; i++)
        {
            if (_overflowHandles[i] == handle)
            {
                return (ulong)_overflowSlots[i] * BoneMatrixSizeBytes;
            }
        }

        if (_frameSkinCursor >= _maxPalettesPerFrame)
        {
            return ulong.MaxValue;
        }

        int overflowMatrixIndex = _boneMatrixCursor;
        if (!TryStagePalette(in data))
        {
            return ulong.MaxValue;
        }

        _overflowHandles[_overflowCount] = handle;
        _overflowSlots[_overflowCount] = overflowMatrixIndex;
        _overflowCount++;
        _frameSkinCursor++;
        return (ulong)overflowMatrixIndex * BoneMatrixSizeBytes;
    }

    private bool TryStagePalette(in DeformationFrameData data)
    {
        int count = data.CurrentBoneMatrices.Length;
        // Align to 4-matrix (256-byte) boundaries for portable storage-buffer offset alignment.
        int alignedCount = (count + MatrixAlignment - 1) & ~(MatrixAlignment - 1);
        if (alignedCount > _maxBonesPerFrame - _boneMatrixCursor)
        {
            return false;
        }

        data.CurrentBoneMatrices.CopyTo(_currStaging.AsSpan(_boneMatrixCursor, count));
        Span<Matrix4x4> previous = _prevStaging.AsSpan(_boneMatrixCursor, count);
        int history = System.Math.Min(count, data.PreviousBoneMatrices.Length);
        data.PreviousBoneMatrices[..history].CopyTo(previous);
        data.CurrentBoneMatrices[history..].CopyTo(previous[history..]);
        _boneMatrixCursor += alignedCount;
        return true;
    }
}
