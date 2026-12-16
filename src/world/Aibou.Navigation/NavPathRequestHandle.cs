namespace Aibou.Navigation;

/// <summary>Opaque handle to a queued asynchronous pathfinding request.</summary>
/// <param name="Value">Internal non-zero identifier.</param>
public readonly record struct NavPathRequestHandle(uint Value)
{
    /// <summary>Represents an invalid or unassigned path request handle.</summary>
    public static NavPathRequestHandle Invalid => default;

    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not report whether the request is still pending or completed.</summary>
    public bool IsValid => Value != 0;
}
