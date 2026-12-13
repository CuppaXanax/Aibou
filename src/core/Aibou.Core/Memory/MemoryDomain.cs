using System.Threading;

namespace Aibou.Core.Memory;

/// <summary>Specifies memory domain values.</summary>
public enum MemoryDomain
{
    /// <summary>The unmanaged arena option.</summary>
    UnmanagedArena = 0,
    /// <summary>The unmanaged pool option.</summary>
    UnmanagedPool = 1,
    /// <summary>The GPU resident option.</summary>
    GpuResident = 2,
    /// <summary>The GPU upload option.</summary>
    GpuUpload = 3,
    /// <summary>The asset cache option.</summary>
    AssetCache = 4,
    /// <summary>The count option.</summary>
    Count = 5
}
