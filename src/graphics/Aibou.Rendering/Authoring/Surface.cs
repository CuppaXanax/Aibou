using System.Numerics;

namespace Aibou.Rendering.Authoring;

/// <summary>Linear PBR values. A zero tangent normal denotes the flat normal.</summary>
public readonly record struct Surface(Vector4 BaseColor, float Metallic = 0, float Roughness = 0.8f,
    Vector3 Normal = default, Vector3 Emissive = default)
{
    internal Vector3 UnitNormal => Normal.LengthSquared() > 1e-12f ? Vector3.Normalize(Normal) : Vector3.UnitZ;

    /// <summary>Blends in linear space and renormalizes the tangent normal.</summary>
    public static Surface Blend(Surface a, Surface b, float mask)
    {
        float t = Math.Clamp(mask, 0, 1);
        var result = new Surface(Vector4.Lerp(a.BaseColor, b.BaseColor, t),
            float.Lerp(a.Metallic, b.Metallic, t), float.Lerp(a.Roughness, b.Roughness, t),
            Vector3.Lerp(a.UnitNormal, b.UnitNormal, t), Vector3.Lerp(a.Emissive, b.Emissive, t));
        return result with { Normal = result.UnitNormal };
    }
}
