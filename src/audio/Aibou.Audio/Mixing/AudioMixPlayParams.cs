using System.Numerics;
using Aibou.Audio.Spatial;

namespace Aibou.Audio.Mixing;

/// <summary>
/// Specifies routing, priority, playback, 3D spatialization, velocity, and occlusion parameters for <see cref="AudioMixer.Play"/>.
/// </summary>
/// <param name="Bus">Target mixing bus (defaults to <see cref="AudioBusId.Master"/> if omitted).</param>
/// <param name="Priority">Voice eviction priority when the voice pool is full.</param>
/// <param name="Volume">Linear voice gain multiplier.</param>
/// <param name="Pitch">Playback pitch ratio (<c>1.0</c> is normal speed).</param>
/// <param name="Loop">Whether playback loops seamlessly upon reaching the end of the PCM buffer.</param>
/// <param name="Spatial">Whether 3D spatial panning, distance attenuation, and Doppler shift are enabled.</param>
/// <param name="Position">Initial world-space 3D emitter position.</param>
/// <param name="Velocity">Initial world-space 3D emitter velocity in meters per second.</param>
/// <param name="MinDistance">Reference distance within which attenuation remains <c>1.0</c>.</param>
/// <param name="MaxDistance">Maximum audible distance at which attenuation reaches <c>0.0</c>.</param>
/// <param name="Occlusion">Normalized acoustic occlusion factor in <c>[0, 1]</c>.</param>
/// <param name="Attenuation">Distance attenuation roll-off model.</param>
public readonly record struct AudioMixPlayParams(
    AudioBusId Bus = default,
    AudioVoicePriority Priority = AudioVoicePriority.Normal,
    float Volume = 1.0f,
    float Pitch = 1.0f,
    bool Loop = false,
    bool Spatial = false,
    Vector3 Position = default,
    Vector3 Velocity = default,
    float MinDistance = 1.0f,
    float MaxDistance = 50.0f,
    float Occlusion = 0.0f,
    AudioAttenuationModel Attenuation = AudioAttenuationModel.InverseDistance)
{
    /// <summary>
    /// Gets the default playback parameters routed to <see cref="AudioBusId.Sfx"/> at normal priority.
    /// </summary>
    public static AudioMixPlayParams Default => new(Bus: AudioBusId.Sfx);
}
