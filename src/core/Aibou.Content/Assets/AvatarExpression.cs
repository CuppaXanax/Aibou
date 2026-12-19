namespace Aibou.Content.Assets;

/// <summary>Preset names follow VRM 1 spelling; custom names retain source spelling.</summary>
public sealed class AvatarExpression
{
    /// <summary>Case-insensitive expression identifier. Importers suffix conflicting custom names.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Whether this expression is a standardized VRM preset.</summary>
    public bool IsPreset { get; init; }
    /// <summary>Whether input weight should be thresholded rather than interpolated.</summary>
    public bool IsBinary { get; init; }
    /// <summary>Effect on blink presets.</summary>
    public AvatarOverride OverrideBlink { get; init; }
    /// <summary>Effect on look-at presets.</summary>
    public AvatarOverride OverrideLookAt { get; init; }
    /// <summary>Effect on mouth presets.</summary>
    public AvatarOverride OverrideMouth { get; init; }
    /// <summary>Weighted primitive-local morph targets.</summary>
    public AvatarMorphBind[] MorphBinds { get; init; } = [];
    /// <summary>Material vector targets.</summary>
    public AvatarMaterialBind[] MaterialBinds { get; init; } = [];
    /// <summary>Material UV targets.</summary>
    public AvatarTextureBind[] TextureBinds { get; init; } = [];
    /// <summary>Local joint offsets.</summary>
    public AvatarBoneBind[] BoneBinds { get; init; } = [];
}
