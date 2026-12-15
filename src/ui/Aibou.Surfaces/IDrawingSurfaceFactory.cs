namespace Aibou.Surfaces;

/// <summary>
/// Creates backend-independent <see cref="IDrawingSurface"/> instances backed by the configured drawing provider.
/// </summary>
public interface IDrawingSurfaceFactory
{
    /// <summary>Creates a new drawing surface with the requested identity and pixel dimensions.</summary>
    IDrawingSurface CreateSurface(SurfaceId id, string name, int width, int height);
}
