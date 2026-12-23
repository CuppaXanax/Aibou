using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Describes the source path and entry points for a single pass of a <see cref="ShaderAsset"/>.
/// </summary>
public sealed record ShaderPassSource
{
    /// <summary>
    /// Gets the language-neutral path of the pass, without a language directory or file extension.
    /// </summary>
    public required string LogicalPath { get; init; }

    /// <summary>
    /// Gets the shader capabilities required by this pass.
    /// </summary>
    public ShaderFeature RequiredFeatures { get; init; }

    /// <summary>
    /// Determines whether the pass's required shader features are supported by <paramref name="target"/>.
    /// </summary>
    public bool Supports(RhiShaderTarget target) =>
        Aibou.Shaders.ShaderEntryCompiler.SupportsFeatures(target, RequiredFeatures);

    /// <summary>
    /// Resolves the language-neutral pass path for <paramref name="target"/>.
    /// </summary>
    /// <exception cref="NotSupportedException">The pass has no implementation for the requested shader language.</exception>
    public string ResolvePath(RhiShaderTarget target)
    {
        if (!Supports(target))
        {
            throw new NotSupportedException($"Shader pass '{LogicalPath}' does not support target language '{target.Language}'.");
        }

        return ShaderSourcePathResolver.Resolve(LogicalPath, target);
    }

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

    internal ShaderProgramKeyMetadata? ProgramKeyMetadata { get; init; }
}
