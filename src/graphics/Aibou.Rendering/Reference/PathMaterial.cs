using System.Numerics;
using Aibou.Rendering.Materials;

namespace Aibou.Rendering.Reference;

/// <summary>Linear Rec.709 reflectance and emitted radiance for the reference diffuse/GGX and character BSDF model.</summary>
public readonly record struct PathMaterial(
    uint MaterialId,
    Vector3 BaseColor,
    float Metallic = 0f,
    float Roughness = 0.5f,
    Vector3 Emission = default)
{
    /// <summary>Optional character/principled surface descriptor for physical skin, eye, hair, and fabric evaluation.</summary>
    public CharacterSurfaceTransportDescriptor? CharacterSurface { get; init; }
}
