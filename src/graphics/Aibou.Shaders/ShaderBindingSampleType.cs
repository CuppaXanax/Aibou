namespace Aibou.Shaders;

/// <summary>
/// Identifies the texture sample type of a shader texture binding.
/// </summary>
public enum ShaderBindingSampleType
{
    /// <summary>Not applicable (non-texture binding).</summary>
    None = 0,

    /// <summary>Filterable floating-point texture data.</summary>
    Float = 1,

    /// <summary>Unfilterable floating-point texture data.</summary>
    UnfilterableFloat = 2,

    /// <summary>Depth texture data.</summary>
    Depth = 3,

    /// <summary>Signed integer texture data.</summary>
    Sint = 4,

    /// <summary>Unsigned integer texture data.</summary>
    Uint = 5,
}
