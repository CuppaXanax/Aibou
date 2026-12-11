namespace Aibou.Audio;

/// <summary>
/// Represents an opaque handle to a decoded sound asset loaded into an <see cref="IAudioDevice"/>.
/// </summary>
public readonly record struct SoundHandle(uint Value)
{
    /// <summary>
    /// Gets an invalid sound handle.
    /// </summary>
    public static SoundHandle Invalid => default;

    /// <summary>
    /// Gets a value indicating whether this handle refers to a loaded sound.
    /// </summary>
    public bool IsValid => Value != 0;
}
