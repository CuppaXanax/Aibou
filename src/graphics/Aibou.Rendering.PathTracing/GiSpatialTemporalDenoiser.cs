using System.Numerics;

namespace Aibou.Rendering.Dynamic;

/// <summary>
/// Zero-allocation CPU edge-aware À-Trous spatial denoiser for dynamic GI frames.
/// Preserves surface normal, depth, instance-boundary, and luminance discontinuities.
/// </summary>
internal sealed class GiSpatialTemporalDenoiser
{
    private readonly int _width;
    private readonly int _height;
    private readonly Vector3[] _normals;
    private readonly float[] _depths;
    private readonly uint[] _instances;
    private readonly float[] _roughness;
    private readonly bool[] _valid;
    private readonly Vector3[] _scratch;

    internal GiSpatialTemporalDenoiser(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        _width = width;
        _height = height;
        int count = checked(width * height);
        _normals = new Vector3[count];
        _depths = new float[count];
        _instances = new uint[count];
        _roughness = new float[count];
        _valid = new bool[count];
        _scratch = new Vector3[count];
    }

    internal void ClearGuideBuffers() => Array.Clear(_valid, 0, _valid.Length);

    internal void RecordGuide(
        int pixel,
        Vector3 normal,
        float depth,
        uint instanceId,
        float roughness)
    {
        _normals[pixel] = normal;
        _depths[pixel] = depth;
        _instances[pixel] = instanceId;
        _roughness[pixel] = roughness;
        _valid[pixel] = float.IsFinite(depth) && depth > 0f && normal.LengthSquared() > 1e-8f;
    }

    internal void DenoiseInPlace(Span<Vector3> color, int stepSize = 1)
    {
        if (color.Length != _scratch.Length)
        {
            throw new ArgumentException("Color buffer length must match denoiser dimensions.", nameof(color));
        }

        int step = Math.Max(stepSize, 1);
        for (int y = 0; y < _height; y++)
        {
            int row = y * _width;
            for (int x = 0; x < _width; x++)
            {
                int center = row + x;
                Vector3 centerColor = color[center];
                if (!_valid[center] || _roughness[center] < 0.08f)
                {
                    _scratch[center] = centerColor;
                    continue;
                }

                Vector3 centerNormal = _normals[center];
                float centerDepth = _depths[center];
                uint centerInstance = _instances[center];
                float centerLum = Luminance(centerColor);
                float depthSigma = MathF.Max(0.02f, centerDepth * 0.025f);
                float lumSigma = MathF.Max(0.12f, centerLum * 0.30f);

                Vector3 sum = centerColor;
                float weightSum = 1f;

                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = y + dy * step;
                    if ((uint)ny >= (uint)_height)
                    {
                        continue;
                    }

                    int nRow = ny * _width;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0)
                        {
                            continue;
                        }

                        int nx = x + dx * step;
                        if ((uint)nx >= (uint)_width)
                        {
                            continue;
                        }

                        int sample = nRow + nx;
                        if (!_valid[sample] || _instances[sample] != centerInstance)
                        {
                            continue;
                        }

                        float normalDot = Vector3.Dot(centerNormal, _normals[sample]);
                        if (normalDot < 0.90f)
                        {
                            continue;
                        }

                        float depthDiff = MathF.Abs(centerDepth - _depths[sample]);
                        if (depthDiff > depthSigma * 2.5f)
                        {
                            continue;
                        }

                        float wDepth = MathF.Exp(-depthDiff / depthSigma);
                        float wNormal = MathF.Pow(normalDot, 32f);
                        Vector3 sampleColor = color[sample];
                        float wLum = MathF.Exp(-MathF.Abs(centerLum - Luminance(sampleColor)) / lumSigma);
                        float kernel = (dx == 0 || dy == 0) ? 0.5f : 0.25f;
                        float weight = kernel * wDepth * wNormal * wLum;
                        sum += sampleColor * weight;
                        weightSum += weight;
                    }
                }

                _scratch[center] = sum / MathF.Max(weightSum, 1e-6f);
            }
        }

        _scratch.AsSpan().CopyTo(color);
    }

    private static float Luminance(Vector3 c) =>
        c.X * 0.2126f + c.Y * 0.7152f + c.Z * 0.0722f;
}
