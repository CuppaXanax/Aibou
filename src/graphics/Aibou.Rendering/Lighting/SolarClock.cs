using System.Numerics;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Shaders;

namespace Aibou.Rendering.Lighting;

/// <summary>Converts local solar time and date into sun lighting for a scene.</summary>
public static class SolarClock
{
    private const float AxialTiltDegrees = 23.4397f;
    private const float YearLengthDays = 365.2422f;
    private const float LuminanceRed = 0.2126f;
    private const float LuminanceGreen = 0.7152f;
    private const float LuminanceBlue = 0.0722f;
    private const float TwilightStartSine = -0.08715574f;
    private const float TwilightEndSine = 0.08715574f;

    /// <summary>
    /// Returns a normalized world-space vector from the observer toward the sun.
    /// Local solar time is wrapped to [0, 24); +X is east, +Y is up, and -Z is north.
    /// </summary>
    public static Vector3 DirectionToSun(float solarHour, float latitudeDegrees, int dayOfYear)
    {
        if (!float.IsFinite(solarHour))
        {
            throw new ArgumentOutOfRangeException(nameof(solarHour), "Solar time must be finite.");
        }

        if (!float.IsFinite(latitudeDegrees) || latitudeDegrees < -90f || latitudeDegrees > 90f)
        {
            throw new ArgumentOutOfRangeException(nameof(latitudeDegrees), "Latitude must be finite and between -90 and 90 degrees.");
        }

        if (dayOfYear is < 1 or > 366)
        {
            throw new ArgumentOutOfRangeException(nameof(dayOfYear), "Day of year must be between 1 and 366.");
        }

        float wrappedHour = solarHour % 24f;
        if (wrappedHour < 0f)
        {
            wrappedHour += 24f;
        }

        float latitude = DegreesToRadians(latitudeDegrees);
        float declination = DegreesToRadians(
            AxialTiltDegrees * MathF.Sin(2f * MathF.PI * (284f + dayOfYear) / YearLengthDays));
        float hourAngle = DegreesToRadians((wrappedHour - 12f) * 15f);

        float sinLatitude = MathF.Sin(latitude);
        float cosLatitude = MathF.Cos(latitude);
        float sinDeclination = MathF.Sin(declination);
        float cosDeclination = MathF.Cos(declination);
        float sinHourAngle = MathF.Sin(hourAngle);
        float cosHourAngle = MathF.Cos(hourAngle);

        float east = -cosDeclination * sinHourAngle;
        float north = cosLatitude * sinDeclination - sinLatitude * cosDeclination * cosHourAngle;
        float up = sinLatitude * sinDeclination + cosLatitude * cosDeclination * cosHourAngle;
        return Vector3.Normalize(new Vector3(east, up, -north));
    }

    /// <summary>
    /// Applies solar direction, atmospheric direct-light transmission, and day/night
    /// IBL scaling. The existing directional-light shadow matrix is left to the renderer's cascade fitter.
    /// </summary>
    public static void Apply(RenderScene scene, float solarHour, float latitudeDegrees, int dayOfYear)
    {
        ArgumentNullException.ThrowIfNull(scene);
        Vector3 toSun = DirectionToSun(solarHour, latitudeDegrees, dayOfYear);
        AtmosphereSettings atmosphere = scene.Atmosphere;
        atmosphere.Validate();

        float altitudeMeters = MathF.Max(scene.Camera.Position.Y - atmosphere.SeaLevel, 0f);
        if (!float.IsFinite(altitudeMeters))
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "Camera altitude must be finite.");
        }

        Float3 transmission = AtmosphereSky.SunTransmittance(toSun.Y, altitudeMeters, atmosphere.Aerosol);
        Vector3 transmittance = new(transmission.x, transmission.y, transmission.z);
        float luminance = Vector3.Dot(transmittance, new Vector3(LuminanceRed, LuminanceGreen, LuminanceBlue));
        float solarLux = atmosphere.SolarLux;

        DirectionalLight sun = scene.SunLight;
        sun.Direction = -toSun;
        sun.PhotometryMode = LightPhotometryMode.Physical;
        sun.ColorTemperatureKelvin = 0f;
        if (luminance > 0f)
        {
            sun.Color = transmittance / luminance;
            sun.Intensity = solarLux * luminance;
        }
        else
        {
            sun.Color = Vector3.Zero;
            sun.Intensity = 0f;
        }

        scene.SunLight = sun;

        // Use the configured daytime value as the baseline on every call so repeated updates never compound.
        float daylight = SmoothStep(TwilightStartSine, TwilightEndSine, toSun.Y);
        SkyAtmosphere sky = scene.Sky;
        sky.IblIntensity = atmosphere.DayIblIntensity * daylight;
        scene.Sky = sky;
    }

    private static float DegreesToRadians(float degrees) => degrees * (MathF.PI / 180f);

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
