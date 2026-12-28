using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Reference;

/// <summary>A material texture that path transport samples on the CPU and uploads or shares on the GPU.</summary>
internal sealed class PathTexture
{
    private const int RgbaBytes = 4;
    private static readonly ConditionalWeakTable<AibouTexture, PathTexture> Cache = [];
    private static readonly float[] LinearFromSrgb = CreateSrgbTable();
    private readonly byte[]? _pixels;
    private readonly int _width;
    private readonly int _height;
    private readonly bool _srgb;
    private ulong _fingerprint;

    private PathTexture(AssetHandle<AibouTexture> handle, AibouTexture source)
    {
        Handle = handle;
        Source = source;
        _srgb = source.Format == AibouTextureFormat.Rgba8Srgb;
        if (source.Format is not (AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb) ||
            source.Width == 0 || source.Height == 0 || (ulong)source.Width * source.Height > int.MaxValue / RgbaBytes)
        {
            return;
        }

        byte[] pixels = source.MipLevels.Length > 0 ? source.MipLevels[0].Data : source.RgbaPixels;
        _width = (int)source.Width;
        _height = (int)source.Height;
        if (pixels.Length >= _width * _height * RgbaBytes)
        {
            _pixels = pixels;
        }
    }

    internal AssetHandle<AibouTexture> Handle { get; }
    internal AibouTexture Source { get; }

    /// <summary>Gets a hash of the base level, stable across processes.</summary>
    internal ulong Fingerprint
    {
        get
        {
            if (_fingerprint == 0)
            {
                _fingerprint = ComputeFingerprint();
            }
            return _fingerprint;
        }
    }

    /// <summary>Gets the shared wrapper for a texture so equal materials compare equal by reference.</summary>
    internal static PathTexture For(AssetHandle<AibouTexture> handle, AibouTexture source)
    {
        if (Cache.TryGetValue(source, out PathTexture? cached) && cached.Handle == handle)
        {
            return cached;
        }

        var texture = new PathTexture(handle, source);
        Cache.AddOrUpdate(source, texture);
        return texture;
    }

    /// <summary>Samples the base level with repeat wrapping and bilinear filtering, as the GPU sampler does.</summary>
    internal Vector4 Sample(Vector2 uv, bool clamp = false, bool point = false)
    {
        if (_pixels is null)
        {
            throw new NotSupportedException(
                $"CPU path tracing cannot sample texture '{Source.Name}' ({Source.Format}); use an uncompressed RGBA8 texture or GPU transport.");
        }

        if (clamp)
        {
            Vector2 edge = new(0.5f / _width, 0.5f / _height);
            uv = Vector2.Clamp(uv, edge, Vector2.One - edge);
        }
        float x = (uv.X - MathF.Floor(uv.X)) * _width - 0.5f;
        float y = (uv.Y - MathF.Floor(uv.Y)) * _height - 0.5f;
        if (point)
        {
            return Texel((int)(x + 0.5f), (int)(y + 0.5f));
        }
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        float tx = x - x0;
        return Vector4.Lerp(
            Vector4.Lerp(Texel(x0, y0), Texel(x0 + 1, y0), tx),
            Vector4.Lerp(Texel(x0, y0 + 1), Texel(x0 + 1, y0 + 1), tx),
            y - y0);
    }

    private Vector4 Texel(int x, int y)
    {
        x = (x % _width + _width) % _width;
        y = (y % _height + _height) % _height;
        ReadOnlySpan<byte> texel = _pixels.AsSpan((y * _width + x) * RgbaBytes, RgbaBytes);
        float alpha = texel[3] / 255f;
        return _srgb
            ? new Vector4(LinearFromSrgb[texel[0]], LinearFromSrgb[texel[1]], LinearFromSrgb[texel[2]], alpha)
            : new Vector4(texel[0] / 255f, texel[1] / 255f, texel[2] / 255f, alpha);
    }

    private ulong ComputeFingerprint()
    {
        var hash = new PathFingerprint();
        hash.Add(Source.Width);
        hash.Add(Source.Height);
        hash.Add((uint)Source.Format);
        byte[] bytes = Source.MipLevels.Length > 0 ? Source.MipLevels[0].Data : Source.RgbaPixels;
        foreach (byte value in bytes)
        {
            hash.Add((uint)value);
        }
        return hash.Value;
    }

    private static float[] CreateSrgbTable()
    {
        var table = new float[byte.MaxValue + 1];
        for (int i = 0; i < table.Length; i++)
        {
            float value = i / 255f;
            table[i] = value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);
        }
        return table;
    }
}