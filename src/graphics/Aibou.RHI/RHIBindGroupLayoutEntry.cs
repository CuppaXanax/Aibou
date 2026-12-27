namespace Aibou.RHI;

/// <summary>
/// Describes a single resource binding within a shader-derived bind-group layout manifest.
/// </summary>
/// <param name="Group">The bind group index.</param>
/// <param name="Binding">The binding index within the bind group.</param>
/// <param name="Kind">The kind of GPU resource bound at this slot.</param>
/// <param name="SampleType">The texture sample type, or <see cref="RHIBindingSampleType.None"/> for non-texture resources.</param>
/// <param name="Visibility">The shader stages that access this binding.</param>
/// <param name="HasDynamicOffset">Whether the buffer binding uses dynamic offsets.</param>
/// <param name="SamplerType">The sampler type, or <see cref="RHIBindingSamplerType.None"/> for non-sampler resources.</param>
public readonly record struct RHIBindGroupLayoutEntry(
    uint Group,
    uint Binding,
    RHIBindingKind Kind,
    RHIBindingSampleType SampleType = RHIBindingSampleType.None,
    RHIBindingVisibility Visibility = RHIBindingVisibility.AllGraphics,
    bool HasDynamicOffset = false,
    RHIBindingSamplerType SamplerType = RHIBindingSamplerType.None);
