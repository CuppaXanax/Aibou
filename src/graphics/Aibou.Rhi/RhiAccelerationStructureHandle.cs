using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents an opaque RHI ray-tracing acceleration structure handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RhiAccelerationStructureHandle(uint Value)
{
    /// <summary>Gets a value indicating whether this handle refers to a valid resource.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RhiAccelerationStructureHandle Invalid => default;
}
