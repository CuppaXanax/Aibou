namespace Aibou.Navigation;

/// <summary>Outcome status of a synchronous or asynchronous navigation path query.</summary>
public enum NavPathStatus
{
    /// <summary>The asynchronous request has not yet completed.</summary>
    Pending = 0,

    /// <summary>A complete path from start to destination was found.</summary>
    Complete = 1,

    /// <summary>A partial path reaching as close as possible to the destination was found.</summary>
    Partial = 2,

    /// <summary>No navigable path could be found.</summary>
    Failed = 3,

    /// <summary>The request handle or query arguments were invalid.</summary>
    Invalid = 4,
}
