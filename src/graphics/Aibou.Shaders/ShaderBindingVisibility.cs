namespace Aibou.Shaders;

/// <summary>
/// Identifies the shader stages that can access a resource binding.
/// </summary>
[Flags]
public enum ShaderBindingVisibility
{
    /// <summary>No shader stages.</summary>
    None = 0,

    /// <summary>Visible to vertex shaders.</summary>
    Vertex = 1 << 0,

    /// <summary>Visible to fragment (pixel) shaders.</summary>
    Fragment = 1 << 1,

    /// <summary>Visible to compute shaders.</summary>
    Compute = 1 << 2,

    /// <summary>Visible to vertex and fragment shaders.</summary>
    AllGraphics = Vertex | Fragment,

    /// <summary>Visible to all shader stages.</summary>
    All = Vertex | Fragment | Compute,
}
