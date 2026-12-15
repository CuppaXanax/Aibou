using Aibou.Drawing;

namespace Aibou.Surfaces;

/// <summary>
/// A backend-independent 2D drawing surface that can be rendered with <see cref="IDrawingCanvas"/>
/// and composited or uploaded to the GPU as an <see cref="ISurface"/>.
/// </summary>
public interface IDrawingSurface : ISurface, IDisposable
{
    /// <summary>Gets whether this surface has been invalidated and needs rendering.</summary>
    bool NeedsRedraw { get; }

    /// <summary>Marks the surface for redraw.</summary>
    void Invalidate();

    /// <summary>Renders the callback when invalidated and returns <see langword="true"/> if drawing occurred.</summary>
    bool Render(Action<IDrawingCanvas> draw);

    /// <summary>Replays the display list when invalidated and returns <see langword="true"/> if drawing occurred.</summary>
    bool Render(DrawingDisplayList displayList);
}
