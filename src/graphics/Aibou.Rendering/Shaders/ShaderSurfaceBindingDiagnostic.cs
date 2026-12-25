using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

/// <summary>One named contract resource and its logical and backend binding coordinates.</summary>
public sealed record ShaderSurfaceBindingDiagnostic(
    string AssetId,
    string Name,
    ShaderResourceKind Kind,
    ShaderResourceAccess Access,
    string Type,
    uint Group,
    uint Binding,
    uint Register,
    uint Space,
    ShaderContractStageMask Visibility,
    int ArrayLength,
    string? Format,
    ShaderResourceSampleType SampleType,
    ShaderResourceSamplerType SamplerType,
    uint ByteSize,
    bool HasDynamicOffset,
    bool IsRendererOwned = false,
    uint? RuntimeBindingSlot = null,
    bool? IsBound = null);
