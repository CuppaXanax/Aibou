using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public enum RhiQueueType : byte
{
    Graphics = 0,
    Compute = 1,
    Transfer = 2
}
