using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Represents an opaque RHI GPU buffer handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RHIBufferHandle(uint Value)
{
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the buffer remains allocated on a device.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RHIBufferHandle Invalid => default;
}
