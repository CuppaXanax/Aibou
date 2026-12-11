namespace Aibou.Rhi;

/// <summary>
/// Describes the expected sample type for a texture binding in an explicit bind-group layout.
/// </summary>
public enum RhiBindingSampleType : byte
{
    /// <summary>
    /// Not applicable (non-texture resource).
    /// </summary>
    None = 0,

    /// <summary>
    /// Filterable floating-point texture.
    /// </summary>
    Float = 1,

    /// <summary>
    /// Unfilterable floating-point texture.
    /// </summary>
    UnfilterableFloat = 2,

    /// <summary>
    /// Depth texture.
    /// </summary>
    Depth = 3,

    /// <summary>
    /// Signed integer texture.
    /// </summary>
    Sint = 4,

    /// <summary>
    /// Unsigned integer texture.
    /// </summary>
    Uint = 5
}
