namespace Aibou.Shaders;

/// <summary>
/// Specifies the thread group size of a compute shader entry point.
/// </summary>
/// <remarks>
/// Translated to the HLSL <c>[numthreads(x, y, z)]</c> attribute and the WGSL <c>@workgroup_size(x, y, z)</c> attribute.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class NumThreadsAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NumThreadsAttribute"/> class.
    /// </summary>
    /// <param name="x">The number of threads along the X dimension.</param>
    /// <param name="y">The number of threads along the Y dimension. The default is 1.</param>
    /// <param name="z">The number of threads along the Z dimension. The default is 1.</param>
    public NumThreadsAttribute(int x, int y = 1, int z = 1)
    {
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary>
    /// Gets the number of threads along the X dimension.
    /// </summary>
    /// <value>The thread count along X.</value>
    public int X { get; }

    /// <summary>
    /// Gets the number of threads along the Y dimension.
    /// </summary>
    /// <value>The thread count along Y.</value>
    public int Y { get; }

    /// <summary>
    /// Gets the number of threads along the Z dimension.
    /// </summary>
    /// <value>The thread count along Z.</value>
    public int Z { get; }
}
