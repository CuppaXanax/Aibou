namespace Aibou.Shaders;

/// <summary>
/// Specifies the pipeline stage of a shader entry point.
/// </summary>
/// <remarks>
/// <see cref="Mesh"/> and <see cref="Amplification"/> are only available in HLSL; the generator reports <c>AIBOU010</c> when an
/// entry point for one of these stages is part of a shader that targets WGSL.
/// </remarks>
public enum ShaderStageKind
{
    /// <summary>
    /// A vertex shader. Translated to an HLSL vertex entry point and a WGSL <c>@vertex</c> function.
    /// </summary>
    Vertex = 0,

    /// <summary>
    /// A pixel (fragment) shader. Translated to an HLSL pixel entry point and a WGSL <c>@fragment</c> function.
    /// </summary>
    Pixel = 1,

    /// <summary>
    /// A compute shader. Translated to an HLSL <c>[numthreads]</c> entry point and a WGSL <c>@compute</c> function.
    /// </summary>
    Compute = 2,

    /// <summary>
    /// A mesh shader. HLSL only.
    /// </summary>
    Mesh = 3,

    /// <summary>
    /// An amplification (task) shader. HLSL only.
    /// </summary>
    Amplification = 4,
}
