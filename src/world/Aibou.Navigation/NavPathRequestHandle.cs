namespace Aibou.Navigation;

/// <summary>Opaque handle to a queued asynchronous pathfinding request.</summary>
/// <param name="Value">Internal non-zero identifier.</param>
public readonly record struct NavPathRequestHandle(uint Value)
{
    /// <summary>Represents an invalid or unassigned path request handle.</summary>
    public static NavPathRequestHandle Invalid => default;

    /// <summary>Gets a value indicating whether this handle refers to a valid path request slot.</summary>
    public bool IsValid => Value != 0;
}
