namespace Aibou.Shaders;

/// <summary>
/// Represents an unbounded, descriptor-indexed array of resources (for example HLSL <c>Texture2D&lt;float4&gt; Name[]</c>).
/// </summary>
/// <typeparam name="T">The resource type, such as <see cref="GpuTexture2D{T}"/> or <see cref="GpuStructuredBuffer{T}"/>.</typeparam>
/// <remarks>
/// <para>
/// Bindless arrays are only available in HLSL. The generator reports <c>AIBOU010</c> when a bindless array is reachable from WGSL
/// code; prefer declaring a resource field with <see cref="ShaderBindingAttribute.BindlessIndexField"/> for cross-backend shaders.
/// </para>
/// <para>
/// Wrap indices that may differ across a wave in <see cref="ShaderMath.NonUniform(uint)"/>.
/// </para>
/// </remarks>
public readonly struct GpuBindlessArray<T>
    where T : struct
{
    private readonly T[]? _resources;

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuBindlessArray{T}"/> structure with CPU resources.
    /// </summary>
    /// <param name="resources">The resources in the array.</param>
    /// <exception cref="ArgumentNullException"><paramref name="resources"/> is <see langword="null"/>.</exception>
    public GpuBindlessArray(T[] resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        _resources = resources;
    }

    /// <summary>
    /// Gets the resource at the specified descriptor index.
    /// </summary>
    /// <param name="index">The zero-based descriptor index.</param>
    /// <returns>The resource at <paramref name="index"/>, or the default resource if the array has no CPU data.</returns>
    public T this[uint index] => _resources is null ? default : _resources[index];
}
