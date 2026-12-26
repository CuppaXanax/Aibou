namespace Aibou.Content.Assets;

/// <summary>Named skin diffusion profile presets for physical and stylized character close-ups.</summary>
public enum SkinDiffusionPreset
{
    /// <summary>Balanced warm skin diffusion with dual-lobe specular.</summary>
    Default = 0,

    /// <summary>Fair/caucasian skin with longer red scattering radius and crisp blue absorption.</summary>
    Caucasian = 1,

    /// <summary>Warm medium skin with balanced red-green diffusion.</summary>
    Warm = 2,

    /// <summary>Deep melanin-rich skin with tighter diffusion radii and prominent dual-lobe sheen.</summary>
    Deep = 3,

    /// <summary>Art-directed stylized skin with softened warm terminator wrap.</summary>
    Stylized = 4
}
