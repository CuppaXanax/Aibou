namespace Aibou.Core.Memory;

/// <summary>Defines advisory and enforced limits for one memory domain.</summary>
/// <remarks>A zero advisory threshold disables reporting; a zero hard limit means unlimited.</remarks>
public sealed record MemoryBudgetPolicy
{
    /// <summary>Initializes a policy with optional advisory and hard limits.</summary>
    public MemoryBudgetPolicy(long advisoryBytes, long hardLimitBytes = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(advisoryBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(hardLimitBytes);
        AdvisoryBytes = advisoryBytes;
        HardLimitBytes = hardLimitBytes;
    }

    /// <summary>Gets the non-enforced threshold in bytes, or zero when disabled.</summary>
    public long AdvisoryBytes { get; }
    /// <summary>Gets the enforced reservation limit in bytes, or zero when unlimited.</summary>
    public long HardLimitBytes { get; }
}
