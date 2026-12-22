using System.Diagnostics.CodeAnalysis;

namespace Aibou.Shaders;

/// <summary>
/// Marks a static partial class as an Aibou shader whose methods are translated to supported shading languages at compile time.
/// </summary>
/// <remarks>
/// <para>
/// The Aibou shader generator starts at every method marked with <see cref="ShaderEntryAttribute"/> and translates the
/// methods, structures, constants, and resources they reference. Members that are not reachable from an entry point are not
/// emitted. The generator adds a <c>public const string Hlsl</c> field and a <c>Wgsl</c> field when the shader's required
/// features are supported by WGSL, as well as a <c>GeneratedShaderModule Module</c> property to the class. The module
/// exposes its versioned descriptor through <see cref="GeneratedShaderModule.Contract"/>.
/// </para>
/// <para>
/// Apply <see cref="ShaderAssetIdAttribute"/> to retain an explicit stable identity across logical renames. When omitted,
/// the generator derives deterministic identities from logical shader and member names.
/// </para>
/// <para>
/// The class must be declared <see langword="static"/> and <see langword="partial"/>. Shader code may only use blittable value
/// types from <c>Aibou.Shaders</c>, primitive numeric types, structures declared in source, and the members of
/// <see cref="ShaderMath"/>, <see cref="ShaderDefines"/>, and <see cref="GpuInterlocked"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [AibouShader("AibouUi", LogicalPath = "Passes/UiOverlay")]
/// internal static partial class UiOverlayShader
/// {
///     [ShaderEntry(ShaderStageKind.Pixel)]
///     public static Float4 UiPS(VSOut input) => input.Color;
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
[SuppressMessage("Design", "CA1019:Define accessors for attribute arguments", Justification = "Name intentionally supports both positional and named attribute syntax.")]
public sealed class AibouShaderAttribute : Attribute
{
    /// <summary>
    /// Initializes a shader using its class name as its logical name.
    /// </summary>
    public AibouShaderAttribute() { }

    /// <summary>
    /// Initializes a shader with the specified logical name.
    /// </summary>
    /// <param name="name">The shader name.</param>
    public AibouShaderAttribute(string name) => Name = name;

    /// <summary>
    /// Gets or sets the logical name of the shader module.
    /// </summary>
    /// <value>The module name used to look up the shader at run time. The default is the name of the class.</value>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets semantic shader capabilities required by this shader.
    /// </summary>
    /// <value>A bitwise combination of <see cref="ShaderFeature"/> values. Requirements are also inferred from shader usage.</value>
    public ShaderFeature RequiredFeatures { get; set; }

    /// <summary>
    /// Gets or sets the backend-independent virtual path, without a language prefix or extension.
    /// </summary>
    /// <value>For example, <c>Passes/UiOverlay</c>. Defaults to <see cref="Name"/>.</value>
    public string? LogicalPath { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the shader is a template that is completed by the Aibou shader preprocessor.
    /// </summary>
    /// <value>
    /// <see langword="true"/> if the generated source is a preprocessor template; otherwise, <see langword="false"/>. The default is
    /// <see langword="false"/>.
    /// </value>
    /// <remarks>
    /// <para>
    /// A template is not self-contained. Instead of copying the members of <see cref="ShaderModuleAttribute"/> source modules, it
    /// emits <c>#include</c> directives for them, followed by the directives declared with <see cref="ShaderIncludeAttribute"/>.
    /// <see cref="ShaderDefines.IsDefined(string)"/> and <see cref="IfDefinedAttribute"/> become <c>#ifdef</c> blocks in both HLSL
    /// and WGSL, so a single template yields every shader permutation at run time.
    /// </para>
    /// <para>
    /// Templates are published to shader source providers under paths derived from <see cref="LogicalPath"/> but are not listed
    /// in the generated module registry, because they cannot be compiled without the preprocessor.
    /// </para>
    /// </remarks>
    public bool Template { get; set; }
}
