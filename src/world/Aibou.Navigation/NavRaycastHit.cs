using System.Numerics;

namespace Aibou.Navigation;

/// <summary>Result of a navigation mesh surface raycast from start to end.</summary>
/// <param name="Hit">Whether the ray hit a navigation mesh boundary before reaching the end point.</param>
/// <param name="Fraction">Normalized distance along the ray [0, 1] where the hit occurred (1 when unobstructed).</param>
/// <param name="HitPoint">World-space position where the ray terminated.</param>
/// <param name="HitNormal">Outward normal of the hit navigation mesh edge (zero when unobstructed).</param>
public readonly record struct NavRaycastHit(bool Hit, float Fraction, Vector3 HitPoint, Vector3 HitNormal);
