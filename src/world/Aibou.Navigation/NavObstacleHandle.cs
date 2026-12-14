namespace Aibou.Navigation;

/// <summary>Opaque handle to a dynamic navigation obstacle inside an <see cref="INavigationWorld"/>.</summary>
/// <param name="Value">Internal non-zero identifier.</param>
public readonly record struct NavObstacleHandle(uint Value)
{
    /// <summary>Represents an invalid or unassigned navigation obstacle handle.</summary>
    public static NavObstacleHandle Invalid => default;

    /// <summary>Gets a value indicating whether this handle refers to a valid navigation obstacle slot.</summary>
    public bool IsValid => Value != 0;
}
