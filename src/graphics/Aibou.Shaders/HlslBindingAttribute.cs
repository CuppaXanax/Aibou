namespace Aibou.Shaders;

/// <summary>
/// Specifies the HLSL register and register space of a shader resource or constant buffer.
/// </summary>
/// <remarks>
/// The register class is inferred from the field type: constant buffers use <c>b</c>, read-only buffers, textures, and bindless
/// arrays use <c>t</c>, read-write buffers use <c>u</c>, and samplers use <c>s</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class HlslBindingAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="HlslBindingAttribute"/> class.
    /// </summary>
    /// <param name="register">The register index within the inferred register class.</param>
    /// <param name="space">The register space. The default is 0.</param>
    public HlslBindingAttribute(int register, int space = 0)
    {
        Register = register;
        Space = space;
    }

    /// <summary>
    /// Gets the register index.
    /// </summary>
    /// <value>The register index within the inferred register class.</value>
    public int Register { get; }

    /// <summary>
    /// Gets the register space.
    /// </summary>
    /// <value>The register space.</value>
    public int Space { get; }
}
