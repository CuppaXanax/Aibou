using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Index of a resource descriptor in the device's bindless descriptor table; <see cref="Invalid"/> indicates no descriptor is assigned.</summary>
public readonly record struct BindlessDescriptorIndex(uint Index)
{
    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static BindlessDescriptorIndex Invalid => new(uint.MaxValue);
    /// <summary>Reports whether this handle or identifier is assigned and valid.</summary>
    public bool IsValid => Index != uint.MaxValue;
}
