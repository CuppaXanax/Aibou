namespace Aibou.Shaders;

/// <summary>
/// Specifies the WGSL bind group and binding index of a shader resource or constant buffer.
/// </summary>
/// <remarks>
/// The attribute is translated to <c>@group(group) @binding(binding)</c>. Resources without this attribute cannot be used in
/// WGSL output.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class WgslBindingAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="WgslBindingAttribute"/> class.
    /// </summary>
    /// <param name="group">The bind group index.</param>
    /// <param name="binding">The binding index within the bind group.</param>
    public WgslBindingAttribute(int group, int binding)
    {
        Group = group;
        Binding = binding;
    }

    /// <summary>
    /// Gets the bind group index.
    /// </summary>
    /// <value>The bind group index.</value>
    public int Group { get; }

    /// <summary>
    /// Gets the binding index within the bind group.
    /// </summary>
    /// <value>The binding index.</value>
    public int Binding { get; }

    /// <summary>
    /// Gets or sets a value indicating whether this buffer binding uses dynamic offsets in WebGPU.
    /// </summary>
    /// <value><see langword="true"/> when the bind-group layout entry requires <c>hasDynamicOffset: true</c>; otherwise <see langword="false"/>.</value>
    public bool HasDynamicOffset { get; set; }

    /// <summary>
    /// Gets or sets an explicit texture sample type override for this binding.
    /// </summary>
    /// <value>A <see cref="ShaderBindingSampleType"/> override, or <see cref="ShaderBindingSampleType.None"/> to infer from the resource type.</value>
    public ShaderBindingSampleType SampleType { get; set; } = ShaderBindingSampleType.None;

    /// <summary>
    /// Gets or sets an explicit sampler type override for this binding.
    /// </summary>
    /// <value>A <see cref="ShaderBindingSamplerType"/> override, or <see cref="ShaderBindingSamplerType.None"/> to infer from the resource type.</value>
    public ShaderBindingSamplerType SamplerType { get; set; } = ShaderBindingSamplerType.None;
}
