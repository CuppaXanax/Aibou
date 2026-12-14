namespace Aibou.Audio.Spatial;

/// <summary>
/// Specifies the distance roll-off curve used to attenuate 3D spatialized sound sources.
/// </summary>
public enum AudioAttenuationModel
{
    /// <summary>
    /// Linearly interpolates attenuation from <c>1</c> at minimum distance to <c>0</c> at maximum distance.
    /// </summary>
    Linear = 0,

    /// <summary>
    /// Physically inspired inverse-distance falloff normalized smoothly to reach <c>0</c> at maximum distance.
    /// </summary>
    InverseDistance = 1,

    /// <summary>
    /// Logarithmic attenuation curve providing perceptual loudness falloff across distance.
    /// </summary>
    Logarithmic = 2,

    /// <summary>
    /// Smooth cubic Hermite (smoothstep) roll-off with zero slope at both distance boundaries.
    /// </summary>
    SmoothRollOff = 3,
}
