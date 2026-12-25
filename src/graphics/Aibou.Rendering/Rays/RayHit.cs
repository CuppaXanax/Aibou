using System.Numerics;

namespace Aibou.Rendering.Rays;

/// <summary>
/// A covered world-space surface intersection. Barycentrics are the weights for B and C;
/// the A weight is one minus their sum. Distance is measured in metres.
/// </summary>
public readonly record struct RayHit(
    uint InstanceId,
    uint PrimitiveIndex,
    uint MaterialId,
    float Distance,
    Vector2 Barycentrics,
    Vector3 Position,
    Vector3 GeometricNormal,
    Vector3 Normal,
    Vector4 Tangent,
    Vector2 TexCoord,
    Vector4 Color,
    bool FrontFace,
    float TextureLod,
    float Alpha);
