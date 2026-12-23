namespace Aibou.Rhi.D3D12;

internal enum ShaderBindingParameterKind : byte
{
    RootConstants,
    RootConstantBuffer,
    ConstantBuffer,
    ShaderResourceBuffer,
    UnorderedAccessBuffer,
    SampledTexture,
    StorageTexture,
    StaticSampler
}
