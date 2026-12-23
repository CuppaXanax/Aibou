namespace Aibou.Shaders;

/// <summary>
/// Marks a static method of an Aibou shader as a pipeline entry point.
/// </summary>
/// <remarks>
/// The method name becomes the entry point name in both HLSL and WGSL. Compute entry points must also be marked with
/// <see cref="NumThreadsAttribute"/>. Use <see cref="ShaderAssetIdAttribute"/> to provide a rename-stable entry identity;
/// otherwise, the generator derives one from the logical shader and entry names.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ShaderEntryAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShaderEntryAttribute"/> class.
    /// </summary>
    /// <param name="stage">The pipeline stage of the entry point.</param>
    public ShaderEntryAttribute(ShaderStageKind stage)
    {
        Stage = stage;
    }

    /// <summary>
    /// Gets the pipeline stage of the entry point.
    /// </summary>
    /// <value>One of the <see cref="ShaderStageKind"/> values.</value>
    public ShaderStageKind Stage { get; }

    /// <summary>
    /// Gets or sets the name of a less-capable entry implementation to try when this entry's requirements are unavailable.
    /// </summary>
    /// <remarks>
    /// Fallbacks are explicit, stage-compatible links between entries and may form a chain. No implicit fallback is used.
    /// </remarks>
    public string? FallbackEntry { get; set; }
}
