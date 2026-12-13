using Aibou.Surfaces;
using Avalonia.Controls;

namespace Aibou.Plugin.Avalonia;

/// <summary>
/// Manages the lifecycle and batch rendering of headless <see cref="AvaloniaSurface"/> instances.
/// </summary>
public sealed class AvaloniaSurfaceHost : IDisposable
{
    private readonly List<AvaloniaSurface> _surfaces = [];
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="AvaloniaSurfaceHost"/> and ensures the headless Avalonia runtime is ready.
    /// </summary>
    public AvaloniaSurfaceHost()
    {
        AvaloniaHeadlessRuntime.EnsureInitialized();
    }

    /// <summary>Gets the active <see cref="AvaloniaSurface"/> instances owned by this host.</summary>
    public IReadOnlyList<AvaloniaSurface> Surfaces => _surfaces;

    /// <summary>
    /// Creates, registers, and returns a new <see cref="AvaloniaSurface"/> hosting <paramref name="content"/>.
    /// </summary>
    /// <param name="id">The unique surface identifier.</param>
    /// <param name="name">The diagnostic name of the surface.</param>
    /// <param name="width">Surface width in pixels.</param>
    /// <param name="height">Surface height in pixels.</param>
    /// <param name="content">The root Avalonia control to host.</param>
    /// <returns>The created <see cref="AvaloniaSurface"/>.</returns>
    public AvaloniaSurface CreateSurface(SurfaceId id, string name, int width, int height, Control content)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AvaloniaSurface surface = new(id, name, width, height, content);
        _surfaces.Add(surface);
        return surface;
    }

    /// <summary>
    /// Renders all hosted <see cref="AvaloniaSurface"/> instances into their RGBA8 buffers.
    /// </summary>
    public void RenderAll()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        for (int i = 0; i < _surfaces.Count; i++)
        {
            _surfaces[i].RenderFrame();
        }
    }

    /// <summary>
    /// Disposes all hosted <see cref="AvaloniaSurface"/> instances.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (int i = 0; i < _surfaces.Count; i++)
        {
            _surfaces[i].Dispose();
        }

        _surfaces.Clear();
    }
}
