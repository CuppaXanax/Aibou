namespace Aibou.Surfaces;

/// <summary>
/// Identifies the kind of pointer interaction routed to an <see cref="ISurface"/>.
/// </summary>
public enum SurfacePointerEventKind
{
    /// <summary>The pointer moved over the surface.</summary>
    Move = 0,

    /// <summary>A pointer button was pressed.</summary>
    Down = 1,

    /// <summary>A pointer button was released.</summary>
    Up = 2,

    /// <summary>The pointer scroll wheel changed.</summary>
    Scroll = 3
}
