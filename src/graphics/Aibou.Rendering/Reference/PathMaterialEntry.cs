using System.Numerics;

namespace Aibou.Rendering.Reference;

/// <summary>A deduplicated path material together with the coverage of the surfaces that use it.</summary>
/// <param name="Material">The response shared by every triangle that references the entry.</param>
/// <param name="Alpha">The base color opacity, before the base texture.</param>
/// <param name="AlphaCutoff">The cutout threshold, or zero to disable the test.</param>
/// <param name="Blended">Whether alpha is partial coverage.</param>
/// <param name="Approximate">Whether the authored shading is replaced by this stock response.</param>
/// <param name="CpuOnlyCoverage">Whether coverage comes from an alpha channel the GPU has no texture for.</param>
/// <param name="LightLinkMask">The receiver mask matched against linked lights; zero receives every light.</param>
internal readonly record struct PathMaterialEntry(
    PathMaterial Material,
    float Alpha,
    float AlphaCutoff,
    bool Blended,
    bool Approximate,
    bool CpuOnlyCoverage,
    ushort LightLinkMask = 0)
{
    /// <summary>Gets whether rays must evaluate alpha before accepting a hit.</summary>
    internal bool NeedsCoverage => Blended || AlphaCutoff > 0.001f && (Material.BaseTexture is not null || CpuOnlyCoverage || Alpha < AlphaCutoff);

    /// <summary>Returns the material with its textures sampled and its shading model reduced to a BSDF and emission.</summary>
    /// <param name="uv">The hit texture coordinates.</param>
    /// <param name="vertexColor">The interpolated vertex color, which callers also multiply into the base color.</param>
    internal PathMaterial Resolve(Vector2 uv, Vector3 vertexColor)
    {
        PathMaterial material = Material;
        if (material.BaseTexture is { } baseTexture)
        {
            Vector3 texel = PathSurface.DecodeAuthoredColor(baseTexture.Sample(uv));
            material = material with { BaseColor = material.BaseColor * texel, ShadeColor = material.ShadeColor * texel };
        }
        if (material.MetalRoughTexture is { } metalRough)
        {
            Vector4 texel = metalRough.Sample(uv);
            material = material with
            {
                Metallic = Math.Clamp(material.Metallic * texel.Z, 0f, 1f),
                Roughness = Math.Clamp(material.Roughness * texel.Y, 0.04f, 1f),
                RimColor = material.RimColor * texel.Y
            };
        }
        if (material.EmissiveTexture is { } emissive)
        {
            material = material with { Emission = material.Emission * PathSurface.DecodeAuthoredColor(emissive.Sample(uv)) };
        }

        return material.Model switch
        {
            PathShadingModel.Toon => material with { Metallic = 0f, Roughness = 1f, CharacterSurface = null },
            PathShadingModel.Unlit => material with
            {
                BaseColor = Vector3.Zero,
                Emission = material.BaseColor * vertexColor + material.Emission,
                CharacterSurface = null
            },
            _ => material
        };
    }
}