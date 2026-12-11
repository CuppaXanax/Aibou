namespace Aibou.Shaders;

/// <summary>
/// Represents a read-only structured buffer (HLSL <c>StructuredBuffer&lt;T&gt;</c>, WGSL <c>var&lt;storage, read&gt; array&lt;T&gt;</c>) bound to an Aibou shader.
/// </summary>
/// <typeparam name="T">The element type. Must be a blittable primitive, vector, or structure declared in source.</typeparam>
/// <remarks>
/// The CPU implementation wraps an array so that shader helpers can be unit tested.
/// </remarks>
public readonly struct GpuStructuredBuffer<T>
    where T : unmanaged
{
    private readonly T[]? _elements;

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuStructuredBuffer{T}"/> structure with CPU data.
    /// </summary>
    /// <param name="elements">The buffer elements.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>.</exception>
    public GpuStructuredBuffer(T[] elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        _elements = elements;
    }

    /// <summary>
    /// Gets the element at the specified index.
    /// </summary>
    /// <param name="index">The zero-based element index.</param>
    /// <returns>The element at <paramref name="index"/>.</returns>
    /// <exception cref="InvalidOperationException">The buffer has no CPU data.</exception>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the buffer.</exception>
    public T this[uint index] => Elements[index];

    /// <summary>
    /// Gets the element at the specified index.
    /// </summary>
    /// <param name="index">The zero-based element index.</param>
    /// <returns>The element at <paramref name="index"/>.</returns>
    /// <exception cref="InvalidOperationException">The buffer has no CPU data.</exception>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the buffer.</exception>
    public T this[int index] => Elements[index];

    private T[] Elements => _elements ?? throw new InvalidOperationException("The structured buffer has no CPU data.");
}
