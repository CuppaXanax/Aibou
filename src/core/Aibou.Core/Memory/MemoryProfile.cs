namespace Aibou.Core.Memory;

/// <summary>Named memory budget profiles for different host targets.</summary>
public enum MemoryProfile
{
    /// <summary>Default desktop-oriented budgets.</summary>
    Default,
    /// <summary>Reduced budgets for memory-constrained targets.</summary>
    LowMemory,
    /// <summary>Expanded budgets for throughput-oriented targets.</summary>
    HighThroughput
}
