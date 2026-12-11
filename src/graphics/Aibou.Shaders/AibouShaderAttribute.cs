namespace Aibou.Shaders;

/// <summary>
/// Marks a static partial class as an Aibou shader whose methods are translated to HLSL and WGSL at compile time.
/// </summary>
/// <remarks>
/// <para>
/// The Aibou shader generator starts at every method marked with <see cref="ShaderEntryAttribute"/> and translates the
/// methods, structures, constants, and resources they reference. Members that are not reachable from an entry point are not
/// emitted. The generator adds a <c>public const string Hlsl</c> field (and <c>Wgsl</c> when targeted) and a
/// <c>GeneratedShaderModule Module</c> property to the class.
/// </para>
/// <para>
/// The class must be declared <see langword="static"/> and <see langword="partial"/>. Shader code may only use blittable value
/// types from <c>Aibou.Shaders</c>, primitive numeric types, structures declared in source, and the members of
/// <see cref="ShaderMath"/>, <see cref="ShaderTarget"/>, <see cref="ShaderDefines"/>, and <see cref="GpuInterlocked"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [AibouShader(Name = "AibouUi", HlslPath = "Hlsl/Passes/UiOverlay.hlsl")]
/// internal static partial class UiOverlayShader
/// {
///     [ShaderEntry(ShaderStageKind.Pixel)]
///     public static Float4 UiPS(VSOut input) => input.Color;
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class AibouShaderAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the logical name of the shader module.
    /// </summary>
    /// <value>The module name used to look up the shader at run time. The default is the name of the class.</value>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the shading languages to generate.
    /// </summary>
    /// <value>A bitwise combination of <see cref="ShaderTargets"/> values. The default is <see cref="ShaderTargets.Both"/>.</value>
    public ShaderTargets Targets { get; set; } = ShaderTargets.Both;

    /// <summary>
    /// Gets or sets the logical path under which the generated HLSL source is published to shader source providers.
    /// </summary>
    /// <value>A forward-slash separated path such as <c>Hlsl/Passes/UiOverlay.hlsl</c>, or <see langword="null"/> to omit the HLSL source from providers.</value>
    public string? HlslPath { get; set; }

    /// <summary>
    /// Gets or sets the logical path under which the generated WGSL source is published to shader source providers.
    /// </summary>
    /// <value>A forward-slash separated path such as <c>Wgsl/Passes/UiOverlay.wgsl</c>, or <see langword="null"/> to omit the WGSL source from providers.</value>
    public string? WgslPath { get; set; }
}
