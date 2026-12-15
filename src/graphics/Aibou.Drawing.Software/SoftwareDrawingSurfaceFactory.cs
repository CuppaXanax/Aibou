using Aibou.Surfaces;

namespace Aibou.Drawing.Software;

/// <summary>Creates <see cref="SoftwareDrawingSurface"/> instances backed by a <see cref="SoftwareDrawingDevice"/>.</summary>
public sealed class SoftwareDrawingSurfaceFactory : IDrawingSurfaceFactory
{
    private readonly SoftwareDrawingDevice _device;

    /// <summary>Creates a surface factory bound to the specified software drawing device.</summary>
    public SoftwareDrawingSurfaceFactory(SoftwareDrawingDevice device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
    }

    /// <inheritdoc />
    public IDrawingSurface CreateSurface(SurfaceId id, string name, int width, int height) =>
        new SoftwareDrawingSurface(_device, id, name, width, height);
}
