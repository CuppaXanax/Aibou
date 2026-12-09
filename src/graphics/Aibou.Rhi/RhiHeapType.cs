using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public enum RhiHeapType : byte
{
    Default = 0,
    Upload = 1,
    Readback = 2
}
