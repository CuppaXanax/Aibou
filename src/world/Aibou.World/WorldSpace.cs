namespace Aibou.World;

/// <summary>
/// Specifies which spatial transform stores are provisioned for an <see cref="EntityWorld"/>.
/// </summary>
[Flags]
public enum WorldSpace
{
    /// <summary>The none option.</summary>
    None = 0,
    /// <summary>The space 3D option.</summary>
    Space3D = 1,
    /// <summary>The space 2D option.</summary>
    Space2D = 2
}
