namespace Aibou.RHI.D3D12;

internal readonly record struct ShaderBindingEntry(
    uint Group,
    uint Binding,
    uint RootParameter,
    uint ByteSize,
    ShaderBindingParameterKind ParameterKind,
    RHIBindingKind Kind,
    RHIBindingSampleType SampleType,
    RHIBindingSamplerType SamplerType);
