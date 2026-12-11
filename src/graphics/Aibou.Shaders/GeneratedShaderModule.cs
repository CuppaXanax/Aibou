namespace Aibou.Shaders;

/// <summary>
/// Describes a shader module produced by the Aibou shader generator from a class marked with <see cref="AibouShaderAttribute"/>.
/// </summary>
/// <remarks>
/// Every generated shader class exposes an instance of this type through its <c>Module</c> property. The generated
/// <c>Aibou.Shaders.Generated.GeneratedShaderRegistry</c> class lists the modules of an assembly.
/// </remarks>
public sealed class GeneratedShaderModule
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GeneratedShaderModule"/> class.
    /// </summary>
    /// <param name="name">The logical module name.</param>
    /// <param name="targets">The languages that were generated.</param>
    /// <param name="hlsl">The generated HLSL source, or <see langword="null"/> if HLSL was not targeted.</param>
    /// <param name="wgsl">The generated WGSL source, or <see langword="null"/> if WGSL was not targeted.</param>
    /// <param name="hlslPath">The logical HLSL path, or <see langword="null"/>.</param>
    /// <param name="wgslPath">The logical WGSL path, or <see langword="null"/>.</param>
    /// <param name="minimumHlslShaderModel">The minimum HLSL shader model, such as <c>6_0</c> or <c>6_6</c>.</param>
    /// <param name="entries">The entry points of the module.</param>
    /// <param name="bindings">The WGSL bind-group resource manifest of the module, or <see langword="null"/> if none were declared.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/>, <paramref name="minimumHlslShaderModel"/>, or <paramref name="entries"/> is <see langword="null"/>.</exception>
    public GeneratedShaderModule(
        string name,
        ShaderTargets targets,
        string? hlsl,
        string? wgsl,
        string? hlslPath,
        string? wgslPath,
        string minimumHlslShaderModel,
        IReadOnlyList<GeneratedShaderEntry> entries,
        IReadOnlyList<ShaderBindingEntry>? bindings = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(minimumHlslShaderModel);
        ArgumentNullException.ThrowIfNull(entries);
        Name = name;
        Targets = targets;
        Hlsl = hlsl;
        Wgsl = wgsl;
        HlslPath = hlslPath;
        WgslPath = wgslPath;
        MinimumHlslShaderModel = minimumHlslShaderModel;
        Entries = entries;
        Bindings = bindings ?? Array.Empty<ShaderBindingEntry>();
    }

    /// <summary>
    /// Gets the logical module name.
    /// </summary>
    /// <value>The value of <see cref="AibouShaderAttribute.Name"/>, or the class name.</value>
    public string Name { get; }

    /// <summary>
    /// Gets the languages that were generated.
    /// </summary>
    /// <value>A bitwise combination of <see cref="ShaderTargets"/> values.</value>
    public ShaderTargets Targets { get; }

    /// <summary>
    /// Gets the generated HLSL source.
    /// </summary>
    /// <value>The HLSL source, or <see langword="null"/> if HLSL was not targeted.</value>
    public string? Hlsl { get; }

    /// <summary>
    /// Gets the generated WGSL source.
    /// </summary>
    /// <value>The WGSL source, or <see langword="null"/> if WGSL was not targeted.</value>
    public string? Wgsl { get; }

    /// <summary>
    /// Gets the logical path of the HLSL source.
    /// </summary>
    /// <value>The value of <see cref="AibouShaderAttribute.HlslPath"/>, or <see langword="null"/>.</value>
    public string? HlslPath { get; }

    /// <summary>
    /// Gets the logical path of the WGSL source.
    /// </summary>
    /// <value>The value of <see cref="AibouShaderAttribute.WgslPath"/>, or <see langword="null"/>.</value>
    public string? WgslPath { get; }

    /// <summary>
    /// Gets the minimum HLSL shader model required by the generated HLSL.
    /// </summary>
    /// <value><c>6_6</c> when the shader uses 64-bit integers or atomics; otherwise, <c>6_0</c>.</value>
    public string MinimumHlslShaderModel { get; }

    /// <summary>
    /// Gets the entry points of the module.
    /// </summary>
    /// <value>A read-only list of entry point descriptions, in declaration order.</value>
    public IReadOnlyList<GeneratedShaderEntry> Entries { get; }

    /// <summary>
    /// Gets the WGSL bind-group resource manifest declared by <see cref="WgslBindingAttribute"/> attributes in this module.
    /// </summary>
    /// <value>A read-only list of resource binding entries, ordered by group and binding index.</value>
    public IReadOnlyList<ShaderBindingEntry> Bindings { get; }

    /// <summary>
    /// Finds an entry point by name.
    /// </summary>
    /// <param name="name">The entry point name.</param>
    /// <returns>The matching entry point, or <see langword="null"/> if none exists.</returns>
    public GeneratedShaderEntry? FindEntry(string name)
    {
        foreach (var entry in Entries)
        {
            if (string.Equals(entry.Name, name, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }
}
