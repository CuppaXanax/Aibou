using Aibou.Surfaces;

namespace Aibou.Drawing.Gpu;

/// <summary>Creates <see cref="GpuDrawingSurface"/> instances backed by a <see cref="GpuDrawingDevice"/>.</summary>
public sealed class GpuDrawingSurfaceFactory : IDrawingSurfaceFactory
{
    private readonly GpuDrawingDevice _device;

    /// <summary>Creates a surface factory bound to the specified GPU drawing device.</summary>
    public GpuDrawingSurfaceFactory(GpuDrawingDevice device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
    }

    /// <inheritdoc />
    public IDrawingSurface CreateSurface(SurfaceId id, string name, int width, int height) =>
        new GpuDrawingSurface(_device, id, name, width, height);
}
