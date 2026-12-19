namespace Aibou.Content.Assets;

/// <summary>View-dependent primitive visibility.</summary>
public enum AvatarVisibility
{
    /// <summary>Use head skinning to determine visibility.</summary>
    Auto,
    /// <summary>Show in both views.</summary>
    Both,
    /// <summary>Only visible from the avatar's perspective.</summary>
    FirstPersonOnly,
    /// <summary>Only visible from outside the avatar.</summary>
    ThirdPersonOnly
}
