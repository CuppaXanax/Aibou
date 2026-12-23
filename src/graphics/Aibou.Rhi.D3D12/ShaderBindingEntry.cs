namespace Aibou.Rhi.D3D12;

internal readonly record struct ShaderBindingEntry(
    uint Group,
    uint Binding,
    uint RootParameter,
    uint ByteSize,
    ShaderBindingParameterKind ParameterKind,
    RhiBindingKind Kind,
    RhiBindingSampleType SampleType,
    RhiBindingSamplerType SamplerType);
