using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents an opaque RHI GPU buffer handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RhiBufferHandle(uint Value)
{
    /// <summary>Gets a value indicating whether this handle refers to a valid buffer.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RhiBufferHandle Invalid => default;
}
