using System.Numerics;

namespace Aibou.Navigation;

/// <summary>Result of projecting a world-space point onto the nearest walkable navigation mesh surface.</summary>
/// <param name="Position">Nearest point on the navigation mesh surface in world space.</param>
/// <param name="PolygonRef">Backend polygon reference containing the sampled point.</param>
/// <param name="IsValid">Whether a valid navigable point was found within the requested search extents.</param>
public readonly record struct NavPointHit(Vector3 Position, ulong PolygonRef, bool IsValid);
