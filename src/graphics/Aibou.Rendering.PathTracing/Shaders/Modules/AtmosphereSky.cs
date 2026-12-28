using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

[ShaderModule("Aibou/AtmosphereSky")]
internal static partial class AtmosphereSky
{
    private const float EarthRadiusMeters = 6_360_000.0f;
    private const float AtmosphereHeightMeters = 100_000.0f;
    private const float RayleighScaleHeightMeters = 8_000.0f;
    private const float MieScaleHeightMeters = 1_200.0f;
    private const float Pi = 3.14159265f;
    private const int ViewSteps = 8;

    /// <summary>
    /// Evaluates a bounded single-scattering atmosphere in scene-linear nits. The direction and sun vector are
    /// interpreted in a local frame where positive Y is up.
    /// </summary>
    public static Float3 Radiance(
        Float3 direction,
        Float3 toSun,
        float solarLux,
        float altitudeMeters,
        float aerosol,
        float nightNits)
    {
        float directionLengthSquared = Dot(direction, direction);
        float sunLengthSquared = Dot(toSun, toSun);
        float night = Clamp(nightNits, 0.0f, 10000.0f);
        if (directionLengthSquared < 1e-8f || sunLengthSquared < 1e-8f)
        {
            return new Float3(night);
        }

        Float3 view = direction / Sqrt(directionLengthSquared);
        Float3 sun = toSun / Sqrt(sunLengthSquared);
        float lux = Clamp(solarLux, 0.0f, 200000.0f);
        float altitude = Clamp(altitudeMeters, 0.0f, 100000.0f);
        float aerosolAmount = Clamp(aerosol, 0.0f, 10.0f);
        Float3 rayleighScattering = new Float3(5.8e-6f, 1.35e-5f, 3.31e-5f);
        Float3 mieScattering = new Float3(2.1e-5f);

        Float3 position = new Float3(0.0f, EarthRadiusMeters + altitude, 0.0f);
        float radius = EarthRadiusMeters + altitude;
        float viewProjection = Dot(position, view);
        float topRadius = EarthRadiusMeters + AtmosphereHeightMeters;
        float topDistance = -viewProjection
            + Sqrt(Max(viewProjection * viewProjection + topRadius * topRadius - radius * radius, 0.0f));

        float groundDistance = -1.0f;
        float groundDiscriminant = viewProjection * viewProjection - (radius * radius - EarthRadiusMeters * EarthRadiusMeters);
        if (groundDiscriminant >= 0.0f)
        {
            float candidate = -viewProjection - Sqrt(groundDiscriminant);
            if (candidate >= 0.0f && viewProjection < 0.0f)
            {
                groundDistance = candidate;
            }
        }

        bool hitsGround = groundDistance >= 0.0f && groundDistance < topDistance;
        float pathLength = hitsGround ? groundDistance : topDistance;
        float rayleighDepth = 0.0f;
        float mieDepth = 0.0f;
        Float3 scattered = new Float3(0.0f);
        float cosineScattering = Clamp(Dot(view, sun), -1.0f, 1.0f);
        float rayleighPhase = 3.0f / (16.0f * Pi) * (1.0f + cosineScattering * cosineScattering);
        const float mieG = 0.76f;
        float mieDenominator = Max(1.0f + mieG * mieG - 2.0f * mieG * cosineScattering, 1e-4f);
        float miePhase = (1.0f - mieG * mieG) / (4.0f * Pi * mieDenominator * Sqrt(mieDenominator));

        for (int i = 0; i < ViewSteps; i++)
        {
            float startFraction = (float)(i * i) / (ViewSteps * ViewSteps);
            float endFraction = (float)((i + 1) * (i + 1)) / (ViewSteps * ViewSteps);
            float startDistance = pathLength * startFraction;
            float sampleLength = pathLength * (endFraction - startFraction);
            float distance = startDistance + sampleLength * 0.5f;
            Float3 samplePosition = position + view * distance;
            float sampleRadius = Sqrt(Max(Dot(samplePosition, samplePosition), 1.0f));
            float sampleAltitude = Max(sampleRadius - EarthRadiusMeters, 0.0f);
            float rayleighDensity = Exp(-sampleAltitude / RayleighScaleHeightMeters);
            float mieDensity = Exp(-sampleAltitude / MieScaleHeightMeters);
            Float3 sampleUp = samplePosition / sampleRadius;
            float sampleSunElevation = Dot(sampleUp, sun);
            Float3 sunTransmission = TransmittanceForSunRay(sampleSunElevation, sampleAltitude, aerosolAmount);

            Float3 viewTransmission = Exp(
                -(rayleighScattering * (rayleighDepth + 0.5f * rayleighDensity * sampleLength)
                  + mieScattering * ((mieDepth + 0.5f * mieDensity * sampleLength) * aerosolAmount)));
            Float3 localScattering =
                rayleighScattering * (rayleighDensity * rayleighPhase)
                + mieScattering * (mieDensity * aerosolAmount * miePhase);
            scattered += viewTransmission * sunTransmission * localScattering * (lux * sampleLength);

            rayleighDepth += rayleighDensity * sampleLength;
            mieDepth += mieDensity * sampleLength;
        }

        Float3 result = scattered + new Float3(night);
        if (hitsGround)
        {
            Float3 groundTransmission = Exp(
                -(rayleighScattering * rayleighDepth + mieScattering * (mieDepth * aerosolAmount)));
            result += groundTransmission * GroundRadiance(sun.y, 0.0f, aerosolAmount, lux, 0.0f);
        }

        float sunDotView = Dot(view, sun);
        if (sun.y > 0.0f && sunDotView >= 0.9999892f)
        {
            Float3 discTransmission = SunTransmittance(sun.y, altitude, aerosolAmount);
            float solarSolidAngle = Pi * 0.00465f * 0.00465f;
            result += discTransmission * (lux / solarSolidAngle);
        }

        return Max(result, new Float3(0.0f));
    }

    /// <summary>Returns the RGB atmospheric transmission of direct sunlight at the observer.</summary>
    public static Float3 SunTransmittance(float sunElevationSine, float altitudeMeters, float aerosol)
    {
        if (sunElevationSine <= 0.0f)
        {
            return new Float3(0.0f);
        }

        return TransmittanceForElevation(
            Clamp(sunElevationSine, 0.0f, 1.0f),
            Clamp(altitudeMeters, 0.0f, 100000.0f),
            Clamp(aerosol, 0.0f, 10.0f));
    }

    private static Float3 TransmittanceForElevation(float elevationSine, float altitudeMeters, float aerosol)
    {
        if (elevationSine <= 0.0f)
        {
            return new Float3(0.0f);
        }

        float radius = EarthRadiusMeters + altitudeMeters;
        float rayleighColumn = OpticalColumn(elevationSine, altitudeMeters, radius, RayleighScaleHeightMeters);
        float mieColumn = OpticalColumn(elevationSine, altitudeMeters, radius, MieScaleHeightMeters) * aerosol;
        Float3 rayleighScattering = new Float3(5.8e-6f, 1.35e-5f, 3.31e-5f);
        Float3 mieScattering = new Float3(2.1e-5f);
        return Exp(-(rayleighScattering * rayleighColumn + mieScattering * mieColumn));
    }

    private static Float3 TransmittanceForSunRay(float elevationSine, float altitudeMeters, float aerosol)
    {
        if (elevationSine >= 0.0f)
        {
            return TransmittanceForElevation(elevationSine, altitudeMeters, aerosol);
        }

        float radius = EarthRadiusMeters + altitudeMeters;
        float tangentRadius = radius * Sqrt(Max(1.0f - elevationSine * elevationSine, 0.0f));
        if (tangentRadius < EarthRadiusMeters)
        {
            return new Float3(0.0f);
        }

        float tangentAltitude = tangentRadius - EarthRadiusMeters;
        float rayleighColumn = TangentOpticalColumn(elevationSine, tangentAltitude, radius, RayleighScaleHeightMeters);
        float mieColumn = TangentOpticalColumn(elevationSine, tangentAltitude, radius, MieScaleHeightMeters) * aerosol;
        Float3 rayleighScattering = new Float3(5.8e-6f, 1.35e-5f, 3.31e-5f);
        Float3 mieScattering = new Float3(2.1e-5f);
        return Exp(-(rayleighScattering * rayleighColumn + mieScattering * mieColumn));
    }

    private static float OpticalColumn(float elevationSine, float altitudeMeters, float radius, float scaleHeight)
    {
        float curvature = Sqrt(Max(2.0f * scaleHeight / radius, 1e-8f));
        float slantDistance = 2.0f * scaleHeight
            / Max(elevationSine + Sqrt(elevationSine * elevationSine + curvature * curvature), 1e-4f);
        return slantDistance * Exp(-altitudeMeters / scaleHeight);
    }

    private static float TangentOpticalColumn(float elevationSine, float tangentAltitude, float radius, float scaleHeight)
    {
        float halfColumn = Sqrt(0.5f * Pi * radius * scaleHeight) * Exp(-tangentAltitude / scaleHeight);
        float approach = Saturate(-elevationSine * Sqrt(radius / (2.0f * scaleHeight)));
        return halfColumn * (1.0f + approach);
    }

    private static Float3 GroundRadiance(
        float sunElevationSine,
        float altitudeMeters,
        float aerosol,
        float solarLux,
        float night)
    {
        Float3 transmission = SunTransmittance(sunElevationSine, altitudeMeters, aerosol);
        return new Float3(night) + transmission * (solarLux * Max(sunElevationSine, 0.0f) * (0.15f / Pi));
    }
}
