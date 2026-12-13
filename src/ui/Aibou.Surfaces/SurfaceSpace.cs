namespace Aibou.Surfaces;

/// <summary>
/// Specifies the coordinate space in which a <see cref="SurfaceLayer"/> is composited and hit-tested.
/// </summary>
public enum SurfaceSpace
{
    /// <summary>
    /// Two-dimensional screen-space overlay coordinates measured in pixels from the top-left corner.
    /// </summary>
    Screen2D = 0,

    /// <summary>
    /// Three-dimensional world-space planar quad coordinates measured in meters.
    /// </summary>
    World3D = 1
}
