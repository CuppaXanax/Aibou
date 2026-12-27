using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Index of a resource descriptor in the device's bindless descriptor table; <see cref="Invalid"/> indicates no descriptor is assigned.</summary>
public readonly record struct BindlessDescriptorIndex(uint Index)
{
    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static BindlessDescriptorIndex Invalid => new(uint.MaxValue);
    /// <summary>Returns <see langword="true"/> when <see cref="Index"/> is not <see cref="uint.MaxValue"/>; it does not check whether the descriptor remains allocated.</summary>
    public bool IsValid => Index != uint.MaxValue;
}
