using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public sealed record RhiGraphicsPipelineDesc
{
    public required ReadOnlyMemory<byte> VertexShaderBytecode { get; init; }
    public required ReadOnlyMemory<byte> PixelShaderBytecode { get; init; }
    public RhiVertexElement[] VertexLayout { get; init; } = [];
    public uint VertexStrideBytes { get; init; }
    public RhiFormat[] ColorTargetFormats { get; init; } = [RhiFormat.R8G8B8A8_UNorm];
    public RhiFormat DepthTargetFormat { get; init; } = RhiFormat.D32_Float;
    public RhiCullMode CullMode { get; init; } = RhiCullMode.Back;
    public RhiBlendMode BlendMode { get; init; } = RhiBlendMode.Opaque;
    public RhiBlendDesc? BlendState { get; init; }
    public RhiBlendDesc[]? TargetBlends { get; init; }
    public RhiDepthMode DepthMode { get; init; } = RhiDepthMode.ReadWriteLessEqual;
    public RhiStencilDesc Stencil { get; init; } = RhiStencilDesc.Disabled;
    public bool ColorWriteEnabled { get; init; } = true;
    public RhiPrimitiveTopology Topology { get; init; } = RhiPrimitiveTopology.TriangleList;
    public uint RootConstant32BitCount { get; init; } = 32;
    public RhiBindingModel BindingModel { get; init; } = RhiBindingModel.Auto;
    public RhiBindGroupLayoutEntry[]? Bindings { get; init; }
    public string VertexEntryPoint { get; init; } = "MainVS";
    public string PixelEntryPoint { get; init; } = "MainPS";
    public string? DebugName { get; init; }
}
