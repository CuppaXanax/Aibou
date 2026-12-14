using System.Numerics;

namespace Aibou.Audio.Spatial;

/// <summary>
/// Provides pure, zero-allocation 3D spatial audio math using a right-handed Y-up (<c>-Z</c> forward, <c>+X</c> right)
/// coordinate convention to compute equal-power stereo panning, distance attenuation, Doppler pitch shift, and occlusion cutoff.
/// </summary>
public static class SpatialAudioCalculator
{
    /// <summary>
    /// Speed of sound in air at room temperature in meters per second.
    /// </summary>
    public const float SpeedOfSound = 343.0f;

    /// <summary>
    /// Minimum clamped Doppler pitch multiplier.
    /// </summary>
    public const float MinDopplerPitch = 0.5f;

    /// <summary>
    /// Maximum clamped Doppler pitch multiplier.
    /// </summary>
    public const float MaxDopplerPitch = 2.0f;

    /// <summary>
    /// Low-pass cutoff frequency in Hertz when occlusion is zero.
    /// </summary>
    public const float UnoccludedCutoffHz = 20000.0f;

    /// <summary>
    /// Low-pass cutoff frequency in Hertz when occlusion is <c>1.0</c>.
    /// </summary>
    public const float FullyOccludedCutoffHz = 500.0f;

    /// <summary>
    /// Computes stereo panning, distance attenuation, Doppler pitch shift, and occlusion low-pass cutoff
    /// for a sound source relative to a 3D listener.
    /// </summary>
    /// <param name="listenerPosition">World-space listener position.</param>
    /// <param name="listenerRotation">World-space listener orientation (RH Y-up, <c>-Z</c> forward).</param>
    /// <param name="listenerVelocity">World-space listener velocity in meters per second.</param>
    /// <param name="sourcePosition">World-space sound source position.</param>
    /// <param name="sourceVelocity">World-space sound source velocity in meters per second.</param>
    /// <param name="minDistance">Reference distance within which attenuation is <c>1.0</c>.</param>
    /// <param name="maxDistance">Maximum audible distance at which attenuation reaches <c>0.0</c>.</param>
    /// <param name="attenuationModel">Distance attenuation curve model.</param>
    /// <param name="occlusion">Normalized acoustic occlusion factor in <c>[0, 1]</c>.</param>
    /// <param name="dopplerFactor">Doppler intensity scale (<c>0</c> disables Doppler shift, <c>1</c> is physically accurate).</param>
    public static SpatialAudioResult Compute(
        Vector3 listenerPosition,
        Quaternion listenerRotation,
        Vector3 listenerVelocity,
        Vector3 sourcePosition,
        Vector3 sourceVelocity,
        float minDistance = 1.0f,
        float maxDistance = 50.0f,
        AudioAttenuationModel attenuationModel = AudioAttenuationModel.InverseDistance,
        float occlusion = 0.0f,
        float dopplerFactor = 1.0f)
    {
        Vector3 toSource = sourcePosition - listenerPosition;
        float distance = toSource.Length();

        Quaternion normalizedRot = listenerRotation.LengthSquared() > 1e-8f
            ? Quaternion.Normalize(listenerRotation)
            : Quaternion.Identity;
        Vector3 listenerRight = Vector3.Transform(Vector3.UnitX, normalizedRot);

        float pan = 0.0f;
        Vector3 direction = Vector3.Zero;
        if (distance > 1e-5f)
        {
            direction = toSource / distance;
            pan = Math.Clamp(Vector3.Dot(direction, listenerRight), -1.0f, 1.0f);
        }

        // Equal-power stereo pan law: pan = -1 => (1, 0), pan = 0 => (0.707, 0.707), pan = +1 => (0, 1)
        float panAngle = (pan + 1.0f) * 0.25f * MathF.PI;
        float leftPan = MathF.Cos(panAngle);
        float rightPan = MathF.Sin(panAngle);

        float attenuation = ComputeAttenuation(distance, minDistance, maxDistance, attenuationModel);
        float doppler = ComputeDopplerPitch(direction, listenerVelocity, sourceVelocity, dopplerFactor);
        float cutoffHz = ComputeOcclusionCutoffHz(occlusion);

        return new SpatialAudioResult(
            LeftGain: leftPan * attenuation,
            RightGain: rightPan * attenuation,
            DistanceAttenuation: attenuation,
            DopplerPitchScale: doppler,
            OcclusionCutoffHz: cutoffHz);
    }

    /// <summary>
    /// Computes normalized distance attenuation in <c>[0, 1]</c> for the specified attenuation model.
    /// </summary>
    public static float ComputeAttenuation(
        float distance,
        float minDistance,
        float maxDistance,
        AudioAttenuationModel model)
    {
        float minD = MathF.Max(0.001f, minDistance);
        float maxD = MathF.Max(minD + 0.001f, maxDistance);

        if (distance <= minD)
        {
            return 1.0f;
        }

        if (distance >= maxD)
        {
            return 0.0f;
        }

        float t = (distance - minD) / (maxD - minD);
        switch (model)
        {
            case AudioAttenuationModel.Linear:
                return 1.0f - t;

            case AudioAttenuationModel.Logarithmic:
                return Math.Clamp(1.0f - MathF.Log(1.0f + t * 9.0f) / MathF.Log(10.0f), 0.0f, 1.0f);

            case AudioAttenuationModel.SmoothRollOff:
            {
                float u = 1.0f - t;
                return u * u * (3.0f - 2.0f * u);
            }

            case AudioAttenuationModel.InverseDistance:
            default:
            {
                float minOverMax = minD / maxD;
                float raw = minD / distance;
                return Math.Clamp((raw - minOverMax) / (1.0f - minOverMax), 0.0f, 1.0f);
            }
        }
    }

    /// <summary>
    /// Computes the occluded low-pass cutoff frequency in Hertz using exponential interpolation from
    /// <see cref="UnoccludedCutoffHz"/> down to <see cref="FullyOccludedCutoffHz"/>.
    /// </summary>
    public static float ComputeOcclusionCutoffHz(float occlusion)
    {
        float clamped = Math.Clamp(occlusion, 0.0f, 1.0f);
        if (clamped <= 0.0f)
        {
            return UnoccludedCutoffHz;
        }

        return UnoccludedCutoffHz * MathF.Pow(FullyOccludedCutoffHz / UnoccludedCutoffHz, clamped);
    }

    private static float ComputeDopplerPitch(
        Vector3 directionToSource,
        Vector3 listenerVelocity,
        Vector3 sourceVelocity,
        float dopplerFactor)
    {
        if (dopplerFactor <= 0.0f || directionToSource.LengthSquared() < 1e-8f)
        {
            return 1.0f;
        }

        // directionToSource points from listener toward source:
        // positive listener radial speed = approaching; negative source radial speed = approaching.
        float vListener = Vector3.Dot(listenerVelocity, directionToSource) * dopplerFactor;
        float vSource = Vector3.Dot(sourceVelocity, directionToSource) * dopplerFactor;

        float numerator = MathF.Max(1.0f, SpeedOfSound + vListener);
        float denominator = MathF.Max(1.0f, SpeedOfSound + vSource);
        return Math.Clamp(numerator / denominator, MinDopplerPitch, MaxDopplerPitch);
    }
}
