namespace Aibou.Shaders;

/// <summary>
/// Marks the <see cref="System.Span{T}"/> parameter of a mesh shader entry point that receives the output triangle indices.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>out indices uint3 name[MaxCount]</c> parameter. The element type must be <see cref="UInt3"/>. Mesh
/// shaders are HLSL-only.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
public sealed class MeshIndicesAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MeshIndicesAttribute"/> class.
    /// </summary>
    /// <param name="maxCount">The maximum number of triangles that one thread group writes.</param>
    public MeshIndicesAttribute(int maxCount)
    {
        MaxCount = maxCount;
    }

    /// <summary>
    /// Gets the maximum number of triangles that one thread group writes.
    /// </summary>
    /// <value>The output primitive array length.</value>
    public int MaxCount { get; }
}
