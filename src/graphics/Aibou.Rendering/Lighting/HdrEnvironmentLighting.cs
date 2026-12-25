using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Sampling, importance-distribution, SH projection, and specular-filtering helpers for latitude-longitude environments.
/// Directions use +Y up, -Z at the horizontal-map center, and increasing longitude toward +X.
/// </summary>
internal static class HdrEnvironmentLighting
{
    private const float TwoPi = 2.0f * MathF.PI;
    private const float InvTwoPi = 1.0f / TwoPi;
    private const float InvPi = 1.0f / MathF.PI;

    /// <summary>Samples linearly interpolated radiance from an environment in the requested world-space direction.</summary>
    internal static Vector3 Sample(HdrEnvironment environment, Vector3 worldDirection, float rotationRadians = 0.0f, float scale = 1.0f)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ValidateEnvironment(environment);
        ValidateRotation(rotationRadians);
        ValidateScale(scale);
        Vector3 d = ToEnvironmentDirection(NormalizeDirection(worldDirection), rotationRadians);
        DirectionToUv(d, out float u, out float v);

        int width = environment.Width;
        int height = environment.Height;
        ReadOnlySpan<Vector3> pixels = environment.Pixels.Span;
        float x = u * width - 0.5f;
        float y = v * height - 0.5f;
        int x0 = (int)MathF.Floor(x);
        int y0 = (int)MathF.Floor(y);
        float tx = x - x0;
        float ty = y - y0;

        int x1 = Wrap(x0 + 1, width);
        x0 = Wrap(x0, width);
        int y1 = Math.Clamp(y0 + 1, 0, height - 1);
        y0 = Math.Clamp(y0, 0, height - 1);
        Vector3 top = Vector3.Lerp(pixels[y0 * width + x0], pixels[y0 * width + x1], tx);
        Vector3 bottom = Vector3.Lerp(pixels[y1 * width + x0], pixels[y1 * width + x1], tx);
        return Vector3.Lerp(top, bottom, ty) * scale;
    }

    /// <summary>
    /// Projects environment radiance into cosine-convolved L2 spherical harmonics for diffuse irradiance.
    /// </summary>
    internal static void ProjectDiffuseSh9(
        HdrEnvironment environment,
        float scale,
        float rotationRadians,
        Span<Vector4> sh9)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ValidateEnvironment(environment);
        ValidateScale(scale);
        ValidateRotation(rotationRadians);
        if (sh9.Length < 9)
        {
            throw new ArgumentException("Destination span must hold at least 9 Vector4 elements.", nameof(sh9));
        }

        sh9[..9].Clear();
        float dPhi = TwoPi / environment.Width;
        ReadOnlySpan<Vector3> pixels = environment.Pixels.Span;
        Vector3 baseline = pixels[0];
        for (int y = 0; y < environment.Height; y++)
        {
            float theta0 = MathF.PI * y / environment.Height;
            float theta1 = MathF.PI * (y + 1) / environment.Height;
            float solidAngle = dPhi * (MathF.Cos(theta0) - MathF.Cos(theta1));
            float theta = MathF.Acos(Math.Clamp(0.5f * (MathF.Cos(theta0) + MathF.Cos(theta1)), -1.0f, 1.0f));
            float sinTheta = MathF.Sin(theta);

            for (int x = 0; x < environment.Width; x++)
            {
                float phi = TwoPi * (x + 0.5f) / environment.Width - MathF.PI;
                Vector3 local = new(sinTheta * MathF.Sin(phi), MathF.Cos(theta), -sinTheta * MathF.Cos(phi));
                Vector3 direction = ToWorldDirection(local, rotationRadians);
                Vector3 residual = (pixels[y * environment.Width + x] - baseline) * (solidAngle * scale);
                AccumulateRadianceSh(sh9, direction, residual);
            }
        }

        sh9[0] *= MathF.PI;
        sh9[0] += new Vector4(baseline * (4.0f * MathF.PI * MathF.PI * 0.28209479f * scale), 0.0f);
        sh9[1] *= (2.0f * MathF.PI / 3.0f);
        sh9[2] *= (2.0f * MathF.PI / 3.0f);
        sh9[3] *= (2.0f * MathF.PI / 3.0f);
        sh9[4] *= (MathF.PI / 4.0f);
        sh9[5] *= (MathF.PI / 4.0f);
        sh9[6] *= (MathF.PI / 4.0f);
        sh9[7] *= (MathF.PI / 4.0f);
        sh9[8] *= (MathF.PI / 4.0f);
    }

    /// <summary>Deterministically prefilters one specular direction using GGX importance samples and an N·L weighted average.</summary>
    internal static Vector3 PrefilterGgx(
        HdrEnvironment environment,
        Vector3 worldReflectionDirection,
        float roughness,
        int sampleCount,
        float rotationRadians = 0.0f,
        float scale = 1.0f)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ValidateEnvironment(environment);
        ValidateScale(scale);
        ValidateRotation(rotationRadians);
        if (!float.IsFinite(roughness) || roughness < 0.0f || roughness > 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(roughness), "Roughness must be finite and in [0, 1].");
        }
        if (sampleCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleCount), "Sample count must be positive.");
        }

        Vector3 n = NormalizeDirection(worldReflectionDirection);
        if (roughness < 1e-4f)
        {
            return Sample(environment, n, rotationRadians, scale);
        }

        Vector3 sum = Vector3.Zero;
        float totalWeight = 0.0f;
        for (uint i = 0; i < (uint)sampleCount; i++)
        {
            Vector2 xi = new((i + 0.5f) / sampleCount, RadicalInverse(i));
            Vector3 h = ImportanceSampleGgx(xi, n, roughness);
            Vector3 l = Vector3.Normalize(2.0f * Vector3.Dot(n, h) * h - n);
            float nDotL = MathF.Max(Vector3.Dot(n, l), 0.0f);
            if (nDotL > 0.0f)
            {
                sum += Sample(environment, l, rotationRadians, scale) * nDotL;
                totalWeight += nDotL;
            }
        }

        return totalWeight > 0.0f ? sum / totalWeight : Sample(environment, n, rotationRadians, scale);
    }

    /// <summary>Builds the normalized texel-solid-angle importance distribution for an environment.</summary>
    internal static HdrEnvironmentDistribution CreateDistribution(HdrEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ValidateEnvironment(environment);
        return new HdrEnvironmentDistribution(environment);
    }

    internal static Vector3 NormalizeDirection(Vector3 direction)
    {
        float lengthSquared = direction.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-20f)
        {
            throw new ArgumentOutOfRangeException(nameof(direction), "Direction must be finite and nonzero.");
        }

        return direction / MathF.Sqrt(lengthSquared);
    }

    internal static Vector3 ToEnvironmentDirection(Vector3 worldDirection, float rotationRadians)
    {
        float c = MathF.Cos(rotationRadians);
        float s = MathF.Sin(rotationRadians);
        return new Vector3(c * worldDirection.X + s * worldDirection.Z, worldDirection.Y,
            -s * worldDirection.X + c * worldDirection.Z);
    }

    internal static Vector3 ToWorldDirection(Vector3 environmentDirection, float rotationRadians)
    {
        float c = MathF.Cos(rotationRadians);
        float s = MathF.Sin(rotationRadians);
        return new Vector3(c * environmentDirection.X - s * environmentDirection.Z, environmentDirection.Y,
            s * environmentDirection.X + c * environmentDirection.Z);
    }

    internal static void DirectionToUv(Vector3 direction, out float u, out float v)
    {
        u = Frac(MathF.Atan2(direction.X, -direction.Z) * InvTwoPi + 0.5f);
        v = MathF.Acos(Math.Clamp(direction.Y, -1.0f, 1.0f)) * InvPi;
    }

    internal static float TexelSolidAngle(int width, int height, int y)
    {
        float dPhi = TwoPi / width;
        float theta0 = MathF.PI * y / height;
        float theta1 = MathF.PI * (y + 1) / height;
        return dPhi * (MathF.Cos(theta0) - MathF.Cos(theta1));
    }

    internal static float Luminance(Vector3 color) =>
        MathF.Max(0.0f, Vector3.Dot(color, new Vector3(0.2126f, 0.7152f, 0.0722f)));

    internal static void ValidateEnvironment(HdrEnvironment environment)
    {
        if (environment.Width <= 0 || environment.Height <= 0
            || environment.Pixels.Length != checked(environment.Width * environment.Height))
        {
            throw new ArgumentException("Environment dimensions must be positive and match its pixel count.", nameof(environment));
        }
    }

    private static void AccumulateRadianceSh(Span<Vector4> sh9, Vector3 d, Vector3 radiance)
    {
        const float y00 = 0.28209479f;
        const float y1 = 0.48860251f;
        const float y20 = 1.09254843f;
        const float y22 = 0.31539157f;
        const float y24 = 0.54627422f;
        Vector4 value = new(radiance, 0.0f);
        sh9[0] += value * y00;
        sh9[1] += value * (y1 * d.Y);
        sh9[2] += value * (y1 * d.Z);
        sh9[3] += value * (y1 * d.X);
        sh9[4] += value * (y20 * d.X * d.Y);
        sh9[5] += value * (y20 * d.Y * d.Z);
        sh9[6] += value * (y22 * (3.0f * d.Z * d.Z - 1.0f));
        sh9[7] += value * (y20 * d.X * d.Z);
        sh9[8] += value * (y24 * (d.X * d.X - d.Y * d.Y));
    }

    private static Vector3 ImportanceSampleGgx(Vector2 xi, Vector3 n, float roughness)
    {
        float a = roughness * roughness;
        float phi = TwoPi * xi.X;
        float cosTheta = MathF.Sqrt((1.0f - xi.Y) / MathF.Max(1.0f + (a * a - 1.0f) * xi.Y, 1e-5f));
        float sinTheta = MathF.Sqrt(MathF.Max(1.0f - cosTheta * cosTheta, 0.0f));
        Vector3 hLocal = new(MathF.Cos(phi) * sinTheta, MathF.Sin(phi) * sinTheta, cosTheta);
        Vector3 up = MathF.Abs(n.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitX;
        Vector3 tangent = Vector3.Normalize(Vector3.Cross(up, n));
        Vector3 bitangent = Vector3.Cross(n, tangent);
        return Vector3.Normalize(tangent * hLocal.X + bitangent * hLocal.Y + n * hLocal.Z);
    }

    private static float RadicalInverse(uint bits)
    {
        bits = (bits << 16) | (bits >> 16);
        bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
        bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
        bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
        bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
        return bits * 2.3283064365386963e-10f;
    }

    private static int Wrap(int value, int length) => (value % length + length) % length;
    private static float Frac(float value) => value - MathF.Floor(value);

    private static void ValidateScale(float scale)
    {
        if (!float.IsFinite(scale) || scale < 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Environment scale must be finite and nonnegative.");
        }
    }

    private static void ValidateRotation(float rotationRadians)
    {
        if (!float.IsFinite(rotationRadians))
        {
            throw new ArgumentOutOfRangeException(nameof(rotationRadians), "Environment rotation must be finite.");
        }
    }
}
