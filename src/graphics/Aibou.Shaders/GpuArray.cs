namespace Aibou.Shaders;

/// <summary>
/// Represents a fixed-length array field of a shader structure or constant buffer.
/// </summary>
/// <typeparam name="T">The element type. Must be a four-component vector, a 4x4 matrix, or a structure whose size is a multiple of 16 bytes.</typeparam>
/// <remarks>
/// <para>
/// Declare the length with <see cref="ArrayLengthAttribute"/> on the field. The generator emits HLSL <c>T name[length]</c> and
/// WGSL <c>array&lt;T, length&gt;</c>. Elements must be 16-byte multiples so that the HLSL constant buffer and WGSL uniform
/// array strides are identical; otherwise the generator reports <c>AIBOU021</c>.
/// </para>
/// <para>
/// Shader structures that contain arrays describe GPU memory only. The CPU implementation stores no elements, and reading an
/// element returns the default value.
/// </para>
/// </remarks>
public readonly struct GpuArray<T>
    where T : unmanaged
{
    /// <summary>
    /// Gets the element at the specified index.
    /// </summary>
    /// <param name="index">The zero-based element index.</param>
    /// <returns>The element at <paramref name="index"/>. Always the default value on the CPU.</returns>
    /// <remarks>Translated to HLSL and WGSL <c>array[index]</c>.</remarks>
    public T this[int index] => default;

    /// <summary>
    /// Gets the element at the specified index.
    /// </summary>
    /// <param name="index">The zero-based element index.</param>
    /// <returns>The element at <paramref name="index"/>. Always the default value on the CPU.</returns>
    /// <remarks>Translated to HLSL and WGSL <c>array[index]</c>.</remarks>
    public T this[uint index] => default;
}
