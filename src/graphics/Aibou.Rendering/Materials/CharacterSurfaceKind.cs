namespace Aibou.Rendering.Materials;

/// <summary>Identifies the principled/character surface response family for transport and reference consumers.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1027:Mark enums with FlagsAttribute",
    Justification = "Mutually exclusive shader tags. Value 10 is reserved for water.")]
public enum CharacterSurfaceKind : byte
{
    /// <summary>Standard metallic-roughness diffuse and GGX.</summary>
    Standard = 0,

    /// <summary>Dielectric clearcoat over metallic-roughness substrate.</summary>
    Clearcoat = 1,

    /// <summary>Woven fabric with Charlie sheen, wrap, and thin-cloth transmission.</summary>
    Fabric = 2,

    /// <summary>Anisotropic GGX aligned with the surface tangent.</summary>
    Anisotropic = 3,

    /// <summary>Thin diffuse transmission with Beer-Lambert absorption.</summary>
    ThinTransmission = 4,

    /// <summary>Thin-film interference iridescence.</summary>
    Iridescence = 5,

    /// <summary>Physical skin with 3-channel diffusion profile, dual-lobe specular, and transmission.</summary>
    Skin = 6,

    /// <summary>Anatomical eye with corneal IOR refraction, recessed iris, limbus darkening, and wet specular.</summary>
    EyeCornea = 7,

    /// <summary>Hair/fur fiber scattering (R, TT, TRT) with cuticle tilt and self-shadowing.</summary>
    HairFiber = 8,

    /// <summary>Stylized two-tone ramp with silhouette coverage.</summary>
    StylizedRamp = 9,

    /// <summary>Coated, anisotropic substrate with sheen, thin transmission and thin-film interference.</summary>
    Layered = 11
}
