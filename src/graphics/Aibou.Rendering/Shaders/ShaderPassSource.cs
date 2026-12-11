using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Describes the HLSL and WGSL entry points and source paths for a single pass of a <see cref="ShaderAsset"/>.
/// </summary>
public sealed record ShaderPassSource
{
    /// <summary>
    /// Gets the logical path of the HLSL pass file resolved through <see cref="IShaderSourceProvider"/>.
    /// </summary>
    public required string HlslPath { get; init; }

    /// <summary>
    /// Gets the logical path of the WGSL pass file resolved through <see cref="IShaderSourceProvider"/>.
    /// </summary>
    public required string WgslPath { get; init; }

    /// <summary>
    /// Gets the vertex shader entry point name for traditional graphics pipelines.
    /// </summary>
    public string VertexEntryPoint { get; init; } = "MainVS";

    /// <summary>
    /// Gets the pixel/fragment shader entry point name, or empty for depth-only passes.
    /// </summary>
    public string PixelEntryPoint { get; init; } = "MainPS";

    /// <summary>
    /// Gets the mesh shader entry point name for mesh-shader pipelines.
    /// </summary>
    public string MeshEntryPoint { get; init; } = "MainMS";

    /// <summary>
    /// Gets the optional amplification shader entry point name for mesh-shader pipelines.
    /// </summary>
    public string? AmplificationEntryPoint { get; init; }

    /// <summary>
    /// Gets the pipeline kind produced by this pass.
    /// </summary>
    public RhiPipelineKind PipelineKind { get; init; } = RhiPipelineKind.Graphics;
}
