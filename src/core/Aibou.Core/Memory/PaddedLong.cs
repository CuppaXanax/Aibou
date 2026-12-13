using System.Runtime.InteropServices;

namespace Aibou.Core.Memory;

[StructLayout(LayoutKind.Explicit, Size = 128)]
internal struct PaddedLong
{
    [FieldOffset(64)]
    public long Value;
}
