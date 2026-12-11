namespace Aibou.Shaders;

/// <summary>
/// Maps a C# method to an intrinsic or function that already exists in the target shading language.
/// </summary>
/// <remarks>
/// The generator does not translate the body of a method marked with this attribute. Instead, calls to the method are emitted as
/// calls to <see cref="HlslName"/> or <see cref="WgslName"/> with the translated arguments. If the name for the current target is
/// <see langword="null"/>, the generator reports <c>AIBOU001</c> for HLSL or <c>AIBOU010</c> for WGSL.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ShaderExternAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShaderExternAttribute"/> class.
    /// </summary>
    /// <param name="hlslName">The HLSL function name, or <see langword="null"/> if the method is unavailable in HLSL.</param>
    /// <param name="wgslName">The WGSL function name, or <see langword="null"/> if the method is unavailable in WGSL.</param>
    public ShaderExternAttribute(string? hlslName, string? wgslName)
    {
        HlslName = hlslName;
        WgslName = wgslName;
    }

    /// <summary>
    /// Gets the HLSL function name.
    /// </summary>
    /// <value>The HLSL name, or <see langword="null"/>.</value>
    public string? HlslName { get; }

    /// <summary>
    /// Gets the WGSL function name.
    /// </summary>
    /// <value>The WGSL name, or <see langword="null"/>.</value>
    public string? WgslName { get; }
}
