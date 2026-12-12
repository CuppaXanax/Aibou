using System.Numerics;
using Aibou.Abstractions;
using Aibou.Rhi;

namespace Aibou.Rendering;

internal sealed class BonePaletteAllocator : IDisposable
{
    internal const int MaxBonesPerUpload = 512;
    private const int MaxSkinnedPalettesPerFrame = 256;
    private const ulong BonePaletteStrideBytes = (ulong)(MaxBonesPerUpload * 64);
    private readonly IRhiDevice _device;
    private readonly Matrix4x4[] _identityBones = new Matrix4x4[MaxBonesPerUpload];
    private readonly RhiBufferHandle[] _currBoneBuffers = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _prevBoneBuffers = new RhiBufferHandle[3];
    private readonly DeformationHandle[] _frameSkinHandles = new DeformationHandle[MaxSkinnedPalettesPerFrame];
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
        SkinnedDrawsDroppedLastFrame = 0;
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
        for (int i = 0; i < _frameSkinCursor; i++)
            if (_frameSkinHandles[i] == handle)
                return (ulong)i * BonePaletteStrideBytes;

        if (_frameSkinCursor >= MaxSkinnedPalettesPerFrame)
            return ulong.MaxValue;

        int slot = _frameSkinCursor++;
        _frameSkinHandles[slot] = handle;
        ulong offset = (ulong)slot * BonePaletteStrideBytes;
        int count = System.Math.Min(data.CurrentBoneMatrices.Length, MaxBonesPerUpload);
        _device.UploadBufferData(_currBoneBuffers[_currentFrameSlot], data.CurrentBoneMatrices[..count], offset);
        _device.UploadBufferData(_prevBoneBuffers[_currentFrameSlot], data.PreviousBoneMatrices[..count], offset);
        return offset;
    }
}
