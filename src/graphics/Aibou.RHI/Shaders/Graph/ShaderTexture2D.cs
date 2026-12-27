namespace Aibou.RHI.Shaders.Graph;

/// <summary>
/// Marker type used as the type argument of <see cref="Expr{T}"/> for two-dimensional material texture parameters in shader graphs.
/// </summary>
/// <remarks>
/// This graph-expression marker is not a resource handle and is separate from the <c>GpuTexture2D&lt;T&gt;</c> shader declaration
/// type. Graph textures refer to material texture slots and are sampled by <see cref="ShaderGraphBuilder"/>.
/// </remarks>
public readonly struct ShaderTexture2D;
