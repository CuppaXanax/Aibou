namespace Aibou.Rhi;

/// <summary>
/// Identifies the execution stage class of a compiled GPU pipeline state object.
/// </summary>
public enum RhiPipelineKind : byte
{
    /// <summary>
    /// Traditional vertex and pixel graphics pipeline.
    /// </summary>
    Graphics = 0,

    /// <summary>
    /// General-purpose compute pipeline.
    /// </summary>
    Compute = 1,

    /// <summary>
    /// Mesh shader (optional amplification, mesh, and pixel) graphics pipeline.
    /// </summary>
    Mesh = 2
}
