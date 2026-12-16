namespace Aibou.Navigation;

/// <summary>Opaque handle to a crowd navigation agent inside an <see cref="INavigationWorld"/>.</summary>
/// <param name="Value">Internal non-zero identifier.</param>
public readonly record struct NavAgentHandle(uint Value)
{
    /// <summary>Represents an invalid or unassigned navigation agent handle.</summary>
    public static NavAgentHandle Invalid => default;

    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the agent remains registered in a navigation world.</summary>
    public bool IsValid => Value != 0;
}
