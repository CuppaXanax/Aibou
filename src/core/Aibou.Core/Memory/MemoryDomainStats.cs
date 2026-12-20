using System.Threading;

namespace Aibou.Core.Memory;

/// <summary>Represents current, peak, advisory, and hard-limit memory statistics for a memory domain.</summary>
/// <param name="Domain">The memory domain.</param>
/// <param name="CurrentBytes">The current allocated bytes.</param>
/// <param name="PeakBytes">The peak allocated bytes.</param>
/// <param name="BudgetBytes">The effective display byte budget, preferring advisory bytes when configured.</param>
public readonly record struct MemoryDomainStats(
    MemoryDomain Domain,
    long CurrentBytes,
    long PeakBytes,
    long BudgetBytes)
{
    /// <summary>Gets the advisory threshold in bytes, or zero when disabled.</summary>
    public long AdvisoryBudgetBytes { get; init; }
    /// <summary>Gets the enforced hard limit in bytes, or zero when unlimited.</summary>
    public long HardLimitBytes { get; init; }

    /// <summary>Gets current bytes as a fraction of the configured budget, or zero when no budget is set.</summary>
    public double Utilization => BudgetBytes > 0 ? (double)CurrentBytes / BudgetBytes : 0.0;
    /// <summary>Gets whether current usage exceeds a non-zero configured budget.</summary>
    public bool IsOverBudget => BudgetBytes > 0 && CurrentBytes > BudgetBytes;
}
