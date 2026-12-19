namespace Aibou.Content.Assets;

/// <summary>Joint rotation behavior.</summary>
public enum AvatarConstraintKind
{
    /// <summary>Inherit local rotation.</summary>
    Rotation,
    /// <summary>Inherit only twist around the chosen axis.</summary>
    Roll,
    /// <summary>Align the chosen axis toward the source.</summary>
    Aim
}
