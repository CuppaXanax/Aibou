namespace Aibou.Audio.Mixing;

/// <summary>
/// Specifies voice eviction priority when an <see cref="AudioMixer"/> voice pool reaches capacity.
/// </summary>
public enum AudioVoicePriority
{
    /// <summary>
    /// Lowest priority; evicted first when voice slots are full (e.g. distant footsteps or subtle debris).
    /// </summary>
    Low = 0,

    /// <summary>
    /// Standard gameplay priority for general sound effects.
    /// </summary>
    Normal = 1,

    /// <summary>
    /// Elevated priority for key combat feedback, player actions, or cues.
    /// </summary>
    High = 2,

    /// <summary>
    /// Highest priority; never stolen when any lower-priority voice exists (e.g. dialogue or music stems).
    /// </summary>
    Critical = 3,
}
