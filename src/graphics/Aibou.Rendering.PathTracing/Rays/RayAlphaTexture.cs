using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Rays;

/// <summary>A CPU alpha channel with repeat-wrapped bilinear and trilinear sampling.</summary>
public sealed class RayAlphaTexture
{
    private readonly MipLevel[] _mips;

    /// <summary>Creates a copied alpha texture and generates its mip chain.</summary>
    public RayAlphaTexture(int width, int height, ReadOnlySpan<float> alpha)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Texture width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Texture height must be positive.");
        }

        int pixelCount = checked(width * height);
        if (alpha.Length != pixelCount)
        {
            throw new ArgumentException("Alpha data must contain exactly one value per texel.", nameof(alpha));
        }

        float[] baseAlpha = new float[pixelCount];
        for (int i = 0; i < alpha.Length; i++)
        {
            float value = alpha[i];
            if (!float.IsFinite(value))
            {
                throw new ArgumentException("Alpha values must be finite.", nameof(alpha));
            }

            baseAlpha[i] = Math.Clamp(value, 0f, 1f);
        }

        var mips = new List<MipLevel>
        {
            new(width, height, baseAlpha)
        };

        while (width > 1 || height > 1)
        {
            int nextWidth = Math.Max(1, width / 2);
            int nextHeight = Math.Max(1, height / 2);
            float[] nextAlpha = Downsample(mips[^1], nextWidth, nextHeight);
            mips.Add(new MipLevel(nextWidth, nextHeight, nextAlpha));
            width = nextWidth;
            height = nextHeight;
        }

        _mips = mips.ToArray();
    }

    /// <summary>Gets the base-level texture width in texels.</summary>
    public int Width => _mips[0].Width;

    /// <summary>Gets the base-level texture height in texels.</summary>
    public int Height => _mips[0].Height;

    /// <summary>Gets the number of generated mip levels, including the base level.</summary>
    public int MipCount => _mips.Length;

    internal ReadOnlySpan<float> BasePixels => _mips[0].Pixels;

    /// <summary>Samples using repeat wrapping, bilinear filtering, and trilinear mip blending.</summary>
    public float Sample(Vector2 uv, float lod)
    {
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(uv), "Texture coordinates must be finite.");
        }

        if (!float.IsFinite(lod))
        {
            lod = 0f;
        }

        lod = Math.Clamp(lod, 0f, _mips.Length - 1f);
        int lowerMip = (int)MathF.Floor(lod);
        int upperMip = Math.Min(lowerMip + 1, _mips.Length - 1);
        float blend = lod - lowerMip;
        float lower = SampleBilinear(_mips[lowerMip], uv);
        return lowerMip == upperMip
            ? lower
            : float.Lerp(lower, SampleBilinear(_mips[upperMip], uv), blend);
    }

    /// <summary>
    /// Creates an alpha texture from the alpha bytes of an uncompressed RGBA8 texture.
    /// Returns false for compressed, malformed, or unsupported texture data.
    /// </summary>
    public static bool TryCreateFromTexture(AibouTexture texture, out RayAlphaTexture? alphaTexture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        alphaTexture = null;
        if (texture.Format is not (AibouTextureFormat.Rgba8Unorm or AibouTextureFormat.Rgba8Srgb) ||
            texture.Width == 0 || texture.Height == 0 ||
            texture.Width > int.MaxValue || texture.Height > int.MaxValue)
        {
            return false;
        }

        int width = (int)texture.Width;
        int height = (int)texture.Height;
        int rgbaLength;
        try
        {
            rgbaLength = checked(checked(width * height) * 4);
        }
        catch (OverflowException)
        {
            return false;
        }

        byte[] pixels;
        if (texture.MipLevels.Length > 0)
        {
            AibouTextureMip mip = texture.MipLevels[0];
            if (mip.Width != texture.Width || mip.Height != texture.Height || mip.Data.Length < rgbaLength)
            {
                return false;
            }

            pixels = mip.Data;
        }
        else
        {
            if (texture.RgbaPixels.Length < rgbaLength)
            {
                return false;
            }

            pixels = texture.RgbaPixels;
        }

        float[] alpha = new float[checked(width * height)];
        for (int i = 0; i < alpha.Length; i++)
        {
            alpha[i] = pixels[i * 4 + 3] * (1f / 255f);
        }

        alphaTexture = new RayAlphaTexture(width, height, alpha);
        return true;
    }

    private static float[] Downsample(MipLevel source, int width, int height)
    {
        var result = new float[checked(width * height)];
        for (int y = 0; y < height; y++)
        {
            float top = y * (source.Height / (float)height);
            float bottom = (y + 1) * (source.Height / (float)height);
            for (int x = 0; x < width; x++)
            {
                float left = x * (source.Width / (float)width);
                float right = (x + 1) * (source.Width / (float)width);
                float sum = 0f;
                float area = 0f;

                int firstX = (int)MathF.Floor(left);
                int lastX = (int)MathF.Ceiling(right);
                int firstY = (int)MathF.Floor(top);
                int lastY = (int)MathF.Ceiling(bottom);
                for (int sy = firstY; sy < lastY; sy++)
                {
                    float overlapY = MathF.Max(0f, MathF.Min(bottom, sy + 1f) - MathF.Max(top, sy));
                    for (int sx = firstX; sx < lastX; sx++)
                    {
                        float overlapX = MathF.Max(0f, MathF.Min(right, sx + 1f) - MathF.Max(left, sx));
                        float weight = overlapX * overlapY;
                        sum += source.Pixels[sy * source.Width + sx] * weight;
                        area += weight;
                    }
                }

                result[y * width + x] = area > 0f ? sum / area : 0f;
            }
        }

        return result;
    }

    private static float SampleBilinear(MipLevel mip, Vector2 uv)
    {
        float repeatedU = uv.X - MathF.Floor(uv.X);
        float repeatedV = uv.Y - MathF.Floor(uv.Y);
        float x = repeatedU * mip.Width - 0.5f;
        float y = repeatedV * mip.Height - 0.5f;
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        float tx = x - x0;
        float ty = y - y0;
        float a = GetTexel(mip, x0, y0);
        float b = GetTexel(mip, x0 + 1, y0);
        float c = GetTexel(mip, x0, y0 + 1);
        float d = GetTexel(mip, x0 + 1, y0 + 1);
        return float.Lerp(float.Lerp(a, b, tx), float.Lerp(c, d, tx), ty);
    }

    private static float GetTexel(MipLevel mip, int x, int y)
    {
        x = (x % mip.Width + mip.Width) % mip.Width;
        y = (y % mip.Height + mip.Height) % mip.Height;
        return mip.Pixels[y * mip.Width + x];
    }

    private sealed record MipLevel(int Width, int Height, float[] Pixels);
}
