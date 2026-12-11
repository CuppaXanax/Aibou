namespace Aibou.Shaders;

/// <summary>
/// Marks a static class whose structures, constants, resources, and helper methods can be shared by several Aibou shaders.
/// </summary>
/// <remarks>
/// <para>
/// By default a shader module produces no output of its own. When a class marked with <see cref="AibouShaderAttribute"/> references
/// a member of such a module, the generator translates that member into the referencing shader's HLSL and WGSL source.
/// </para>
/// <para>
/// When <see cref="HlslPath"/> or <see cref="WgslPath"/> is set, the module is a <em>source module</em>: the generator translates
/// every structure, static field, and method of the class (except <see cref="ShaderExternAttribute"/> methods) into a standalone
/// include file that starts with <c>#pragma once</c> and publishes it to shader source providers under that path. Members keep
/// their C# names, so hand-written or graph-generated shader code can <c>#include</c> the module and call them. Resources and
/// constant buffers are emitted only for the languages for which they declare a <see cref="HlslBindingAttribute"/> or
/// <see cref="WgslBindingAttribute"/>. Source modules and shader templates (<see cref="AibouShaderAttribute.Template"/>) that
/// reference members of a source module emit an <c>#include</c> directive with a relative path instead of copying the member.
/// A source module must be a non-nested <see langword="static"/> <see langword="partial"/> class, because the generator adds
/// <c>public const string Hlsl</c> and <c>Wgsl</c> fields that contain the generated include files.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [ShaderModule(HlslPath = "Hlsl/Aibou/Lighting/Brdf.hlsli", WgslPath = "Wgsl/Aibou/Lighting/Brdf.wgsli")]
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
    /// Gets or sets the logical path under which the generated HLSL include file is published to shader source providers.
    /// </summary>
    /// <value>A forward-slash separated path such as <c>Hlsl/Aibou/Bindings.hlsli</c>, or <see langword="null"/> if the module is not published as HLSL.</value>
    public string? HlslPath { get; set; }

    /// <summary>
    /// Gets or sets the logical path under which the generated WGSL include file is published to shader source providers.
    /// </summary>
    /// <value>A forward-slash separated path such as <c>Wgsl/Aibou/Bindings.wgsli</c>, or <see langword="null"/> if the module is not published as WGSL.</value>
    public string? WgslPath { get; set; }
}
