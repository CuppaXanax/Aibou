namespace Aibou.Rendering.Shaders.Graph;

/// <summary>
/// Specifies the data type carried by a <see cref="ShaderPort"/>.
/// </summary>
/// <remarks>
/// The numeric value of the floating-point members equals their component count.
/// </remarks>
public enum ShaderValueType : byte
{
    /// <summary>
    /// No value. Used by <see cref="ShaderNodeKind.OutputSurface"/>.
    /// </summary>
    Void = 0,

    /// <summary>
    /// A 32-bit floating-point scalar.
    /// </summary>
    Float = 1,

    /// <summary>
    /// A two-component 32-bit floating-point vector.
    /// </summary>
    Float2 = 2,

    /// <summary>
    /// A three-component 32-bit floating-point vector.
    /// </summary>
    Float3 = 3,

    /// <summary>
    /// A four-component 32-bit floating-point vector.
    /// </summary>
    Float4 = 4,

    /// <summary>
    /// A two-dimensional texture bound to one of the material texture slots.
    /// </summary>
    Texture2D = 5,

    /// <summary>
    /// A sampler state. Material textures are sampled with the shared linear wrap sampler.
    /// </summary>
    Sampler = 6
}
