using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>A normalized environment importance distribution with a probability density measured per steradian.</summary>
internal sealed class HdrEnvironmentDistribution
{
    private readonly HdrEnvironment _environment;
    private readonly double[] _cdf;
    private readonly bool _uniform;

    internal HdrEnvironmentDistribution(HdrEnvironment environment)
    {
        _environment = environment;
        HdrEnvironmentLighting.ValidateEnvironment(environment);
        int width = environment.Width;
        int height = environment.Height;
        _cdf = new double[checked(width * height)];
        ReadOnlySpan<Vector3> pixels = environment.Pixels.Span;
        double total = 0.0;
        for (int y = 0; y < height; y++)
        {
            double solidAngle = HdrEnvironmentLighting.TexelSolidAngle(width, height, y);
            for (int x = 0; x < width; x++)
            {
                Vector3 radiance = pixels[y * width + x];
                if (!float.IsFinite(radiance.X) || !float.IsFinite(radiance.Y) || !float.IsFinite(radiance.Z))
                {
                    throw new ArgumentException("Environment radiance values must be finite.", nameof(environment));
                }

                total += HdrEnvironmentLighting.Luminance(radiance) * solidAngle;
                _cdf[y * width + x] = total;
            }
        }

        _uniform = total <= 0.0 || !double.IsFinite(total);
        if (!_uniform)
        {
            for (int i = 0; i < _cdf.Length; i++)
            {
                _cdf[i] /= total;
            }
            _cdf[^1] = 1.0;
        }
    }

    internal bool IsUniformSphere => _uniform;

    internal float Pdf(Vector3 worldDirection, float rotationRadians = 0.0f)
    {
        if (!float.IsFinite(rotationRadians))
        {
            throw new ArgumentOutOfRangeException(nameof(rotationRadians), "Environment rotation must be finite.");
        }

        Vector3 local = HdrEnvironmentLighting.ToEnvironmentDirection(
            HdrEnvironmentLighting.NormalizeDirection(worldDirection), rotationRadians);
        if (_uniform)
        {
            return 1.0f / (4.0f * MathF.PI);
        }

        HdrEnvironmentLighting.DirectionToUv(local, out float u, out float v);
        int x = Math.Min((int)(u * _environment.Width), _environment.Width - 1);
        int y = Math.Min((int)(v * _environment.Height), _environment.Height - 1);
        int index = y * _environment.Width + x;
        double previous = index == 0 ? 0.0 : _cdf[index - 1];
        double probability = _cdf[index] - previous;
        return (float)(probability / HdrEnvironmentLighting.TexelSolidAngle(_environment.Width, _environment.Height, y));
    }

    /// <summary>
    /// Samples a direction using the normalized texel-luminance distribution. X chooses the texel; Y/Z sample within
    /// that texel in longitude and solid angle. Returns a direction in world space and its per-steradian PDF.
    /// </summary>
    internal Vector3 Sample(Vector3 sample, float rotationRadians, out float pdf)
    {
        if (!float.IsFinite(rotationRadians))
        {
            throw new ArgumentOutOfRangeException(nameof(rotationRadians), "Environment rotation must be finite.");
        }
        if (!float.IsFinite(sample.X) || !float.IsFinite(sample.Y) || !float.IsFinite(sample.Z)
            || sample.X < 0.0f || sample.X >= 1.0f || sample.Y < 0.0f || sample.Y >= 1.0f
            || sample.Z < 0.0f || sample.Z >= 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(sample), "All sample components must be in [0, 1).");
        }

        if (_uniform)
        {
            float y = 1.0f - 2.0f * sample.Y;
            float uniformPhi = 2.0f * MathF.PI * sample.Z;
            float radius = MathF.Sqrt(MathF.Max(0.0f, 1.0f - y * y));
            pdf = 1.0f / (4.0f * MathF.PI);
            return HdrEnvironmentLighting.ToWorldDirection(new Vector3(radius * MathF.Sin(uniformPhi), y, -radius * MathF.Cos(uniformPhi)), rotationRadians);
        }

        int low = 0;
        int high = _cdf.Length;
        while (low < high)
        {
            int mid = low + ((high - low) >> 1);
            if (_cdf[mid] <= sample.X)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }
        int index = Math.Min(low, _cdf.Length - 1);
        int yRow = index / _environment.Width;
        int xColumn = index - yRow * _environment.Width;
        float theta0 = MathF.PI * yRow / _environment.Height;
        float theta1 = MathF.PI * (yRow + 1) / _environment.Height;
        float cosTheta = MathF.Cos(theta0) - sample.Z * (MathF.Cos(theta0) - MathF.Cos(theta1));
        float phi0 = 2.0f * MathF.PI * (xColumn / (float)_environment.Width - 0.5f);
        float phi = phi0 + 2.0f * MathF.PI * sample.Y / _environment.Width;
        float sinTheta = MathF.Sqrt(MathF.Max(0.0f, 1.0f - cosTheta * cosTheta));
        Vector3 localDirection = new(sinTheta * MathF.Sin(phi), cosTheta, -sinTheta * MathF.Cos(phi));
        Vector3 worldDirection = HdrEnvironmentLighting.ToWorldDirection(localDirection, rotationRadians);
        pdf = Pdf(worldDirection, rotationRadians);
        return worldDirection;
    }
}
