using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Represents the closest surface hit returned by a 3D physics raycast.
/// </summary>
public readonly record struct RaycastHit3D(
    PhysicsBodyHandle Body,
    Vector3 Point,
    Vector3 Normal,
    float Fraction,
    ulong UserData = 0);
