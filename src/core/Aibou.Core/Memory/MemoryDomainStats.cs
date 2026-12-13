using System.Threading;

namespace Aibou.Core.Memory;

/// <summary>Represents current, peak, and budget memory statistics for a memory domain.</summary>
/// <param name="Domain">The memory domain.</param>
/// <param name="CurrentBytes">The current allocated bytes.</param>
/// <param name="PeakBytes">The peak allocated bytes.</param>
/// <param name="BudgetBytes">The configured byte budget.</param>
public readonly record struct MemoryDomainStats(
    MemoryDomain Domain,
    long CurrentBytes,
    long PeakBytes,
    long BudgetBytes)
{
    /// <summary>Gets the utilization.</summary>
    public double Utilization => BudgetBytes > 0 ? (double)CurrentBytes / BudgetBytes : 0.0;
    /// <summary>Gets the is over budget.</summary>
    public bool IsOverBudget => BudgetBytes > 0 && CurrentBytes > BudgetBytes;
}
