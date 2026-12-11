namespace Aibou.World;

/// <summary>
/// Specifies which spatial transform stores are provisioned for an <see cref="EntityWorld"/>.
/// </summary>
[Flags]
public enum WorldSpace
{
    None = 0,
    Space3D = 1,
    Space2D = 2
}
