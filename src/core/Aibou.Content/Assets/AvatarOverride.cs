namespace Aibou.Content.Assets;

/// <summary>Effect on an automatic expression category.</summary>
public enum AvatarOverride
{
    /// <summary>Leave the category untouched.</summary>
    None,
    /// <summary>Suppress the category while active.</summary>
    Block,
    /// <summary>Reduce the category by the active weight.</summary>
    Blend
}
