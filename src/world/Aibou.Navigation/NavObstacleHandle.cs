namespace Aibou.Navigation;

/// <summary>Opaque handle to a dynamic navigation obstacle inside an <see cref="INavigationWorld"/>.</summary>
/// <param name="Value">Internal non-zero identifier.</param>
public readonly record struct NavObstacleHandle(uint Value)
{
    /// <summary>Represents an invalid or unassigned navigation obstacle handle.</summary>
    public static NavObstacleHandle Invalid => default;

    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the obstacle remains registered in a navigation world.</summary>
    public bool IsValid => Value != 0;
}
