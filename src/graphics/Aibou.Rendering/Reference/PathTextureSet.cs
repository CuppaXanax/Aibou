using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rhi;

namespace Aibou.Rendering.Reference;

/// <summary>Resolves material textures to bindless indices, sharing the renderer's uploads where they exist.</summary>
/// <param name="device">The device that owns the textures.</param>
internal sealed class PathTextureSet(IRhiDevice device) : IDisposable
{
    private readonly Dictionary<PathTexture, (RhiTextureHandle Handle, ulong Bytes)> _owned = [];

    /// <summary>Gets the size of textures that no renderer upload provided.</summary>
    internal ulong ResidentBytes { get; private set; }

    internal uint Descriptor(PathTexture texture) => device.GetBindlessIndex(Upload(texture)).Index;

    /// <summary>Returns bindless indices plus one for base, normal, metal-rough and emissive; zero means none.</summary>
    internal Vector4 Resolve(in PathMaterial material, GpuResourceUploader? uploader) => new(
        Index(material.BaseTexture, uploader, colorTexture: true),
        Index(material.NormalTexture, uploader, colorTexture: false),
        Index(material.MetalRoughTexture, uploader, colorTexture: false),
        Index(material.EmissiveTexture, uploader, colorTexture: true));

    /// <summary>Releases owned textures that no entry references.</summary>
    internal void Trim(ReadOnlySpan<PathMaterialEntry> entries)
    {
        if (_owned.Count == 0)
        {
            return;
        }

        var used = new HashSet<PathTexture>();
        foreach (ref readonly PathMaterialEntry entry in entries)
        {
            Add(entry.Material.BaseTexture);
            Add(entry.Material.NormalTexture);
            Add(entry.Material.MetalRoughTexture);
            Add(entry.Material.EmissiveTexture);
        }
        foreach (PathTexture texture in _owned.Keys.Where(texture => !used.Contains(texture)).ToArray())
        {
            (RhiTextureHandle handle, ulong bytes) = _owned[texture];
            _owned.Remove(texture);
            ResidentBytes -= bytes;
            device.DestroyTexture(handle);
        }

        void Add(PathTexture? texture)
        {
            if (texture is not null)
            {
                used.Add(texture);
            }
        }
    }

    private float Index(PathTexture? texture, GpuResourceUploader? uploader, bool colorTexture)
    {
        if (texture is null)
        {
            return 0f;
        }

        RhiTextureHandle handle = RhiTextureHandle.Invalid;
        if (uploader is not null && texture.Handle.IsValid)
        {
            handle = uploader.EnsureTextureUploaded(texture.Handle, colorTexture: colorTexture);
        }
        if (!handle.IsValid)
        {
            handle = Upload(texture);
        }
        return device.GetBindlessIndex(handle).Index + 1f;
    }

    private RhiTextureHandle Upload(PathTexture texture)
    {
        if (_owned.TryGetValue(texture, out var existing))
        {
            return existing.Handle;
        }

        AibouTexture source = texture.Source;
        byte[] pixels = source.MipLevels.Length > 0 ? source.MipLevels[0].Data : source.RgbaPixels;
        RhiTextureHandle handle = device.CreateTexture(new RhiTextureDesc(
            source.Width,
            source.Height,
            GpuResourceUploader.ToRhiFormat(source.Format),
            RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
            MipLevels: 1,
            DebugName: source.Name));
        _owned.Add(texture, (handle, (ulong)pixels.Length));
        ResidentBytes += (ulong)pixels.Length;
        if (GpuResourceUploader.IsBlockCompressed(source.Format))
        {
            device.UploadCompressedTextureMip(handle, pixels, source.Width, source.Height, 0);
        }
        else
        {
            device.UploadTextureMip(handle, pixels, source.Width, source.Height, 0);
        }
        return handle;
    }

    public void Dispose()
    {
        foreach ((RhiTextureHandle handle, _) in _owned.Values)
        {
            device.DestroyTexture(handle);
        }
        _owned.Clear();
        ResidentBytes = 0;
    }
}