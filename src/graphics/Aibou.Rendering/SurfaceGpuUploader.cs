using Aibou.Rhi;
using Aibou.Surfaces;

namespace Aibou.Rendering;

/// <summary>
/// Synchronizes CPU-backed surface pixels onto GPU textures and directly exposes textures from GPU-backed surfaces.
/// </summary>
public sealed class SurfaceGpuUploader : IDisposable
{
    private struct SurfaceEntry
    {
        public RhiTextureHandle Texture;
        public int Width;
        public int Height;
    }

    private readonly IRhiDevice _device;
    private readonly Dictionary<SurfaceId, SurfaceEntry> _entries = new();
    private bool _disposed;

    /// <summary>Initializes a new instance of <see cref="SurfaceGpuUploader"/>.</summary>
    /// <param name="device">The RHI device used to allocate and update surface textures.</param>
    public SurfaceGpuUploader(IRhiDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
    }

    /// <summary>Gets the total number of partial or full texture region uploads issued by this uploader.</summary>
    public long TotalRegionUploads { get; private set; }

    /// <summary>Gets the total number of pixel bytes uploaded to GPU textures by this uploader.</summary>
    public long TotalUploadedBytes { get; private set; }

    /// <summary>
    /// Ensures a GPU texture exists for <paramref name="surface"/> and uploads any dirty pixel region.
    /// </summary>
    /// <param name="surface">The surface to synchronize.</param>
    /// <returns>The GPU texture handle backing <paramref name="surface"/>.</returns>
    public RhiTextureHandle Sync(ISurface surface)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(surface);

        SurfaceId id = surface.Id;
        int width = surface.Width;
        int height = surface.Height;
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(surface), "Surface dimensions must be positive.");
        }

        if (surface is IGpuSurface { HasGpuTexture: true } gpuSurface)
        {
            if (gpuSurface.GpuTextureId == 0)
            {
                throw new ArgumentException("A GPU-backed surface must expose a valid texture identifier.", nameof(surface));
            }

            Release(id);
            _ = gpuSurface.TryConsumeDirtyRect(out _);
            return new RhiTextureHandle(gpuSurface.GpuTextureId);
        }

        bool recreated = false;
        if (!_entries.TryGetValue(id, out SurfaceEntry entry) || entry.Width != width || entry.Height != height)
        {
            if (entry.Texture.IsValid)
            {
                _device.DestroyTexture(entry.Texture);
            }

            RhiTextureHandle created = _device.CreateTexture(new RhiTextureDesc(
                (uint)width,
                (uint)height,
                RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource,
                DebugName: surface.Name));

            entry = new SurfaceEntry
            {
                Texture = created,
                Width = width,
                Height = height
            };
            _entries[id] = entry;
            recreated = true;
        }

        if (recreated)
        {
            _ = surface.ConsumeDirtyRect();
            ReadOnlySpan<byte> fullPixels = surface.ReadRgba8Pixels();
            uint fullStride = (uint)(width * 4);
            _device.UploadTextureRegion2D(entry.Texture, fullPixels, 0, 0, (uint)width, (uint)height, fullStride);
            TotalRegionUploads++;
            TotalUploadedBytes += (long)width * height * 4;
            return entry.Texture;
        }

        if (!surface.IsDirty)
        {
            return entry.Texture;
        }

        SurfaceDirtyRect dirty = surface.ConsumeDirtyRect();
        if (dirty.IsEmpty)
        {
            return entry.Texture;
        }

        ReadOnlySpan<byte> pixels = surface.ReadRgba8Pixels();
        int startByte = ((dirty.Y * width) + dirty.X) * 4;
        ReadOnlySpan<byte> slice = pixels[startByte..];
        uint sourceRowStrideBytes = (uint)(width * 4);
        _device.UploadTextureRegion2D(
            entry.Texture,
            slice,
            (uint)dirty.X,
            (uint)dirty.Y,
            (uint)dirty.Width,
            (uint)dirty.Height,
            sourceRowStrideBytes);

        TotalRegionUploads++;
        TotalUploadedBytes += (long)dirty.Width * dirty.Height * 4;
        return entry.Texture;
    }

    /// <summary>Attempts to retrieve the GPU texture handle currently associated with <paramref name="id"/>.</summary>
    /// <param name="id">The surface identifier.</param>
    /// <param name="handle">The associated GPU texture handle, if present.</param>
    /// <returns><see langword="true"/> if a texture is tracked for <paramref name="id"/>; otherwise <see langword="false"/>.</returns>
    public bool TryGetTexture(SurfaceId id, out RhiTextureHandle handle)
    {
        if (_entries.TryGetValue(id, out SurfaceEntry entry))
        {
            handle = entry.Texture;
            return true;
        }

        handle = RhiTextureHandle.Invalid;
        return false;
    }

    /// <summary>Destroys and removes the GPU texture associated with <paramref name="id"/>, if any.</summary>
    /// <param name="id">The surface identifier to release.</param>
    public void Release(SurfaceId id)
    {
        if (_entries.Remove(id, out SurfaceEntry entry) && entry.Texture.IsValid)
        {
            _device.DestroyTexture(entry.Texture);
        }
    }

    /// <summary>Destroys all GPU textures managed by this uploader.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (SurfaceEntry entry in _entries.Values)
        {
            if (entry.Texture.IsValid)
            {
                _device.DestroyTexture(entry.Texture);
            }
        }

        _entries.Clear();
    }
}
