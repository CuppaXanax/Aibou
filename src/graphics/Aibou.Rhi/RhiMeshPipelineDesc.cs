namespace Aibou.Rhi;

/// <summary>
/// Describes a mesh-shader graphics pipeline state object composed of an optional amplification shader, a required mesh shader, and an optional pixel shader.
/// </summary>
public sealed record RhiMeshPipelineDesc
{
    /// <summary>Gets the linked resource contract, or null for a low-level pipeline.</summary>
    public RhiShaderLayout? ShaderLayout { get; init; }
    /// <summary>
    /// Optional compiled amplification shader bytecode (<c>as_6_5</c> or higher).
    /// </summary>
    public ReadOnlyMemory<byte> AmplificationShaderBytecode { get; init; }

    /// <summary>
    /// Compiled mesh shader bytecode (<c>ms_6_5</c> or higher).
    /// </summary>
    public required ReadOnlyMemory<byte> MeshShaderBytecode { get; init; }

    /// <summary>
    /// Optional compiled pixel shader bytecode.
    /// </summary>
    public ReadOnlyMemory<byte> PixelShaderBytecode { get; init; }

    /// <summary>
    /// Render target color attachment formats.
    /// </summary>
    public RhiFormat[] ColorTargetFormats { get; init; } = [RhiFormat.R8G8B8A8_UNorm];

    /// <summary>
    /// Depth-stencil attachment format.
    /// </summary>
    public RhiFormat DepthTargetFormat { get; init; } = RhiFormat.D24_UNorm_S8_UInt;

    /// <summary>
    /// Triangle face culling mode.
    /// </summary>
    public RhiCullMode CullMode { get; init; } = RhiCullMode.Back;

    /// <summary>
    /// Color attachment blend mode.
    /// </summary>
    public RhiBlendMode BlendMode { get; init; } = RhiBlendMode.Opaque;

    /// <summary>
    /// Optional explicit blend descriptor applied to all color targets when <see cref="TargetBlends"/> is not specified.
    /// </summary>
    public RhiBlendDesc? BlendState { get; init; }

    /// <summary>
    /// Optional per-target blend descriptors enabling independent blend state across multiple render targets.
    /// </summary>
    public RhiBlendDesc[]? TargetBlends { get; init; }

    /// <summary>
    /// Depth test and write mode.
    /// </summary>
    public RhiDepthMode DepthMode { get; init; } = RhiDepthMode.ReadWriteLessEqual;

    /// <summary>
    /// Stencil test and write configuration.
    /// </summary>
    public RhiStencilDesc Stencil { get; init; } = RhiStencilDesc.Disabled;

    /// <summary>
    /// Indicates whether color writes are enabled on bound render targets.
    /// </summary>
    public bool ColorWriteEnabled { get; init; } = true;

    /// <summary>
    /// Entry-point function name for the mesh shader stage.
    /// </summary>
    public string MeshEntryPoint { get; init; } = "MainMS";

    /// <summary>
    /// Entry-point function name for the amplification shader stage.
    /// </summary>
    public string AmplificationEntryPoint { get; init; } = "MainAS";

    /// <summary>
    /// Entry-point function name for the pixel shader stage.
    /// </summary>
    public string PixelEntryPoint { get; init; } = "MainPS";

    /// <summary>
    /// Optional debug label for GPU diagnostics.
    /// </summary>
    public string? DebugName { get; init; }
}
