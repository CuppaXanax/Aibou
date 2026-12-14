namespace Aibou.Audio.Spatial;

/// <summary>
/// Represents the computed stereo gains, distance attenuation, Doppler pitch ratio, and occlusion
/// low-pass cutoff frequency for a 3D spatialized sound source relative to an audio listener.
/// </summary>
/// <param name="LeftGain">Final left-channel linear gain including panning and distance attenuation.</param>
/// <param name="RightGain">Final right-channel linear gain including panning and distance attenuation.</param>
/// <param name="DistanceAttenuation">Distance attenuation scalar in <c>[0, 1]</c>.</param>
/// <param name="DopplerPitchScale">Clamped Doppler pitch multiplier.</param>
/// <param name="OcclusionCutoffHz">Effective low-pass cutoff frequency in Hertz derived from occlusion.</param>
public readonly record struct SpatialAudioResult(
    float LeftGain,
    float RightGain,
    float DistanceAttenuation,
    float DopplerPitchScale,
    float OcclusionCutoffHz);
