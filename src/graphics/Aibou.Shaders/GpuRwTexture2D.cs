namespace Aibou.Shaders;

/// <summary>
/// Represents a read-write two-dimensional storage texture declared in an Aibou shader.
/// </summary>
/// <typeparam name="T">The texel type (typically <see cref="Float4"/>).</typeparam>
/// <remarks>
/// Unlike <see cref="GpuTexture2D{T}"/>, this resource is writable by shader code and is not sampled through a sampler.
/// The optional CPU storage is a test backing, not a GPU texture; runtime allocation and binding use the RHI.
/// </remarks>
public readonly struct GpuRwTexture2D<T>
    where T : unmanaged
{
    private readonly T[]? _texels;
    private readonly uint _width;

    /// <summary>
    /// Initializes a new instance of <see cref="GpuRwTexture2D{T}"/> backed by CPU storage for unit testing.
    /// </summary>
    /// <param name="texels">Row-major texel array.</param>
    /// <param name="width">Texture width in texels.</param>
    public GpuRwTexture2D(T[] texels, uint width)
    {
        ArgumentNullException.ThrowIfNull(texels);
        _texels = texels;
        _width = width;
    }

    /// <summary>Loads the texel at <paramref name="coord"/>.</summary>
    /// <param name="coord">The integer texel coordinate.</param>
    /// <returns>The texel value at <paramref name="coord"/>.</returns>
    public T Load(UInt2 coord)
    {
        if (_texels is null || _width == 0u)
        {
            return default;
        }

        uint index = coord.y * _width + coord.x;
        return index < (uint)_texels.Length ? _texels[index] : default;
    }

    /// <summary>Stores <paramref name="value"/> at <paramref name="coord"/>.</summary>
    /// <param name="coord">The integer texel coordinate.</param>
    /// <param name="value">The texel value to write.</param>
    public void Store(UInt2 coord, T value)
    {
        if (_texels is null || _width == 0u)
        {
            return;
        }

        uint index = coord.y * _width + coord.x;
        if (index < (uint)_texels.Length)
        {
            _texels[index] = value;
        }
    }
}
