namespace Aibou.Shaders;

/// <summary>
/// Marks a pixel shader output as a render target.
/// </summary>
/// <remarks>
/// Apply this attribute to the return value of a pixel entry point (<c>[return: SvTarget(0)]</c>) or to a field of a pixel shader
/// output structure. It is translated to the HLSL <c>SV_TARGETn</c> semantic and the WGSL <c>@location(n)</c> attribute. A pixel
/// entry point that returns a <see cref="Float4"/> without this attribute writes to render target 0.
/// </remarks>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.ReturnValue, AllowMultiple = false, Inherited = false)]
public sealed class SvTargetAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SvTargetAttribute"/> class.
    /// </summary>
    /// <param name="index">The zero-based render target index. The default is 0.</param>
    public SvTargetAttribute(int index = 0)
    {
        Index = index;
    }

    /// <summary>
    /// Gets the render target index.
    /// </summary>
    /// <value>The zero-based render target index.</value>
    public int Index { get; }
}
