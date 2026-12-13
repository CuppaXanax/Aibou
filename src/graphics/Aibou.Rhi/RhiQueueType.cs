using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI queue type values.</summary>
public enum RhiQueueType : byte
{
    /// <summary>The graphics option.</summary>
    Graphics = 0,
    /// <summary>The compute option.</summary>
    Compute = 1,
    /// <summary>The transfer option.</summary>
    Transfer = 2
}
