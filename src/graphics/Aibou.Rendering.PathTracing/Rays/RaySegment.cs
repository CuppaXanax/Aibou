using System.Numerics;

namespace Aibou.Rendering.Rays;

/// <summary>
/// A world-space ray with a unit direction and a finite interval in metres.
/// The footprint diameter at distance t is ConeWidth + t * ConeSpread.
/// </summary>
public readonly record struct RaySegment(
    Vector3 Origin,
    Vector3 Direction,
    float MinDistance,
    float MaxDistance,
    float ConeWidth = 0f,
    float ConeSpread = 0f)
{
    /// <summary>Rejects invalid rays before traversal on either backend.</summary>
    public void Validate()
    {
        if (!float.IsFinite(Origin.X) || !float.IsFinite(Origin.Y) || !float.IsFinite(Origin.Z) ||
            !float.IsFinite(Direction.LengthSquared()) || MathF.Abs(Direction.LengthSquared() - 1f) > 1e-5f)
        {
            throw new ArgumentException("A ray requires a finite origin and a unit direction.");
        }

        if (!(MinDistance >= 0f && MaxDistance > MinDistance && float.IsFinite(MaxDistance)) ||
            !(ConeWidth >= 0f && ConeSpread >= 0f && float.IsFinite(ConeWidth + MaxDistance * ConeSpread)))
        {
            throw new ArgumentException("A ray requires a finite, increasing distance interval and nonnegative finite footprint.");
        }
    }
}
