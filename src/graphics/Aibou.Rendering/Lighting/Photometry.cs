using System.Numerics;

namespace Aibou.Rendering.Lighting;

/// <summary>Pure CPU conversions and validation for physical light photometry and color.</summary>
internal static class Photometry
{
    private const double FourPi = 4.0 * Math.PI;
    private const double TwoPi = 2.0 * Math.PI;
    private const float MinColorTemperatureKelvin = 1000.0f;
    private const float MaxColorTemperatureKelvin = 25000.0f;
    private const float MinSourceRadiusMeters = 1e-18f;
    private const float LuminanceRed = 0.2126f;
    private const float LuminanceGreen = 0.7152f;
    private const float LuminanceBlue = 0.0722f;

    /// <summary>Converts isotropic luminous flux in lumens to luminous intensity in candela.</summary>
    public static double LumensToIsotropicCandela(double fluxLumens)
    {
        ValidateFlux(fluxLumens);
        return fluxLumens / FourPi;
    }

    /// <summary>Converts point-source luminous intensity in candela to illuminance in lux.</summary>
    public static double CandelaToLux(double intensityCandela, double distanceMeters, double sourceRadiusMeters)
    {
        if (!double.IsFinite(intensityCandela) || intensityCandela < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(intensityCandela), "Luminous intensity must be finite and non-negative.");
        }

        double illuminanceLux = intensityCandela * InverseSquareAttenuation(distanceMeters, sourceRadiusMeters);
        if (!double.IsFinite(illuminanceLux))
        {
            throw new ArgumentOutOfRangeException(nameof(intensityCandela), "Candela and distance must produce finite illuminance.");
        }

        return illuminanceLux;
    }

    /// <summary>
    /// Converts spot luminous flux to peak candela for a smoothstep cosine profile.
    /// The profile is one inside the inner half-angle, transitions from one to zero
    /// with smoothstep between the inner and outer cosine, and is zero outside the
    /// outer half-angle. Angles are in radians and the returned intensity is the
    /// peak value whose integral over solid angle equals <paramref name="fluxLumens"/>.
    /// </summary>
    public static double LumensToSmoothstepConePeakCandela(
        double fluxLumens,
        double innerHalfAngleRadians,
        double outerHalfAngleRadians)
    {
        ValidateFlux(fluxLumens);
        if (!double.IsFinite(innerHalfAngleRadians)
            || innerHalfAngleRadians < 0.0
            || !double.IsFinite(outerHalfAngleRadians)
            || outerHalfAngleRadians > Math.PI
            || outerHalfAngleRadians <= innerHalfAngleRadians)
        {
            throw new ArgumentOutOfRangeException(
                nameof(outerHalfAngleRadians),
                "Cone half-angles must satisfy 0 <= inner < outer <= pi radians.");
        }

        if (fluxLumens == 0.0)
        {
            return 0.0;
        }

        double transitionIntegral =
            Math.Sin((innerHalfAngleRadians + outerHalfAngleRadians) * 0.5)
            * Math.Sin((outerHalfAngleRadians - innerHalfAngleRadians) * 0.5);
        double innerCoreIntegral = 2.0 * Math.Sin(innerHalfAngleRadians * 0.5) * Math.Sin(innerHalfAngleRadians * 0.5);
        double integratedProfile = innerCoreIntegral + transitionIntegral;
        double peakCandela = fluxLumens / (TwoPi * integratedProfile);
        if (!double.IsFinite(peakCandela))
        {
            throw new ArgumentOutOfRangeException(
                nameof(outerHalfAngleRadians),
                "Cone angles and flux must produce a finite peak intensity.");
        }

        return peakCandela;
    }

    /// <summary>
    /// Returns the inverse-square distance multiplier, clamping distance to the
    /// finite source radius: <c>1 / max(distance, sourceRadius)^2</c>. Range
    /// attenuation is intentionally separate.
    /// </summary>
    public static double InverseSquareAttenuation(double distanceMeters, double sourceRadiusMeters)
    {
        if (!double.IsFinite(distanceMeters) || distanceMeters < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(distanceMeters), "Distance must be finite and non-negative.");
        }

        if (!double.IsFinite(sourceRadiusMeters) || sourceRadiusMeters <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceRadiusMeters), "Source radius must be finite and positive.");
        }

        double effectiveDistance = Math.Max(distanceMeters, sourceRadiusMeters);
        double attenuation = 1.0 / effectiveDistance / effectiveDistance;
        if (!double.IsFinite(attenuation))
        {
            throw new ArgumentOutOfRangeException(
                nameof(sourceRadiusMeters),
                "Distance and source radius must produce a finite inverse-square multiplier.");
        }

        return attenuation;
    }

    /// <summary>
    /// Returns the squared smooth range fade, independent of photometric distance attenuation.
    /// The fade is one at the source and reaches zero at or beyond <paramref name="rangeMeters"/>.
    /// </summary>
    public static double RangeAttenuation(double distanceMeters, double rangeMeters)
    {
        if (!double.IsFinite(distanceMeters) || distanceMeters < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(distanceMeters), "Distance must be finite and non-negative.");
        }

        if (!double.IsFinite(rangeMeters) || rangeMeters <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(rangeMeters), "Range must be finite and positive.");
        }

        double ratio = distanceMeters / rangeMeters;
        if (ratio >= 1.0)
        {
            return 0.0;
        }

        double fade = 1.0 - ratio * ratio;
        return fade * fade;
    }

    /// <summary>
    /// Normalizes a linear Rec.709 RGB color to unit photometric luminance using the Rec.709 Y coefficients.
    /// </summary>
    public static Vector3 NormalizeChromaticityToUnitLuminance(Vector3 linearRgb)
    {
        if (!float.IsFinite(linearRgb.X) || !float.IsFinite(linearRgb.Y) || !float.IsFinite(linearRgb.Z)
            || linearRgb.X < 0.0f || linearRgb.Y < 0.0f || linearRgb.Z < 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(linearRgb), "Linear RGB chromaticity must be finite and non-negative.");
        }

        float luminance = Luminance(linearRgb);
        if (!float.IsFinite(luminance) || luminance <= 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(linearRgb), "Chromaticity must have positive luminance.");
        }

        return linearRgb / luminance;
    }

    /// <summary>
    /// Converts correlated color temperature to unit-Y linear Rec.709 RGB.
    /// The input range is 1000 K through 25000 K; the conversion follows the CIE
    /// daylight/Planckian-locus polynomial approximation and clips out-of-gamut
    /// negative RGB components before normalizing luminance.
    /// </summary>
    public static Vector3 KelvinToLinearRgb(float kelvin)
    {
        if (!float.IsFinite(kelvin) || kelvin < MinColorTemperatureKelvin || kelvin > MaxColorTemperatureKelvin)
        {
            throw new ArgumentOutOfRangeException(
                nameof(kelvin),
                $"Color temperature must be finite and between {MinColorTemperatureKelvin} K and {MaxColorTemperatureKelvin} K.");
        }

        double t = kelvin;
        double x = t <= 4000.0
            ? -0.2661239e9 / (t * t * t) - 0.2343580e6 / (t * t) + 0.8776956e3 / t + 0.179910
            : -3.0258469e9 / (t * t * t) + 2.1070379e6 / (t * t) + 0.2226347e3 / t + 0.240390;
        double y = t <= 2222.0
            ? -1.1063814 * x * x * x - 1.34811020 * x * x + 2.18555832 * x - 0.20219683
            : t <= 4000.0
                ? -0.9549476 * x * x * x - 1.37418593 * x * x + 2.09137015 * x - 0.16748867
                : 3.0817580 * x * x * x - 5.87338670 * x * x + 3.75112997 * x - 0.37001483;

        if (!double.IsFinite(x) || !double.IsFinite(y) || y <= 0.0 || x <= 0.0 || x + y >= 1.0)
        {
            throw new ArgumentOutOfRangeException(nameof(kelvin), "Color temperature did not produce a valid chromaticity.");
        }

        double z = 1.0 - x - y;
        double X = x / y;
        double Z = z / y;
        var linearRgb = new Vector3(
            (float)(3.2406 * X - 1.5372 - 0.4986 * Z),
            (float)(-0.9689 * X + 1.8758 + 0.0415 * Z),
            (float)(0.0557 * X - 0.2040 + 1.0570 * Z));
        linearRgb = Vector3.Max(linearRgb, Vector3.Zero);
        return NormalizeChromaticityToUnitLuminance(linearRgb);
    }

    /// <summary>
    /// Selects and normalizes an explicit linear RGB chromaticity or a color-temperature-derived chromaticity.
    /// A zero color temperature selects <paramref name="linearRgb"/>.
    /// </summary>
    public static Vector3 ResolveUnitLuminanceColor(Vector3 linearRgb, float colorTemperatureKelvin)
    {
        if (colorTemperatureKelvin == 0.0f)
        {
            return NormalizeChromaticityToUnitLuminance(linearRgb);
        }

        return KelvinToLinearRgb(colorTemperatureKelvin);
    }

    internal static Vector3 ValidatePhysicalDirectional(
        Vector3 direction,
        float illuminanceLux,
        Vector3 linearRgb,
        float colorTemperatureKelvin)
    {
        ValidateDirection(direction, nameof(direction));
        ValidateIntensity(illuminanceLux, nameof(illuminanceLux));
        Vector3 color = ResolvePhysicalColor(linearRgb, colorTemperatureKelvin, illuminanceLux);
        ValidateScaledColor(color, illuminanceLux, 1.0);
        return color;
    }

    internal static Vector3 ValidatePhysicalLocal(
        Vector3 position,
        Vector3 direction,
        float rangeMeters,
        float intensityCandela,
        Vector3 linearRgb,
        float colorTemperatureKelvin,
        float sourceRadiusMeters,
        bool isSpot,
        float innerCosAngle,
        float outerCosAngle)
    {
        ValidateVector(position, nameof(position));
        if (isSpot)
        {
            ValidateDirection(direction, nameof(direction));
            if (!float.IsFinite(innerCosAngle) || !float.IsFinite(outerCosAngle)
                || innerCosAngle < -1.0f || innerCosAngle > 1.0f
                || outerCosAngle < -1.0f || outerCosAngle > 1.0f
                || innerCosAngle <= outerCosAngle)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(innerCosAngle),
                    "Spot cone cosines must be finite and satisfy -1 <= outer < inner <= 1.");
            }
        }

        if (!float.IsFinite(rangeMeters) || rangeMeters <= 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(rangeMeters), "Range must be finite and positive.");
        }

        ValidateIntensity(intensityCandela, nameof(intensityCandela));
        if (!float.IsFinite(sourceRadiusMeters) || sourceRadiusMeters < MinSourceRadiusMeters)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sourceRadiusMeters),
                $"Source radius must be finite and at least {MinSourceRadiusMeters} metres.");
        }

        Vector3 color = ResolvePhysicalColor(linearRgb, colorTemperatureKelvin, intensityCandela);
        ValidateScaledColor(color, intensityCandela, sourceRadiusMeters * (double)sourceRadiusMeters);
        return color;
    }

    private static Vector3 ResolvePhysicalColor(Vector3 linearRgb, float colorTemperatureKelvin, float intensity)
    {
        if (intensity == 0.0f && colorTemperatureKelvin == 0.0f && linearRgb == Vector3.Zero)
        {
            return Vector3.Zero;
        }

        return ResolveUnitLuminanceColor(linearRgb, colorTemperatureKelvin);
    }

    private static void ValidateScaledColor(Vector3 color, double intensity, double distanceSquared)
    {
        double scale = intensity / distanceSquared;
        double maxChannel = Math.Max(color.X, Math.Max(color.Y, color.Z));
        if (!double.IsFinite(scale) || !double.IsFinite(scale * maxChannel) || scale * maxChannel > float.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(intensity), "Photometric values must produce finite GPU radiance.");
        }
    }

    private static void ValidateDirection(Vector3 direction, string parameterName)
    {
        ValidateVector(direction, parameterName);
        float lengthSquared = direction.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-8f)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Direction must have finite, non-zero length.");
        }
    }

    private static void ValidateVector(Vector3 value, string parameterName)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentOutOfRangeException(parameterName, "Vector components must be finite.");
        }
    }

    private static void ValidateIntensity(float intensity, string parameterName)
    {
        if (!float.IsFinite(intensity) || intensity < 0.0f)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Photometric intensity must be finite and non-negative.");
        }
    }

    private static float Luminance(Vector3 linearRgb) =>
        linearRgb.X * LuminanceRed + linearRgb.Y * LuminanceGreen + linearRgb.Z * LuminanceBlue;

    private static void ValidateFlux(double fluxLumens)
    {
        if (!double.IsFinite(fluxLumens) || fluxLumens < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(fluxLumens), "Luminous flux must be finite and non-negative.");
        }
    }
}
