namespace Aibou.Rhi;

/// <summary>
/// Identifies which shader stages can access a bind-group layout entry.
/// </summary>
[Flags]
public enum RhiBindingVisibility : byte
{
    /// <summary>
    /// Not visible to any shader stage.
    /// </summary>
    None = 0,

    /// <summary>
    /// Visible to the vertex shader stage.
    /// </summary>
    Vertex = 1 << 0,

    /// <summary>
    /// Visible to the fragment (pixel) shader stage.
    /// </summary>
    Fragment = 1 << 1,

    /// <summary>
    /// Visible to the compute shader stage.
    /// </summary>
    Compute = 1 << 2,

    /// <summary>
    /// Visible to both vertex and fragment shader stages.
    /// </summary>
    AllGraphics = Vertex | Fragment,

    /// <summary>
    /// Visible to vertex, fragment, and compute shader stages.
    /// </summary>
    All = Vertex | Fragment | Compute
}
