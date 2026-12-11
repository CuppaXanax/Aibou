using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Projects analytical sky and ground radiance into irradiance-convolved second-order (L2) spherical harmonics coefficients without heap allocations.
/// </summary>
public static class SkyShProjector
{
    private const float Y00 = 0.28209479f;
    private const float Y1 = 0.48860251f;
    private const float Y2_0 = 1.09254843f;
    private const float Y2_2 = 0.31539157f;
    private const float Y2_4 = 0.54627422f;

    private const float A0 = MathF.PI;
    private const float A1 = (2.0f * MathF.PI) / 3.0f;
    private const float A2 = MathF.PI / 4.0f;

    /// <summary>
    /// Integrates the Preetham upper hemisphere and constant lower-hemisphere ground bounce into 9 irradiance-convolved SH coefficients.
    /// </summary>
    public static void Project(
        in PreethamSkyModel sky,
        Vector3 groundAlbedo,
        float scale,
        Span<Vector4> sh9,
        out Vector3 groundRadiance)
    {
        if (sh9.Length < 9)
        {
            throw new ArgumentException("Destination span must hold at least 9 Vector4 elements.", nameof(sh9));
        }

        sh9[..9].Clear();

        const int phiSteps = 32;
        const int thetaSteps = 32;
        const float dPhi = (2.0f * MathF.PI) / phiSteps;
        const float dOmega = dPhi / thetaSteps;

        Vector3 eUp = Vector3.Zero;

        // Upper hemisphere integration (uniform in cos(theta))
        for (int t = 0; t < thetaSteps; t++)
        {
            float cosT = (t + 0.5f) / thetaSteps;
            float sinT = MathF.Sqrt(MathF.Max(0f, 1f - cosT * cosT));

            for (int p = 0; p < phiSteps; p++)
            {
                float phi = (p + 0.5f) * dPhi;
                Vector3 dir = new(sinT * MathF.Cos(phi), cosT, sinT * MathF.Sin(phi));
                Vector3 radiance = sky.Evaluate(dir) * scale;

                eUp += radiance * (cosT * dOmega);
                AccumulateBasis(sh9, dir, radiance, dOmega);
            }
        }

        groundRadiance = groundAlbedo * (eUp / MathF.PI);

        // Lower hemisphere constant ground radiance integration
        for (int t = 0; t < thetaSteps; t++)
        {
            float cosT = (t + 0.5f) / thetaSteps;
            float sinT = MathF.Sqrt(MathF.Max(0f, 1f - cosT * cosT));

            for (int p = 0; p < phiSteps; p++)
            {
                float phi = (p + 0.5f) * dPhi;
                Vector3 dir = new(sinT * MathF.Cos(phi), -cosT, sinT * MathF.Sin(phi));
                AccumulateBasis(sh9, dir, groundRadiance, dOmega);
            }
        }

        // Apply cosine-lobe irradiance convolution factors (A0, A1, A2)
        sh9[0] *= A0;
        sh9[1] *= A1;
        sh9[2] *= A1;
        sh9[3] *= A1;
        sh9[4] *= A2;
        sh9[5] *= A2;
        sh9[6] *= A2;
        sh9[7] *= A2;
        sh9[8] *= A2;
    }

    /// <summary>
    /// Projects a constant uniform radiance over the full sphere into 9 irradiance-convolved SH coefficients.
    /// </summary>
    public static void ProjectConstant(Vector3 radiance, Span<Vector4> sh9)
    {
        if (sh9.Length < 9)
        {
            throw new ArgumentException("Destination span must hold at least 9 Vector4 elements.", nameof(sh9));
        }

        sh9[..9].Clear();

        const int phiSteps = 32;
        const int thetaSteps = 32;
        const float dPhi = (2.0f * MathF.PI) / phiSteps;
        const float dOmega = dPhi / thetaSteps;

        for (int t = 0; t < thetaSteps; t++)
        {
            float cosT = (t + 0.5f) / thetaSteps;
            float sinT = MathF.Sqrt(MathF.Max(0f, 1f - cosT * cosT));

            for (int p = 0; p < phiSteps; p++)
            {
                float phi = (p + 0.5f) * dPhi;
                float x = sinT * MathF.Cos(phi);
                float z = sinT * MathF.Sin(phi);
                AccumulateBasis(sh9, new Vector3(x, cosT, z), radiance, dOmega);
                AccumulateBasis(sh9, new Vector3(x, -cosT, z), radiance, dOmega);
            }
        }

        sh9[0] *= A0;
        sh9[1] *= A1;
        sh9[2] *= A1;
        sh9[3] *= A1;
        sh9[4] *= A2;
        sh9[5] *= A2;
        sh9[6] *= A2;
        sh9[7] *= A2;
        sh9[8] *= A2;
    }

    /// <summary>
    /// Evaluates irradiance for a surface normal from 9 irradiance-convolved L2 spherical harmonics coefficients.
    /// </summary>
    public static Vector3 EvaluateIrradiance(ReadOnlySpan<Vector4> sh9, Vector3 normal)
    {
        Vector3 n = Vector3.Normalize(normal);
        Vector4 result =
            sh9[0] * Y00 +
            sh9[1] * (Y1 * n.Y) +
            sh9[2] * (Y1 * n.Z) +
            sh9[3] * (Y1 * n.X) +
            sh9[4] * (Y2_0 * n.X * n.Y) +
            sh9[5] * (Y2_0 * n.Y * n.Z) +
            sh9[6] * (Y2_2 * (3.0f * n.Z * n.Z - 1.0f)) +
            sh9[7] * (Y2_0 * n.X * n.Z) +
            sh9[8] * (Y2_4 * (n.X * n.X - n.Y * n.Y));

        return new Vector3(
            System.Math.Max(result.X, 0.0f),
            System.Math.Max(result.Y, 0.0f),
            System.Math.Max(result.Z, 0.0f));
    }

    private static void AccumulateBasis(Span<Vector4> sh9, Vector3 d, Vector3 radiance, float dOmega)
    {
        Vector4 rad = new(radiance * dOmega, 0.0f);
        sh9[0] += rad * Y00;
        sh9[1] += rad * (Y1 * d.Y);
        sh9[2] += rad * (Y1 * d.Z);
        sh9[3] += rad * (Y1 * d.X);
        sh9[4] += rad * (Y2_0 * d.X * d.Y);
        sh9[5] += rad * (Y2_0 * d.Y * d.Z);
        sh9[6] += rad * (Y2_2 * (3.0f * d.Z * d.Z - 1.0f));
        sh9[7] += rad * (Y2_0 * d.X * d.Z);
        sh9[8] += rad * (Y2_4 * (d.X * d.X - d.Y * d.Y));
    }
}
