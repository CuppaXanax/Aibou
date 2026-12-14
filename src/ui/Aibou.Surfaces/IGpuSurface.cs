namespace Aibou.Surfaces;

/// <summary>A surface whose pixels are already available as a renderer-owned GPU texture.</summary>
public interface IGpuSurface : ISurface
{
    /// <summary>Gets whether <see cref="GpuTextureId"/> identifies a usable GPU texture.</summary>
    bool HasGpuTexture { get; }

    /// <summary>Gets the opaque GPU texture identifier, without introducing an RHI dependency into this assembly.</summary>
    uint GpuTextureId { get; }

    /// <summary>Returns and clears the accumulated dirty rectangle, if any.</summary>
    bool TryConsumeDirtyRect(out SurfaceDirtyRect rect);
}
