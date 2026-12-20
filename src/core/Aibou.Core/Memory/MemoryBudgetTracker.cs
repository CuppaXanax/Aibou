using System.Threading;
using Aibou.Core.Diagnostics;

namespace Aibou.Core.Memory;

/// <summary>Tracks current and peak allocations and configured byte budgets by memory domain using thread-safe counters.</summary>
public sealed class MemoryBudgetTracker
{
    private readonly long[] _current = new long[(int)MemoryDomain.Count];
    private readonly long[] _peak = new long[(int)MemoryDomain.Count];
    private readonly MemoryBudgetPolicy[] _policies = new MemoryBudgetPolicy[(int)MemoryDomain.Count];
    private readonly int[] _explicitPolicies = new int[(int)MemoryDomain.Count];
    private readonly object[] _policyGates = Enumerable.Range(0, (int)MemoryDomain.Count).Select(_ => new object()).ToArray();

    /// <summary>Initializes a new instance of <see cref="MemoryBudgetTracker"/>.</summary>
    public MemoryBudgetTracker() => ApplyProfile(MemoryProfile.Default);

    /// <summary>Sets the advisory threshold while preserving any configured hard limit.</summary>
    public void SetBudget(MemoryDomain domain, long budgetBytes)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        lock (_policyGates[(int)domain])
        {
            MemoryBudgetPolicy current = Volatile.Read(ref _policies[(int)domain]);
            Volatile.Write(ref _policies[(int)domain], new MemoryBudgetPolicy(budgetBytes, current.HardLimitBytes));
            Volatile.Write(ref _explicitPolicies[(int)domain], 1);
        }
    }

    /// <summary>Sets the advisory and hard limits for a memory domain.</summary>
    public void SetPolicy(MemoryDomain domain, MemoryBudgetPolicy policy)
    {
        ValidateDomain(domain);
        ArgumentNullException.ThrowIfNull(policy);
        ValidatePolicySupport(domain, policy);
        lock (_policyGates[(int)domain])
        {
            Volatile.Write(ref _policies[(int)domain], policy);
            Volatile.Write(ref _explicitPolicies[(int)domain], 1);
        }
    }

    /// <summary>Sets a policy only when no explicit policy has already been configured.</summary>
    public bool TrySetPolicy(MemoryDomain domain, MemoryBudgetPolicy policy)
    {
        ValidateDomain(domain);
        ArgumentNullException.ThrowIfNull(policy);
        ValidatePolicySupport(domain, policy);
        lock (_policyGates[(int)domain])
        {
            if (Volatile.Read(ref _explicitPolicies[(int)domain]) != 0)
            {
                return false;
            }

            Volatile.Write(ref _policies[(int)domain], policy);
            Volatile.Write(ref _explicitPolicies[(int)domain], 1);
            return true;
        }
    }

    /// <summary>Gets the configured advisory and hard limits for a memory domain.</summary>
    public MemoryBudgetPolicy GetPolicy(MemoryDomain domain)
    {
        ValidateDomain(domain);
        return Volatile.Read(ref _policies[(int)domain]);
    }

    /// <summary>
    /// Atomically reserves bytes. A configured hard limit is always enforced; when
    /// <paramref name="allowOverBudget"/> is false, the advisory threshold is enforced as well.
    /// </summary>
    public bool TryReserve(MemoryDomain domain, long bytes, bool allowOverBudget = true)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes == 0)
        {
            return true;
        }

        MemoryBudgetPolicy policy = GetPolicy(domain);
        long limit = policy.HardLimitBytes;
        if (!allowOverBudget && policy.AdvisoryBytes > 0 && (limit == 0 || policy.AdvisoryBytes < limit))
        {
            limit = policy.AdvisoryBytes;
        }

        return TryReserveCore(domain, bytes, limit);
    }

    /// <summary>Attempts to reserve bytes without exceeding the configured hard limit.</summary>
    public bool TryReserveHard(MemoryDomain domain, long bytes)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        long limit = GetPolicy(domain).HardLimitBytes;
        return TryReserveCore(domain, bytes, limit);
    }

    private bool TryReserveCore(MemoryDomain domain, long bytes, long limit)
    {
        if (bytes == 0)
        {
            return true;
        }

        int idx = (int)domain;
        long current;
        long next;
        do
        {
            current = Volatile.Read(ref _current[idx]);
            if (bytes > long.MaxValue - current)
            {
                return false;
            }

            next = current + bytes;
            if (limit > 0 && next > limit)
            {
                return false;
            }
        }
        while (Interlocked.CompareExchange(ref _current[idx], next, current) != current);

        UpdatePeak(idx, next);
        MemoryBudgetPolicy policy = GetPolicy(domain);
        EngineDiagnostics.RecordMemoryChange(
            domain,
            bytes,
            next,
            EffectiveBudget(policy));
        return true;
    }

    /// <summary>Accounts an allocation, throwing if it would exceed the selected domain's hard limit.</summary>
    public void RecordAllocation(MemoryDomain domain, long bytes)
    {
        ValidateDomain(domain);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (!TryReserveHard(domain, bytes))
        {
            long hardLimit = GetPolicy(domain).HardLimitBytes;
            throw new InvalidOperationException(
                $"Memory domain '{domain}' hard limit of {hardLimit} bytes would be exceeded by a {bytes}-byte allocation.");
        }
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
        MemoryBudgetPolicy policy = GetPolicy(domain);
        EngineDiagnostics.RecordMemoryChange(
            domain,
            next - current,
            next,
            EffectiveBudget(policy));
    }

    /// <summary>Gets the stats.</summary>
    public MemoryDomainStats GetStats(MemoryDomain domain)
    {
        ValidateDomain(domain);
        int idx = (int)domain;
        MemoryBudgetPolicy policy = GetPolicy(domain);
        return new MemoryDomainStats(
            domain,
            Volatile.Read(ref _current[idx]),
            Volatile.Read(ref _peak[idx]),
            EffectiveBudget(policy))
        {
            AdvisoryBudgetBytes = policy.AdvisoryBytes,
            HardLimitBytes = policy.HardLimitBytes
        };
    }

    /// <summary>Applies a named set of budgets.</summary>
    public void ApplyProfile(MemoryProfile profile)
    {
        if (!Enum.IsDefined(profile))
        {
            throw new ArgumentOutOfRangeException(nameof(profile));
        }

        for (int i = 0; i < (int)MemoryDomain.Count; i++)
        {
            lock (_policyGates[i])
            {
                if (Volatile.Read(ref _explicitPolicies[i]) != 0)
                {
                    continue;
                }

                MemoryBudgetPolicy? current = Volatile.Read(ref _policies[i]);
                Volatile.Write(
                    ref _policies[i],
                    new MemoryBudgetPolicy(profile.GetBudget((MemoryDomain)i), current?.HardLimitBytes ?? 0));
            }
        }
    }

    private static void ValidatePolicySupport(MemoryDomain domain, MemoryBudgetPolicy policy)
    {
        if (policy.HardLimitBytes > 0 && domain is MemoryDomain.GpuResident or MemoryDomain.GpuUpload)
        {
            throw new NotSupportedException(
                $"Hard limits for memory domain '{domain}' are unsupported until the RHI can reserve and roll back allocations.");
        }
    }

    private static long EffectiveBudget(MemoryBudgetPolicy policy)
    {
        if (policy.AdvisoryBytes == 0)
        {
            return policy.HardLimitBytes;
        }

        return policy.HardLimitBytes == 0
            ? policy.AdvisoryBytes
            : System.Math.Min(policy.AdvisoryBytes, policy.HardLimitBytes);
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
