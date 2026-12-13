using System.Threading;

namespace Aibou.Core.Memory;

/// <summary>Represents memory budget tracker.</summary>
public sealed class MemoryBudgetTracker
{
    private readonly long[] _current = new long[(int)MemoryDomain.Count];
    private readonly long[] _peak = new long[(int)MemoryDomain.Count];
    private readonly long[] _budget = new long[(int)MemoryDomain.Count];

    /// <summary>Initializes a new instance of <see cref="MemoryBudgetTracker"/>.</summary>
    public MemoryBudgetTracker()
    {
        SetBudget(MemoryDomain.UnmanagedArena, 64L * 1024 * 1024);
        SetBudget(MemoryDomain.UnmanagedPool, 128L * 1024 * 1024);
        SetBudget(MemoryDomain.GpuResident, 1024L * 1024 * 1024);
        SetBudget(MemoryDomain.GpuUpload, 64L * 1024 * 1024);
        SetBudget(MemoryDomain.AssetCache, 512L * 1024 * 1024);
    }

    /// <summary>Sets the budget.</summary>
    public void SetBudget(MemoryDomain domain, long budgetBytes)
    {
        Volatile.Write(ref _budget[(int)domain], budgetBytes);
    }

    /// <summary>Attempts to reserve.</summary>
    public bool TryReserve(MemoryDomain domain, long bytes, bool allowOverBudget = true)
    {
        if (bytes <= 0) return true;
        int idx = (int)domain;
        long budget = Volatile.Read(ref _budget[idx]);
        long next = Interlocked.Add(ref _current[idx], bytes);
        if (!allowOverBudget && budget > 0 && next > budget)
        {
            Interlocked.Add(ref _current[idx], -bytes);
            return false;
        }

        UpdatePeak(idx, next);
        return true;
    }

    /// <summary>Performs the record allocation operation.</summary>
    public void RecordAllocation(MemoryDomain domain, long bytes)
    {
        if (bytes <= 0) return;
        int idx = (int)domain;
        long next = Interlocked.Add(ref _current[idx], bytes);
        UpdatePeak(idx, next);
    }

    /// <summary>Performs the record release operation.</summary>
    public void RecordRelease(MemoryDomain domain, long bytes)
    {
        if (bytes <= 0) return;
        int idx = (int)domain;
        long next = Interlocked.Add(ref _current[idx], -bytes);
        if (next < 0)
        {
            Interlocked.Exchange(ref _current[idx], 0);
        }
    }

    /// <summary>Gets the stats.</summary>
    public MemoryDomainStats GetStats(MemoryDomain domain)
    {
        int idx = (int)domain;
        return new MemoryDomainStats(
            domain,
            Volatile.Read(ref _current[idx]),
            Volatile.Read(ref _peak[idx]),
            Volatile.Read(ref _budget[idx]));
    }

    private void UpdatePeak(int idx, long candidate)
    {
        long observed;
        while (candidate > (observed = Volatile.Read(ref _peak[idx])))
        {
            if (Interlocked.CompareExchange(ref _peak[idx], candidate, observed) == observed)
                break;
        }
    }
}
