namespace Aibou.Navigation;

/// <summary>Opaque handle to a baked or loaded navigation mesh inside an <see cref="INavigationWorld"/>.</summary>
/// <param name="Value">Internal non-zero identifier.</param>
public readonly record struct NavMeshHandle(uint Value)
{
    /// <summary>Represents an invalid or unassigned navigation mesh handle.</summary>
    public static NavMeshHandle Invalid => default;

    /// <summary>Gets a value indicating whether this handle refers to a valid navigation mesh slot.</summary>
    public bool IsValid => Value != 0;
}
