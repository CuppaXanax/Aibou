namespace Aibou.Shaders;

/// <summary>
/// Specifies the backend-agnostic logical resource binding of a shader constant buffer, texture, buffer, or sampler.
/// </summary>
/// <remarks>
/// <para>
/// A single <see cref="ShaderBindingAttribute"/> declares both the logical resource group and slot used by explicit-slot
/// backends (such as WGSL <c>@group(Group) @binding(Slot)</c>) and the linear register mapping used by register-based backends
/// (such as HLSL <c>register(classN, spaceM)</c>).
/// </para>
/// <para>
/// When <see cref="BindlessIndexField"/> is specified on a texture or read-only structured buffer field, bindless-capable
/// backends automatically lower accesses of that field to an auto-declared bindless descriptor table indexed by the specified
/// constant-buffer expression, while explicit-slot backends bind the resource directly at <c>(Group, Slot)</c>.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class ShaderBindingAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShaderBindingAttribute"/> class.
    /// </summary>
    /// <param name="group">The logical resource group (set) index.</param>
    /// <param name="slot">The logical binding slot within <paramref name="group"/>.</param>
    public ShaderBindingAttribute(int group, int slot)
    {
        Group = group;
        Slot = slot;
    }

    /// <summary>
    /// Gets the logical resource group (set) index.
    /// </summary>
    /// <value>The zero-based logical resource group index.</value>
    public int Group { get; }

    /// <summary>
    /// Gets the logical binding slot within <see cref="Group"/>.
    /// </summary>
    /// <value>The zero-based binding slot index.</value>
    public int Slot { get; }

    /// <summary>
    /// Gets or sets an optional explicit linear register index for register-based backends.
    /// </summary>
    /// <value>The explicit register index, or <c>-1</c> to derive the register from <see cref="Slot"/>. The default is <c>-1</c>.</value>
    public int Register { get; set; } = -1;

    /// <summary>
    /// Gets or sets the logical register space for register-based backends.
    /// </summary>
    /// <value>The register space index. The default is <c>0</c>.</value>
    public int Space { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this buffer binding supports dynamic offsets.
    /// </summary>
    /// <value><see langword="true"/> when the buffer binding uses dynamic offsets; otherwise, <see langword="false"/>.</value>
    public bool DynamicOffset { get; set; }

    /// <summary>
    /// Gets or sets an explicit sampler type for sampler bindings.
    /// </summary>
    /// <value>The <see cref="ShaderBindingSamplerType"/> for this sampler binding. The default is <see cref="ShaderBindingSamplerType.Filtering"/>.</value>
    public ShaderBindingSamplerType SamplerType { get; set; } = ShaderBindingSamplerType.Filtering;

    /// <summary>
    /// Gets or sets an explicit texture sample type for texture bindings.
    /// </summary>
    /// <value>The <see cref="ShaderBindingSampleType"/> for this texture binding. The default is <see cref="ShaderBindingSampleType.Float"/>.</value>
    public ShaderBindingSampleType SampleType { get; set; } = ShaderBindingSampleType.Float;

    /// <summary>
    /// Gets or sets the constant-buffer field or expression that supplies the bindless descriptor index on bindless backends.
    /// </summary>
    /// <value>
    /// A constant-buffer member path or expression (for example, <c>"Constants.SourceTextureIndex"</c> or <c>"drawConst.BaseTex"</c>),
    /// or <see langword="null"/> when the resource is bound directly.
    /// </value>
    public string? BindlessIndexField { get; set; }
}
