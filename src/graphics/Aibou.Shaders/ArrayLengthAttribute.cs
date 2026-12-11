namespace Aibou.Shaders;

/// <summary>
/// Specifies the number of elements of a <see cref="GpuArray{T}"/> field.
/// </summary>
/// <remarks>
/// The generator reports <c>AIBOU001</c> when a <see cref="GpuArray{T}"/> field has no positive length.
/// </remarks>
[AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
public sealed class ArrayLengthAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ArrayLengthAttribute"/> class.
    /// </summary>
    /// <param name="length">The number of elements.</param>
    public ArrayLengthAttribute(int length)
    {
        Length = length;
    }

    /// <summary>
    /// Gets the number of elements.
    /// </summary>
    /// <value>The array length.</value>
    public int Length { get; }
}
