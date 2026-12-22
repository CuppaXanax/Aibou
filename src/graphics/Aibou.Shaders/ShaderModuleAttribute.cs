namespace Aibou.Shaders;

/// <summary>
/// Marks a static class whose structures, constants, resources, and helper methods can be shared by several Aibou shaders.
/// </summary>
/// <remarks>
/// <para>
/// By default a shader module produces no output of its own. When a class marked with <see cref="AibouShaderAttribute"/> references
/// a member of such a module, the generator translates that member into each referencing shader's selected target languages.
/// </para>
/// <para>
/// When <see cref="LogicalPath"/> is set, the module is a <em>source module</em>: the generator translates
/// every structure, static field, and method of the class (except <see cref="ShaderExternAttribute"/> methods) into a standalone
/// include file that starts with <c>#pragma once</c> and publishes it to shader source providers under that path. Members keep
/// their C# names, so hand-written or graph-generated shader code can <c>#include</c> the module and call them. Resources and
/// constant buffers are emitted according to their <see cref="ShaderBindingAttribute"/> declarations. Source modules and shader templates (<see cref="AibouShaderAttribute.Template"/>) that
/// reference members of a source module emit an <c>#include</c> directive with a relative path instead of copying the member.
/// A source module must be a non-nested <see langword="static"/> <see langword="partial"/> class, because the generator adds
/// <c>public const string Hlsl</c> and <c>Wgsl</c> fields that contain the generated include files.
/// </para>
/// <para>
/// The generator emits every shading language that supports the module's required features.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [ShaderModule("Aibou/Lighting/Brdf")]
/// internal static partial class BrdfModule
/// {
///     public static float DistributionGgx(float nDotH, float alpha) { /* ... */ }
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ShaderModuleAttribute : Attribute
{
    /// <summary>
    /// Initializes a module that is only inlined into referencing shaders.
    /// </summary>
    public ShaderModuleAttribute() { }

    /// <summary>
    /// Initializes a source module published at a backend-independent virtual path.
    /// </summary>
    /// <param name="logicalPath">The path without a language prefix or extension.</param>
    public ShaderModuleAttribute(string logicalPath) => LogicalPath = logicalPath;

    /// <summary>
    /// Gets the backend-independent virtual path of the generated include file.
    /// </summary>
    /// <value>For example, <c>Aibou/Bindings</c>, or <see langword="null"/> for an inline-only module.</value>
    public string? LogicalPath { get; }

    /// <summary>
    /// Gets or sets semantic shader capabilities required by this module.
    /// </summary>
    /// <value>A bitwise combination of <see cref="ShaderFeature"/> values. Requirements are also inferred from module usage.</value>
    public ShaderFeature RequiredFeatures { get; set; }
}
