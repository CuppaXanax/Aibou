namespace Aibou.Core.Jobs;

/// <summary>
/// Represents a generation-tagged completion token for a scheduled job batch.
/// </summary>
public readonly record struct JobHandle(ulong Generation)
{
    /// <summary>Gets the completed.</summary>
    public static JobHandle Completed => default;
    /// <summary>Reports whether this handle or identifier is assigned and valid.</summary>
    public bool IsValid => Generation != 0;
}
