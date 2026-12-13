namespace Aibou.Surfaces;

/// <summary>
/// Represents the result of a successful 2D or 3D pointer hit-test against a <see cref="SurfaceLayer"/>.
/// </summary>
/// <param name="Layer">The hit surface layer.</param>
/// <param name="LocalX">Hit horizontal coordinate in surface-local pixels.</param>
/// <param name="LocalY">Hit vertical coordinate in surface-local pixels.</param>
/// <param name="Distance">Distance along the ray in meters for 3D hits, or zero for 2D hits.</param>
public readonly record struct SurfaceHitResult(
    SurfaceLayer Layer,
    float LocalX,
    float LocalY,
    float Distance);
