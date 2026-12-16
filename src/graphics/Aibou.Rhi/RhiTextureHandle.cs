using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents an opaque RHI GPU texture handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RhiTextureHandle(uint Value)
{
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the texture remains allocated on a device.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RhiTextureHandle Invalid => default;
}
