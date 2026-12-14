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
    /// Removes a hosted <see cref="AvaloniaSurface"/> from this host and optionally disposes its window and render target.
    /// </summary>
    /// <param name="surface">The surface to remove.</param>
    /// <param name="dispose">When <see langword="true"/>, disposes <paramref name="surface"/> upon removal.</param>
    /// <returns><see langword="true"/> if the surface was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveSurface(AvaloniaSurface surface, bool dispose = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(surface);
        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(RemoveSurface));

        if (!_surfaces.Remove(surface))
        {
            return false;
        }

        if (dispose)
        {
            surface.Dispose();
        }

        return true;
    }

    /// <summary>
    /// Removes the hosted <see cref="AvaloniaSurface"/> matching <paramref name="surfaceId"/> and optionally disposes it.
    /// </summary>
    /// <param name="surfaceId">Identifier of the surface to remove.</param>
    /// <param name="dispose">When <see langword="true"/>, disposes the removed surface.</param>
    /// <returns><see langword="true"/> if a matching surface was removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveSurface(SurfaceId surfaceId, bool dispose = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(RemoveSurface));

        for (int i = 0; i < _surfaces.Count; i++)
        {
            if (_surfaces[i].Id == surfaceId)
            {
                AvaloniaSurface removed = _surfaces[i];
                _surfaces.RemoveAt(i);
                if (dispose)
                {
                    removed.Dispose();
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Renders all hosted <see cref="AvaloniaSurface"/> instances that require rasterization into their RGBA8 buffers.
    /// </summary>
    public void RenderAll()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(RenderAll));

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
