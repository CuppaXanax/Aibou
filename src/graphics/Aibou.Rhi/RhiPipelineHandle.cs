using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents an opaque RHI graphics or compute pipeline state handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RhiPipelineHandle(uint Value)
{
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the pipeline remains allocated on a device.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RhiPipelineHandle Invalid => default;
}
