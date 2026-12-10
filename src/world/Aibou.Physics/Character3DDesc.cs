using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures shape dimensions, slope and stair limits, mass, push strength, collision layers, and initial pose for a 3D virtual character controller.
/// </summary>
public readonly record struct Character3DDesc(
    float Radius,
    float HalfHeight,
    Vector3 Position,
    float MaxSlopeAngleRadians = 0.7853982f,
    float StepHeight = 0.35f,
    float Mass = 70.0f,
    float MaxStrength = 100.0f,
    byte Layer = 0,
    byte InnerBodyLayer = 0,
    Vector3 Up = default,
    ulong UserData = 0);
