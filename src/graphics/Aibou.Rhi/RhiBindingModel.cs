namespace Aibou.Rhi;

/// <summary>
/// Identifies the resource binding layout used by a graphics pipeline on backends with explicit bind-group layouts.
/// </summary>
public enum RhiBindingModel : byte
{
    /// <summary>
    /// Infers the binding model from the pipeline vertex layout.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Uses the main 3D scene binding layout (per-draw constants, frame constants, bone palettes, material texture, and lighting group).
    /// </summary>
    Main = 1,

    /// <summary>
    /// Uses the post-process and UI binding layout (root constants and a single sampled texture).
    /// </summary>
    Post = 2,

    /// <summary>
    /// Uses the fullscreen lighting binding layout (root constants, lighting constants, up to four sampled textures, and point/linear samplers).
    /// </summary>
    Fullscreen = 3
}
