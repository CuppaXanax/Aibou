using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures a 3D deformable soft-body cloth sheet simulated via XPBD vertex constraints.
/// </summary>
public readonly record struct SoftBodyCloth3DDesc(
    Vector3 Position,
    int GridWidth = 16,
    int GridHeight = 16,
    float Spacing = 0.25f,
    bool PinTopCorners = true,
    float Compliance = 0.0001f,
    uint SolverIterations = 5,
    float Friction = 0.5f,
    float Restitution = 0.05f);
