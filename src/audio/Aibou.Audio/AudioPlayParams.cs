using System.Numerics;

namespace Aibou.Audio;

/// <summary>
/// Specifies playback gain, pitch, looping, and 3D spatialization parameters for <see cref="IAudioDevice.Play"/>.
/// </summary>
public readonly record struct AudioPlayParams(
    float Volume = 1.0f,
    float Pitch = 1.0f,
    bool Loop = false,
    bool Spatial = false,
    Vector3 Position = default,
    float MinDistance = 1.0f,
    float MaxDistance = 50.0f,
    float Pan = 0.0f)
{
    /// <summary>
    /// Gets the default non-spatial playback parameters (unit volume and pitch, non-looping).
    /// </summary>
    public static AudioPlayParams Default => new();
}
