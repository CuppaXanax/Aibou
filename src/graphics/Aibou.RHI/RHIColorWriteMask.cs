namespace Aibou.RHI;

/// <summary>
/// Identifies which RGBA color channels are written to a render target during output merger blending.
/// </summary>
[Flags]
public enum RHIColorWriteMask : byte
{
    /// <summary>
    /// Disables all color channel writes.
    /// </summary>
    None = 0,

    /// <summary>
    /// Enables writes to the red channel.
    /// </summary>
    Red = 1 << 0,

    /// <summary>
    /// Enables writes to the green channel.
    /// </summary>
    Green = 1 << 1,

    /// <summary>
    /// Enables writes to the blue channel.
    /// </summary>
    Blue = 1 << 2,

    /// <summary>
    /// Enables writes to the alpha channel.
    /// </summary>
    Alpha = 1 << 3,

    /// <summary>
    /// Enables writes to all RGBA channels.
    /// </summary>
    All = Red | Green | Blue | Alpha
}
