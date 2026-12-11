namespace Aibou.Shaders;

/// <summary>
/// Describes a single WGSL bind-group resource entry emitted by the Aibou shader generator.
/// </summary>
/// <param name="Group">The zero-based WGSL bind-group index.</param>
/// <param name="Binding">The zero-based binding index within the bind group.</param>
/// <param name="Kind">The resource kind.</param>
/// <param name="SampleType">The texture sample type when <paramref name="Kind"/> is a texture; otherwise <see cref="ShaderBindingSampleType.None"/>.</param>
/// <param name="Visibility">The shader stages that access this binding.</param>
/// <param name="SamplerType">The sampler type when <paramref name="Kind"/> is a sampler; otherwise <see cref="ShaderBindingSamplerType.None"/>.</param>
/// <param name="HasDynamicOffset">Whether this buffer binding uses dynamic offsets.</param>
public readonly record struct ShaderBindingEntry(
    uint Group,
    uint Binding,
    ShaderBindingKind Kind,
    ShaderBindingSampleType SampleType = ShaderBindingSampleType.None,
    ShaderBindingVisibility Visibility = ShaderBindingVisibility.AllGraphics,
    ShaderBindingSamplerType SamplerType = ShaderBindingSamplerType.None,
    bool HasDynamicOffset = false);
