using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents an opaque RHI graphics or compute pipeline state handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RhiPipelineHandle(uint Value)
{
    /// <summary>Gets a value indicating whether this handle refers to a valid pipeline.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RhiPipelineHandle Invalid => default;
}
