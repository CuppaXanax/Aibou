using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// GPU-resident adaptive spatial-hash radiance cache texture for real-time dynamic GI transport.
/// Stores 16,384 cache entries (2 RGBA32F texels per entry in a 256x128 UAV texture = 512 KB VRAM),
/// persists across frames on the GPU with zero CPU readback, and resets cleanly on scene changes.
/// </summary>
internal sealed class GpuRadianceCacheResources : IDisposable
{
    internal const uint EntryCount = 16384u;
    internal const uint TextureWidth = 256u; // 128 entries * 2 texels/entry per row
    internal const uint TextureHeight = 128u; // 128 rows = 16,384 entries
    internal const ulong SizeBytes = (ulong)TextureWidth * TextureHeight * 16UL; // 512 KB VRAM

    private static readonly Vector4[] ZeroClearData = new Vector4[TextureWidth * TextureHeight];

    private readonly IRhiDevice _device;
    private RhiTextureHandle _texture;

    internal GpuRadianceCacheResources(IRhiDevice device)
    {
        _device = device;
    }

    internal uint UavIndex => _texture.IsValid ? _device.GetBindlessUavIndex(_texture).Index : 0u;

    internal ulong ResidentBytes => _texture.IsValid ? SizeBytes : 0UL;

    internal void EnsureAllocated()
    {
        if (_texture.IsValid)
        {
            return;
        }

        _texture = _device.CreateTexture(new RhiTextureDesc(
            TextureWidth,
            TextureHeight,
            RhiFormat.R32G32B32A32_Float,
            RhiTextureUsage.UnorderedAccess | RhiTextureUsage.ShaderResource,
            DebugName: "DynamicLightingGpuRadianceCache"));
        _device.UploadTexture2D(
            _texture,
            MemoryMarshal.AsBytes(ZeroClearData.AsSpan()),
            TextureWidth,
            TextureHeight);
    }

    internal void Reset()
    {
        EnsureAllocated();
        _device.UploadTexture2D(
            _texture,
            MemoryMarshal.AsBytes(ZeroClearData.AsSpan()),
            TextureWidth,
            TextureHeight);
    }

    public void Dispose()
    {
        if (_texture.IsValid)
        {
            _device.DestroyTexture(_texture);
            _texture = RhiTextureHandle.Invalid;
        }
    }
}
