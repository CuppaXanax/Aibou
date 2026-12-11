namespace Aibou.Shaders;

/// <summary>
/// Marks the <see cref="System.Span{T}"/> parameter of a mesh shader entry point that receives the output vertices.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>out vertices T name[MaxCount]</c> parameter. The element type must be an IO structure with an
/// <see cref="SvPositionAttribute"/> field. Mesh shaders are HLSL-only.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class MeshVerticesAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MeshVerticesAttribute"/> class.
    /// </summary>
    /// <param name="maxCount">The maximum number of vertices that one thread group writes.</param>
    public MeshVerticesAttribute(int maxCount)
    {
        MaxCount = maxCount;
    }

    /// <summary>
    /// Gets the maximum number of vertices that one thread group writes.
    /// </summary>
    /// <value>The output vertex array length.</value>
    public int MaxCount { get; }
}
