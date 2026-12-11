namespace Aibou.Shaders;

/// <summary>
/// Represents a read-write structured buffer (HLSL <c>RWStructuredBuffer&lt;T&gt;</c>, WGSL <c>var&lt;storage, read_write&gt; array&lt;T&gt;</c>) bound to an Aibou shader.
/// </summary>
/// <typeparam name="T">The element type. Must be a blittable primitive, vector, or structure declared in source.</typeparam>
/// <remarks>
/// <para>
/// The indexer returns a reference, so elements can be assigned directly and passed by reference to <see cref="GpuInterlocked"/>
/// methods. When a buffer of <see cref="uint"/> or <see cref="int"/> is the target of an interlocked operation, the generator
/// declares it as an array of <c>atomic&lt;T&gt;</c> in WGSL and translates every access into an atomic load or store.
/// </para>
/// <para>
/// The CPU implementation wraps an array so that shader helpers can be unit tested.
/// </para>
/// </remarks>
public readonly struct GpuRwStructuredBuffer<T>
    where T : unmanaged
{
    private readonly T[]? _elements;

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuRwStructuredBuffer{T}"/> structure with CPU data.
    /// </summary>
    /// <param name="elements">The buffer elements. The array is modified by writes through the buffer.</param>
    /// <exception cref="ArgumentNullException"><paramref name="elements"/> is <see langword="null"/>.</exception>
    public GpuRwStructuredBuffer(T[] elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        _elements = elements;
    }

    /// <summary>
    /// Gets a reference to the element at the specified index.
    /// </summary>
    /// <param name="index">The zero-based element index.</param>
    /// <returns>A reference to the element at <paramref name="index"/>.</returns>
    /// <exception cref="InvalidOperationException">The buffer has no CPU data.</exception>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the buffer.</exception>
    public ref T this[uint index] => ref Elements[index];

    /// <summary>
    /// Gets a reference to the element at the specified index.
    /// </summary>
    /// <param name="index">The zero-based element index.</param>
    /// <returns>A reference to the element at <paramref name="index"/>.</returns>
    /// <exception cref="InvalidOperationException">The buffer has no CPU data.</exception>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the buffer.</exception>
    public ref T this[int index] => ref Elements[index];

    private T[] Elements => _elements ?? throw new InvalidOperationException("The read-write structured buffer has no CPU data.");
}
