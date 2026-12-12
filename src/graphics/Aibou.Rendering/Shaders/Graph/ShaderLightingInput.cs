namespace Aibou.Rendering.Shaders.Graph;

/// <summary>Identifies a built-in value available in the custom lighting stage.</summary>
public enum ShaderLightingInput : byte
{
    /// <summary>The direction toward the primary light.</summary>
    LightDir,
    /// <summary>The primary light's radiance.</summary>
    LightColor,
    /// <summary>The primary light's visibility.</summary>
    ShadowFactor,
    /// <summary>The ambient irradiance.</summary>
    AmbientIrradiance,
    /// <summary>The evaluated surface base color.</summary>
    SurfaceBaseColor,
    /// <summary>The evaluated surface shade color.</summary>
    SurfaceShadeColor,
    /// <summary>The evaluated surface normal.</summary>
    SurfaceNormal,
    /// <summary>The evaluated surface roughness.</summary>
    SurfaceRoughness,
    /// <summary>The evaluated surface metallic factor.</summary>
    SurfaceMetallic,
    /// <summary>The evaluated surface occlusion.</summary>
    SurfaceOcclusion,
    /// <summary>The evaluated surface rim color.</summary>
    SurfaceRimColor,
    /// <summary>The evaluated surface emissive radiance.</summary>
    SurfaceEmissive
}
