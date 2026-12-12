using System.Numerics;
using Aibou.Abstractions;
using Aibou.Rhi;

namespace Aibou.Rendering;

internal sealed class BonePaletteAllocator : IDisposable
{
    internal const int MaxBonesPerUpload = 512;
    internal const int MaxSkinnedPalettesPerFrame = 256;
    internal const ulong BonePaletteStrideBytes = (ulong)(MaxBonesPerUpload * 64);
    private const int DirectTableCapacity = 1024;
    private readonly IRhiDevice _device;
    private readonly Matrix4x4[] _identityBones = new Matrix4x4[MaxBonesPerUpload];
    private readonly RhiBufferHandle[] _currBoneBuffers = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _prevBoneBuffers = new RhiBufferHandle[3];
    private readonly int[] _handleToSlot = new int[DirectTableCapacity];
    private readonly uint[] _handleToFrameTag = new uint[DirectTableCapacity];
    private readonly DeformationHandle[] _overflowHandles = new DeformationHandle[MaxSkinnedPalettesPerFrame];
    private readonly int[] _overflowSlots = new int[MaxSkinnedPalettesPerFrame];
    private int _overflowCount;
    private uint _frameTag;
    private int _frameSkinCursor;
    private int _currentFrameSlot;
    internal int UniqueSkinnedPalettesLastFrame => _frameSkinCursor;
    internal int SkinnedDrawsDroppedLastFrame { get; set; }
    internal RhiBufferHandle CurrentBuffer => _currBoneBuffers[_currentFrameSlot];
    internal RhiBufferHandle PreviousBuffer => _prevBoneBuffers[_currentFrameSlot];
    internal BonePaletteAllocator(IRhiDevice device)
    {
        _device = device;
        Array.Fill(_identityBones, Matrix4x4.Identity);
    }

    internal void Initialize()
    {
        for (int i = 0; i < 3; i++)
        {
            _currBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                BonePaletteStrideBytes * MaxSkinnedPalettesPerFrame,
                RhiBufferUsage.ShaderResource, RhiHeapType.Upload,
                StructureStrideBytes: 64, DebugName: $"CurrBones_{i}"));
            _prevBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                BonePaletteStrideBytes * MaxSkinnedPalettesPerFrame,
                RhiBufferUsage.ShaderResource, RhiHeapType.Upload,
                StructureStrideBytes: 64, DebugName: $"PrevBones_{i}"));
            _device.UploadBufferData<Matrix4x4>(_currBoneBuffers[i], _identityBones);
            _device.UploadBufferData<Matrix4x4>(_prevBoneBuffers[i], _identityBones);
        }
    }

    internal void BeginFrame(int slot)
    {
        _currentFrameSlot = slot;
        _frameSkinCursor = 0;
        _overflowCount = 0;
        SkinnedDrawsDroppedLastFrame = 0;
        _frameTag++;
        if (_frameTag == 0)
        {
            Array.Clear(_handleToFrameTag);
            _frameTag = 1;
        }
    }

    internal void DropDraw() => SkinnedDrawsDroppedLastFrame++;
    internal ulong GetBonePaletteOffset(DeformationHandle handle, in DeformationFrameData data) =>
        GetBonePaletteOffsetCore(handle, in data);

    public void Dispose()
    {
        for (int i = 0; i < 3; i++)
        {
            if (_currBoneBuffers[i].IsValid) _device.DestroyBuffer(_currBoneBuffers[i]);
            if (_prevBoneBuffers[i].IsValid) _device.DestroyBuffer(_prevBoneBuffers[i]);
        }
    }

    private ulong GetBonePaletteOffsetCore(DeformationHandle handle, in DeformationFrameData data)
    {
        uint idx = handle.Value;
        if (idx < (uint)_handleToSlot.Length)
        {
            if (_handleToFrameTag[idx] == _frameTag)
                return (ulong)_handleToSlot[idx] * BonePaletteStrideBytes;

            if (_frameSkinCursor >= MaxSkinnedPalettesPerFrame)
                return ulong.MaxValue;

            int slot = _frameSkinCursor++;
            _handleToSlot[idx] = slot;
            _handleToFrameTag[idx] = _frameTag;
            return UploadPalette(slot, in data);
        }

        for (int i = 0; i < _overflowCount; i++)
            if (_overflowHandles[i] == handle)
                return (ulong)_overflowSlots[i] * BonePaletteStrideBytes;

        if (_frameSkinCursor >= MaxSkinnedPalettesPerFrame)
            return ulong.MaxValue;

        int overflowSlot = _frameSkinCursor++;
        _overflowHandles[_overflowCount] = handle;
        _overflowSlots[_overflowCount] = overflowSlot;
        _overflowCount++;
        return UploadPalette(overflowSlot, in data);
    }

    private ulong UploadPalette(int slot, in DeformationFrameData data)
    {
        ulong offset = (ulong)slot * BonePaletteStrideBytes;
        int count = System.Math.Min(data.CurrentBoneMatrices.Length, MaxBonesPerUpload);
        _device.UploadBufferData(_currBoneBuffers[_currentFrameSlot], data.CurrentBoneMatrices[..count], offset);
        _device.UploadBufferData(_prevBoneBuffers[_currentFrameSlot], data.PreviousBoneMatrices[..count], offset);
        return offset;
    }
}
