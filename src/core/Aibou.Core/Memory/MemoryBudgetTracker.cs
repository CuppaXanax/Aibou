using System.Threading;
using Aibou.Core.Diagnostics;

namespace Aibou.Core.Memory;

/// <summary>Tracks current and peak allocations and configured byte budgets by memory domain using thread-safe counters.</summary>
public sealed class MemoryBudgetTracker
{
    private readonly long[] _current = new long[(int)MemoryDomain.Count];
    private readonly long[] _peak = new long[(int)MemoryDomain.Count];
    private readonly long[] _budget = new long[(int)MemoryDomain.Count];

    /// <summary>Initializes a new instance of <see cref="MemoryBudgetTracker"/>.</summary>
    public MemoryBudgetTracker() => ApplyProfile(MemoryProfile.Default);

    /// <summary>Sets the budget.</summary>
    public void SetBudget(MemoryDomain domain, long budgetBytes)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        Volatile.Write(ref _budget[(int)domain], budgetBytes);
    }

    /// <summary>Attempts to reserve.</summary>
    public bool TryReserve(MemoryDomain domain, long bytes, bool allowOverBudget = true)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes == 0)
        {
            return true;
        }

        int idx = (int)domain;
        long budget = Volatile.Read(ref _budget[idx]);
        long next = Interlocked.Add(ref _current[idx], bytes);
        if (!allowOverBudget && budget > 0 && next > budget)
        {
            Interlocked.Add(ref _current[idx], -bytes);
            return false;
        }

        UpdatePeak(idx, next);
        EngineDiagnostics.RecordMemoryChange(domain, bytes, next, budget);
        return true;
    }

    /// <summary>Adds the allocation size to the selected memory-domain budget.</summary>
    public void RecordAllocation(MemoryDomain domain, long bytes)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes == 0)
        {
            return;
        }

        int idx = (int)domain;
        long next = Interlocked.Add(ref _current[idx], bytes);
        UpdatePeak(idx, next);
        EngineDiagnostics.RecordMemoryChange(domain, bytes, next, Volatile.Read(ref _budget[idx]));
    }

    /// <summary>Subtracts the released size from the selected memory-domain budget.</summary>
    public void RecordRelease(MemoryDomain domain, long bytes)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes == 0)
        {
            return;
        }

        int idx = (int)domain;
        long current, next;
        do
        {
            current = Volatile.Read(ref _current[idx]);
            next = System.Math.Max(0L, current - bytes);
        }
        while (Interlocked.CompareExchange(ref _current[idx], next, current) != current);
        EngineDiagnostics.RecordMemoryChange(domain, next - current, next, Volatile.Read(ref _budget[idx]));
    }

    /// <summary>Gets the stats.</summary>
    public MemoryDomainStats GetStats(MemoryDomain domain)
    {
        ValidateDomain(domain);
        int idx = (int)domain;
        return new MemoryDomainStats(
            domain,
            Volatile.Read(ref _current[idx]),
            Volatile.Read(ref _peak[idx]),
            Volatile.Read(ref _budget[idx]));
    }

    /// <summary>Applies a named set of budgets.</summary>
    public void ApplyProfile(MemoryProfile profile)
    {
        for (int i = 0; i < (int)MemoryDomain.Count; i++)
        {
            SetBudget((MemoryDomain)i, profile.GetBudget((MemoryDomain)i));
        }
    }

    private static void ValidateDomain(MemoryDomain domain)
    {
        if ((uint)domain >= (uint)MemoryDomain.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(domain));
        }
    }

    private void UpdatePeak(int idx, long candidate)
    {
        long observed;
        while (candidate > (observed = Volatile.Read(ref _peak[idx])))
        {
            if (Interlocked.CompareExchange(ref _peak[idx], candidate, observed) == observed)
            {
                break;
            }
        }
    }
}
