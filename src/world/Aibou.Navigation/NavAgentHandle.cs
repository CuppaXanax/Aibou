namespace Aibou.Navigation;

/// <summary>Opaque handle to a crowd navigation agent inside an <see cref="INavigationWorld"/>.</summary>
/// <param name="Value">Internal non-zero identifier.</param>
public readonly record struct NavAgentHandle(uint Value)
{
    /// <summary>Represents an invalid or unassigned navigation agent handle.</summary>
    public static NavAgentHandle Invalid => default;

    /// <summary>Gets a value indicating whether this handle refers to a valid navigation agent slot.</summary>
    public bool IsValid => Value != 0;
}
