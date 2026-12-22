namespace Aibou.Shaders;

/// <summary>
/// Identifies optional shader capabilities required by generated shader code.
/// </summary>
[Flags]
public enum ShaderFeature : uint
{
    /// <summary>
    /// No optional shader capabilities are required.
    /// </summary>
    None = 0u,

    /// <summary>
    /// Requires 64-bit integer shader operations.
    /// </summary>
    Int64 = 1u << 0,

    /// <summary>
    /// Requires ray tracing shader operations.
    /// </summary>
    RayTracing = 1u << 1,

    /// <summary>
    /// Requires mesh or amplification shader stages.
    /// </summary>
    MeshShaders = 1u << 2,

    /// <summary>
    /// Requires dynamically indexed bindless resource arrays.
    /// </summary>
    BindlessResources = 1u << 3,

    /// <summary>
    /// Requires wave-level shader operations.
    /// </summary>
    WaveOperations = 1u << 4,
}
