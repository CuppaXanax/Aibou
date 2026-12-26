using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Immutable configuration for creating a graphics pipeline, including shaders, vertex input, attachments, fixed-function state, and bindings.</summary>
public sealed record RhiGraphicsPipelineDesc
{
    /// <summary>Gets the linked resource contract, or null for a low-level pipeline.</summary>
    public RhiShaderLayout? ShaderLayout { get; init; }
    /// <summary>Gets or sets the vertex shader bytecode.</summary>
    public required ReadOnlyMemory<byte> VertexShaderBytecode { get; init; }
    /// <summary>Gets or sets the pixel shader bytecode.</summary>
    public required ReadOnlyMemory<byte> PixelShaderBytecode { get; init; }
    /// <summary>Gets or sets the vertex layout.</summary>
    public RhiVertexElement[] VertexLayout { get; init; } = [];
    /// <summary>Gets or sets the vertex stride bytes.</summary>
    public uint VertexStrideBytes { get; init; }
    /// <summary>Gets or sets the color target formats.</summary>
    public RhiFormat[] ColorTargetFormats { get; init; } = [RhiFormat.R8G8B8A8_UNorm];
    /// <summary>Gets or sets the depth target format.</summary>
    public RhiFormat DepthTargetFormat { get; init; } = RhiFormat.D32_Float;
    /// <summary>Gets or sets the sample count of all color and depth attachments.</summary>
    public uint SampleCount { get; init; } = 1;
    /// <summary>Gets or sets the cull mode.</summary>
    public RhiCullMode CullMode { get; init; } = RhiCullMode.Back;
    /// <summary>Gets or sets the blend mode.</summary>
    public RhiBlendMode BlendMode { get; init; } = RhiBlendMode.Opaque;
    /// <summary>Gets or sets the blend state.</summary>
    public RhiBlendDesc? BlendState { get; init; }
    /// <summary>Gets or sets the target blends.</summary>
    public RhiBlendDesc[]? TargetBlends { get; init; }
    /// <summary>Gets or sets the depth mode.</summary>
    public RhiDepthMode DepthMode { get; init; } = RhiDepthMode.ReadWriteLessEqual;
    /// <summary>Gets or sets the stencil.</summary>
    public RhiStencilDesc Stencil { get; init; } = RhiStencilDesc.Disabled;
    /// <summary>Gets or sets the color write enabled.</summary>
    public bool ColorWriteEnabled { get; init; } = true;
    /// <summary>Gets or sets the topology.</summary>
    public RhiPrimitiveTopology Topology { get; init; } = RhiPrimitiveTopology.TriangleList;
    /// <summary>Number of 32-bit values reserved for root constants.</summary>
    public uint RootConstant32BitCount { get; init; } = 32;
    /// <summary>Gets or sets the binding model.</summary>
    public RhiBindingModel BindingModel { get; init; } = RhiBindingModel.Auto;
    /// <summary>Gets or sets the bindings.</summary>
    public RhiBindGroupLayoutEntry[]? Bindings { get; init; }
    /// <summary>Gets or sets the vertex entry point.</summary>
    public string VertexEntryPoint { get; init; } = "MainVS";
    /// <summary>Gets or sets the pixel entry point.</summary>
    public string PixelEntryPoint { get; init; } = "MainPS";
    /// <summary>Gets or sets the debug name.</summary>
    public string? DebugName { get; init; }
}
