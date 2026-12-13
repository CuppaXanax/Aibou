using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents bindless descriptor index.</summary>
public readonly record struct BindlessDescriptorIndex(uint Index)
{
    /// <summary>Gets the invalid.</summary>
    public static BindlessDescriptorIndex Invalid => new(uint.MaxValue);
    /// <summary>Gets the is valid.</summary>
    public bool IsValid => Index != uint.MaxValue;
}
