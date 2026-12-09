using System.Threading;

namespace Aibou.Core.Memory;

public enum MemoryDomain
{
    UnmanagedArena = 0,
    UnmanagedPool = 1,
    GpuResident = 2,
    GpuUpload = 3,
    AssetCache = 4,
    Count = 5
}
