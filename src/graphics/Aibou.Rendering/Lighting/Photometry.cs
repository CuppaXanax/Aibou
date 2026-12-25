namespace Aibou.Rendering.Lighting;

/// <summary>
/// Pure CPU conversions for physical point and spot light photometry.
/// </summary>
internal static class Photometry
{
    private const double FourPi = 4.0 * Math.PI;
    private const double TwoPi = 2.0 * Math.PI;

    /// <summary>Converts isotropic luminous flux in lumens to luminous intensity in candela.</summary>
    public static double LumensToIsotropicCandela(double fluxLumens)
    {
        ValidateFlux(fluxLumens);
        return fluxLumens / FourPi;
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

    private static void ValidateFlux(double fluxLumens)
    {
        if (!double.IsFinite(fluxLumens) || fluxLumens < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(fluxLumens), "Luminous flux must be finite and non-negative.");
        }
    }
}
