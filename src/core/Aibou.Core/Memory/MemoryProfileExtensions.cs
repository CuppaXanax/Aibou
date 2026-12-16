namespace Aibou.Core.Memory;

/// <summary>Provides budgets for a memory profile.</summary>
public static class MemoryProfileExtensions
{
    /// <summary>Gets the budget for a domain.</summary>
    public static long GetBudget(this MemoryProfile profile, MemoryDomain domain)
    {
        if ((uint)domain >= (uint)MemoryDomain.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(domain));
        }

        long multiplier = profile switch
        {
            MemoryProfile.Default => 1,
            MemoryProfile.LowMemory => 1,
            MemoryProfile.HighThroughput => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(profile))
        };
        long value = domain switch
        {
            MemoryDomain.UnmanagedArena => 64L * 1024 * 1024,
            MemoryDomain.UnmanagedPool => 128L * 1024 * 1024,
            MemoryDomain.GpuResident => 1024L * 1024 * 1024,
            MemoryDomain.GpuUpload => 64L * 1024 * 1024,
            MemoryDomain.AssetCache => 512L * 1024 * 1024,
            _ => 0
        };
        if (profile == MemoryProfile.LowMemory)
        {
            value /= 2;
        }

        return checked(value * multiplier);
    }
}
