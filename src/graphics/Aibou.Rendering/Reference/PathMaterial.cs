using System.Numerics;

namespace Aibou.Rendering.Reference;

/// <summary>Linear Rec.709 reflectance and emitted radiance for the reference diffuse/GGX model.</summary>
public readonly record struct PathMaterial(
    uint MaterialId,
    Vector3 BaseColor,
    float Metallic = 0f,
    float Roughness = 0.5f,
    Vector3 Emission = default);
