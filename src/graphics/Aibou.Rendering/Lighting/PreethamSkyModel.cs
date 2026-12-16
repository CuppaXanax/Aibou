using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Evaluates the Preetham (1999) analytical physical sky radiance model in CIE Yxy and linear sRGB color spaces.
/// </summary>
public struct PreethamSkyModel
{
    /// <summary>Perez coefficient A for (Y, x, y).</summary>
    public Vector3 PerezA;

    /// <summary>Perez coefficient B for (Y, x, y).</summary>
    public Vector3 PerezB;

    /// <summary>Perez coefficient C for (Y, x, y).</summary>
    public Vector3 PerezC;

    /// <summary>Perez coefficient D for (Y, x, y).</summary>
    public Vector3 PerezD;

    /// <summary>Perez coefficient E for (Y, x, y).</summary>
    public Vector3 PerezE;

    /// <summary>Zenith luminance and chromaticity (Y, x, y).</summary>
    public Vector3 ZenithYxy;

    /// <summary>Clamped unit vector pointing toward the sun used for Perez evaluation.</summary>
    public Vector3 SunToward;

    /// <summary>Sun zenith angle in radians.</summary>
    public float SunZenithRadians;

    /// <summary>Smooth twilight attenuation factor in [0, 1].</summary>
    public float TwilightFade;

    /// <summary>
    /// Computes Preetham Perez sky coefficients for the given sun direction and atmospheric turbidity.
    /// </summary>
    public static PreethamSkyModel Compute(Vector3 sunToward, float turbidity)
    {
        Vector3 sun = sunToward.LengthSquared() > 1e-8f ? Vector3.Normalize(sunToward) : Vector3.UnitY;
        float t = System.Math.Clamp(turbidity, 1.7f, 10.0f);

        // Smooth fade to 0 between 0 deg and -6 deg elevation
        const float minFadeSin = -0.10452846f; // sin(-6 deg)
        float fade;
        if (sun.Y >= 0.0f)
        {
            fade = 1.0f;
        }
        else if (sun.Y <= minFadeSin)
        {
            fade = 0.0f;
        }
        else
        {
            float u = (sun.Y - minFadeSin) / (0.0f - minFadeSin);
            fade = u * u * (3.0f - 2.0f * u);
        }

        // Clamp sun elevation to >= 0.5 deg to prevent Perez horizon singularity
        const float minElevSin = 0.008726535f; // sin(0.5 deg)
        Vector3 clampedSun = sun;
        if (clampedSun.Y < minElevSin)
        {
            float horizLen = MathF.Sqrt(clampedSun.X * clampedSun.X + clampedSun.Z * clampedSun.Z);
            float targetHoriz = MathF.Sqrt(1.0f - minElevSin * minElevSin);
            if (horizLen > 1e-6f)
            {
                float s = targetHoriz / horizLen;
                clampedSun = new Vector3(clampedSun.X * s, minElevSin, clampedSun.Z * s);
            }
            else
            {
                clampedSun = new Vector3(targetHoriz, minElevSin, 0.0f);
            }
        }

        float thetaS = MathF.Acos(System.Math.Clamp(clampedSun.Y, minElevSin, 1.0f));
        float thetaS2 = thetaS * thetaS;
        float thetaS3 = thetaS2 * thetaS;
        float t2 = t * t;

        float chi = (4.0f / 9.0f - t / 120.0f) * (MathF.PI - 2.0f * thetaS);
        float zenithY = (4.0453f * t - 4.9710f) * MathF.Tan(chi) - 0.2155f * t + 2.4192f;
        zenithY = System.Math.Max(zenithY, 0.001f);

        float zenithX =
            (0.00166f * thetaS3 - 0.00375f * thetaS2 + 0.00209f * thetaS) * t2 +
            (-0.02903f * thetaS3 + 0.06377f * thetaS2 - 0.03202f * thetaS + 0.00394f) * t +
            (0.11693f * thetaS3 - 0.21196f * thetaS2 + 0.06052f * thetaS + 0.25886f);

        float zenithYChrom =
            (0.00275f * thetaS3 - 0.00610f * thetaS2 + 0.00317f * thetaS) * t2 +
            (-0.04214f * thetaS3 + 0.08970f * thetaS2 - 0.04153f * thetaS + 0.00516f) * t +
            (0.15346f * thetaS3 - 0.26756f * thetaS2 + 0.06670f * thetaS + 0.26688f);

        return new PreethamSkyModel
        {
            PerezA = new Vector3(0.17872f * t - 1.46303f, -0.01925f * t - 0.25922f, -0.01669f * t - 0.26078f),
            PerezB = new Vector3(-0.35540f * t + 0.42749f, -0.06651f * t + 0.00081f, -0.09495f * t + 0.00921f),
            PerezC = new Vector3(-0.02266f * t + 5.32505f, -0.00041f * t + 0.21247f, -0.00792f * t + 0.21023f),
            PerezD = new Vector3(0.12064f * t - 2.57705f, -0.06409f * t - 0.89887f, -0.04405f * t - 1.65369f),
            PerezE = new Vector3(-0.06696f * t + 0.37027f, -0.00325f * t + 0.04517f, -0.01092f * t + 0.05291f),
            ZenithYxy = new Vector3(zenithY, System.Math.Clamp(zenithX, 0.05f, 0.7f), System.Math.Clamp(zenithYChrom, 0.05f, 0.7f)),
            SunToward = clampedSun,
            SunZenithRadians = thetaS,
            TwilightFade = fade
        };
    }

    /// <summary>
    /// Evaluates linear RGB sky radiance (excluding the solar disk) for a unit view direction.
    /// </summary>
    public readonly Vector3 Evaluate(Vector3 dir)
    {
        if (TwilightFade <= 0.0f)
        {
            return Vector3.Zero;
        }

        Vector3 d = dir.LengthSquared() > 1e-8f ? Vector3.Normalize(dir) : Vector3.UnitY;
        float cosTheta = System.Math.Max(d.Y, 0.01f);
        float cosGamma = System.Math.Clamp(Vector3.Dot(d, SunToward), -1.0f, 1.0f);
        float gamma = MathF.Acos(cosGamma);
        float cosThetaS = System.Math.Clamp(SunToward.Y, 0.008726535f, 1.0f);

        Vector3 fDir = EvalPerez(cosTheta, gamma, cosGamma);
        Vector3 fZenith = EvalPerez(1.0f, SunZenithRadians, cosThetaS);

        float yLum = ZenithYxy.X * (fDir.X / System.Math.Max(fZenith.X, 1e-4f));
        float xChrom = ZenithYxy.Y * (fDir.Y / System.Math.Max(fZenith.Y, 1e-4f));
        float yChrom = ZenithYxy.Z * (fDir.Z / System.Math.Max(fZenith.Z, 1e-4f));

        yLum = System.Math.Max(yLum, 0.0f);
        yChrom = System.Math.Max(yChrom, 1e-4f);

        // Yxy -> CIE XYZ
        float X = (xChrom / yChrom) * yLum;
        float Y = yLum;
        float Z = ((1.0f - xChrom - yChrom) / yChrom) * yLum;

        // CIE XYZ -> linear sRGB (Rec.709 D65)
        float r = 3.2404542f * X - 1.5371385f * Y - 0.4985314f * Z;
        float g = -0.9692660f * X + 1.8760108f * Y + 0.0415560f * Z;
        float b = 0.0556434f * X - 0.2040259f * Y + 1.0572252f * Z;

        return new Vector3(
            System.Math.Max(r, 0.0f) * TwilightFade,
            System.Math.Max(g, 0.0f) * TwilightFade,
            System.Math.Max(b, 0.0f) * TwilightFade);
    }

    private readonly Vector3 EvalPerez(float cosTheta, float gamma, float cosGamma)
    {
        float invCos = 1.0f / System.Math.Max(cosTheta, 0.01f);
        float cosGamma2 = cosGamma * cosGamma;

        float fx = (1.0f + PerezA.X * MathF.Exp(PerezB.X * invCos)) * (1.0f + PerezC.X * MathF.Exp(PerezD.X * gamma) + PerezE.X * cosGamma2);
        float fy = (1.0f + PerezA.Y * MathF.Exp(PerezB.Y * invCos)) * (1.0f + PerezC.Y * MathF.Exp(PerezD.Y * gamma) + PerezE.Y * cosGamma2);
        float fz = (1.0f + PerezA.Z * MathF.Exp(PerezB.Z * invCos)) * (1.0f + PerezC.Z * MathF.Exp(PerezD.Z * gamma) + PerezE.Z * cosGamma2);
        return new Vector3(fx, fy, fz);
    }
}
