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

    /// <summary>Gets the dielectric transmission weight; one selects a fully transmissive rough glass surface.</summary>
    public float Transmission { get; init; }

    /// <summary>Gets the refractive index of a closed dielectric surface.</summary>
    public float IndexOfRefraction { get; init; } = 1.5f;

    /// <summary>Gets the non-negative RGB Beer-Lambert absorption coefficient per metre.</summary>
    public Vector3 Absorption { get; init; }

    /// <summary>Gets whether this response stands in for shading that path transport cannot evaluate.</summary>
    internal bool Approximate { get; init; }
    internal PathShadingModel Model { get; init; }
    internal PathTexture? BaseTexture { get; init; }
    internal PathTexture? NormalTexture { get; init; }
    internal PathTexture? MetalRoughTexture { get; init; }
    internal PathTexture? EmissiveTexture { get; init; }
    internal float NormalScale { get; init; } = 1f;
    internal Vector3 ShadeColor { get; init; }
    internal float ShadeShift { get; init; }
    internal float Toony { get; init; }
    internal Vector3 RimColor { get; init; }
    internal float RimPower { get; init; }
}