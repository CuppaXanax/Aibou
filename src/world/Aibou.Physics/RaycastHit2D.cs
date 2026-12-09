using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Represents the closest surface hit returned by a 2D physics raycast.
/// </summary>
public readonly record struct RaycastHit2D(
    PhysicsBodyHandle Body,
    Vector2 Point,
    Vector2 Normal,
    float Fraction);
