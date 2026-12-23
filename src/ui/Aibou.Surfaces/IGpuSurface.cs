namespace Aibou.Surfaces;

/// <summary>A surface whose pixels are already available as a renderer-owned GPU texture.</summary>
public interface IGpuSurface : ISurface
{
    /// <summary>Gets whether <see cref="GpuTextureId"/> identifies a usable GPU texture.</summary>
    bool HasGpuTexture { get; }

    /// <summary>Gets the borrowed texture identifier for the device that created the surface.</summary>
    /// <remarks>Read only when <see cref="HasGpuTexture"/> is true. Do not destroy the texture or retain its identifier across resize or disposal.</remarks>
    uint GpuTextureId { get; }

    /// <summary>Returns and clears the accumulated dirty rectangle, if any.</summary>
    bool TryConsumeDirtyRect(out SurfaceDirtyRect rect);
}
