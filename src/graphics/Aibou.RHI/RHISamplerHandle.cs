using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Represents an opaque RHI texture sampler handle.</summary>
/// <param name="Value">The underlying non-zero handle identifier.</param>
public readonly record struct RHISamplerHandle(uint Value)
{
    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the sampler remains allocated on a device.</summary>
    public bool IsValid => Value != 0;

    /// <summary>Gets the invalid sentinel handle.</summary>
    public static RHISamplerHandle Invalid => default;
}
