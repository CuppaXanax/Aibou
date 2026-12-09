using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct BindlessDescriptorIndex(uint Index)
{
    public static BindlessDescriptorIndex Invalid => new(uint.MaxValue);
    public bool IsValid => Index != uint.MaxValue;
}
