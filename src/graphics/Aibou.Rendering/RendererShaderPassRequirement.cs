using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>A renderer-owned material pipeline requirement.</summary>
public readonly struct RendererShaderPassRequirement
{
    /// <summary>Gets the required material shader pass.</summary>
    public ShaderPassId Pass { get; }
    /// <summary>Gets the pipeline target-layout identifier.</summary>
    public byte TargetLayoutId { get; }
    /// <summary>Gets the required blend mode, if the pass filters materials by blend mode.</summary>
    public RhiBlendMode? BlendMode { get; }

    /// <summary>Initializes a renderer-owned material pipeline requirement.</summary>
    /// <param name="pass">The shader pass.</param>
    /// <param name="targetLayoutId">The target-layout identifier.</param>
    /// <param name="blendMode">An optional material blend-mode filter.</param>
    public RendererShaderPassRequirement(
        ShaderPassId pass,
        byte targetLayoutId,
        RhiBlendMode? blendMode = null)
    {
        Pass = pass;
        TargetLayoutId = targetLayoutId;
        BlendMode = blendMode;
    }
}
