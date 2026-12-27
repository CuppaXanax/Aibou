using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Represents an opaque RHI ray-tracing acceleration structure handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RHIAccelerationStructureHandle(uint Value)
{
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the resource remains allocated on a device.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RHIAccelerationStructureHandle Invalid => default;
}
