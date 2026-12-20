namespace Aibou.Shaders;

/// <summary>
/// Represents a two-dimensional texture (HLSL <c>Texture2D&lt;T&gt;</c>, WGSL <c>texture_2d&lt;f32&gt;</c>) bound to an Aibou shader.
/// </summary>
/// <typeparam name="T">The texel type returned by sampling: <see cref="float"/>, <see cref="Float2"/>, <see cref="Float3"/>, or <see cref="Float4"/>.</typeparam>
/// <remarks>
/// <para>
/// Declare textures as <see langword="static"/> fields of a shader class with <see cref="ShaderBindingAttribute"/>, optionally
/// setting <see cref="ShaderBindingAttribute.BindlessIndexField"/> for bindless-capable backends.
/// </para>
/// <para>
/// The CPU implementation stores an optional texel array so that shader helpers can be unit tested. Sampling on the CPU performs
/// nearest-neighbor lookup with clamped coordinates and ignores the sampler.
/// </para>
/// </remarks>
public readonly struct GpuTexture2D<T>
    where T : unmanaged
{
    private const int MaxMipLevelShift = 30;
    private readonly T[]? _texels;
    private readonly int _width;
    private readonly int _height;

    /// <summary>
    /// Initializes a new instance of the <see cref="GpuTexture2D{T}"/> structure with CPU texel data.
    /// </summary>
    /// <param name="texels">The texels in row-major order.</param>
    /// <param name="width">The width of the texture, in texels.</param>
    /// <param name="height">The height of the texture, in texels.</param>
    /// <exception cref="ArgumentNullException"><paramref name="texels"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="texels"/> does not contain <paramref name="width"/> × <paramref name="height"/> elements.</exception>
    public GpuTexture2D(T[] texels, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(texels);
        if (width <= 0 || height <= 0 || texels.Length != width * height)
        {
            throw new ArgumentException("The texel array does not match the texture dimensions.", nameof(texels));
        }

        _texels = texels;
        _width = width;
        _height = height;
    }

    /// <summary>
    /// Samples the texture at the specified normalized coordinates.
    /// </summary>
    /// <param name="sampler">The sampler that defines filtering and addressing.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <returns>The sampled texel, or the default value if the texture has no CPU data.</returns>
    /// <remarks>Translated to HLSL <c>texture.Sample(sampler, uv)</c> and WGSL <c>textureSample(texture, sampler, uv)</c>.</remarks>
    public T Sample(GpuSampler sampler, Float2 uv) => Fetch(uv);

    /// <summary>
    /// Samples the texture at the specified normalized coordinates and mipmap level.
    /// </summary>
    /// <param name="sampler">The sampler that defines filtering and addressing.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <param name="level">The mipmap level of detail.</param>
    /// <returns>The sampled texel, or the default value if the texture has no CPU data.</returns>
    /// <remarks>Translated to HLSL <c>texture.SampleLevel(sampler, uv, level)</c> and WGSL <c>textureSampleLevel(texture, sampler, uv, level)</c>.</remarks>
    public T SampleLevel(GpuSampler sampler, Float2 uv, float level) => Fetch(uv);

    /// <summary>
    /// Reads a single texel without filtering.
    /// </summary>
    /// <param name="location">The texel coordinates in <c>xy</c> and the mipmap level in <c>z</c>.</param>
    /// <returns>The texel, or the default value if the coordinates are out of range or the texture has no CPU data.</returns>
    /// <remarks>Translated to HLSL <c>texture.Load(location)</c> and WGSL <c>textureLoad(texture, location.xy, location.z)</c>.</remarks>
    public T Load(Int3 location)
    {
        if (_texels is null || location.x < 0 || location.y < 0 || location.x >= _width || location.y >= _height)
        {
            return default;
        }

        return _texels[location.y * _width + location.x];
    }

    /// <summary>
    /// Gathers the red component of the four texels that bilinear filtering would use at the specified coordinates.
    /// </summary>
    /// <param name="sampler">The sampler that defines addressing.</param>
    /// <param name="uv">The normalized texture coordinates.</param>
    /// <returns>The four red components in the order defined by the target API. Always zero on the CPU.</returns>
    /// <remarks>Translated to HLSL <c>texture.GatherRed(sampler, uv)</c> and WGSL <c>textureGather(0, texture, sampler, uv)</c>.</remarks>
    public Float4 GatherRed(GpuSampler sampler, Float2 uv) => default;

    /// <summary>
    /// Returns the width and height of the texture at the specified mipmap level, in texels.
    /// </summary>
    /// <param name="mipLevel">The zero-based mipmap level.</param>
    /// <returns>A <see cref="UInt2"/> containing the width in <c>x</c> and the height in <c>y</c>.</returns>
    /// <remarks>Translated to an HLSL <c>GetDimensions</c> helper and WGSL <c>textureDimensions(texture, mipLevel)</c>.</remarks>
    public UInt2 GetDimensions(int mipLevel = 0)
    {
        if (_width <= 0 || _height <= 0)
        {
            return default;
        }

        int shift = Math.Clamp(mipLevel, 0, MaxMipLevelShift);
        uint w = (uint)Math.Max(1, _width >> shift);
        uint h = (uint)Math.Max(1, _height >> shift);
        return new UInt2(w, h);
    }

    /// <summary>Returns the number of mip levels available for this texture.</summary>
    /// <returns>The number of mip levels, or zero for an unbound texture.</returns>
    /// <remarks>Translated to HLSL <c>GetDimensions</c> and WGSL <c>textureNumLevels</c>.</remarks>
    public uint GetMipLevelCount() =>
        _width > 0 && _height > 0 ? (uint)(System.Numerics.BitOperations.Log2((uint)Math.Max(_width, _height)) + 1) : 0u;

    private T Fetch(Float2 uv)
    {
        if (_texels is null)
        {
            return default;
        }

        int x = Math.Clamp((int)MathF.Floor(uv.x * _width), 0, _width - 1);
        int y = Math.Clamp((int)MathF.Floor(uv.y * _height), 0, _height - 1);
        return _texels[y * _width + x];
    }
}
