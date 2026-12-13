using Aibou.Platform;

namespace Aibou.Surfaces;

/// <summary>
/// Describes a pointer event in surface-local pixel coordinates.
/// </summary>
/// <param name="Kind">The kind of pointer interaction.</param>
/// <param name="LocalX">Horizontal coordinate in surface pixels, measured from the left edge.</param>
/// <param name="LocalY">Vertical coordinate in surface pixels, measured from the top edge.</param>
/// <param name="Button">The mouse button associated with button press or release events.</param>
/// <param name="ScrollDelta">The scroll wheel delta associated with scroll events.</param>
public readonly record struct SurfacePointerEvent(
    SurfacePointerEventKind Kind,
    float LocalX,
    float LocalY,
    MouseButton Button = MouseButton.Left,
    float ScrollDelta = 0f);
