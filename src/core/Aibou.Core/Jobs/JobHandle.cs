namespace Aibou.Core.Jobs;

/// <summary>
/// Represents a generation-tagged completion token for a scheduled job batch.
/// </summary>
public readonly record struct JobHandle(ulong Generation)
{
    public static JobHandle Completed => default;
    public bool IsValid => Generation != 0;
}
