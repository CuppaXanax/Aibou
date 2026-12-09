using System.Threading;

namespace Aibou.Core.Memory;

public readonly record struct MemoryDomainStats(
    MemoryDomain Domain,
    long CurrentBytes,
    long PeakBytes,
    long BudgetBytes)
{
    public double Utilization => BudgetBytes > 0 ? (double)CurrentBytes / BudgetBytes : 0.0;
    public bool IsOverBudget => BudgetBytes > 0 && CurrentBytes > BudgetBytes;
}
