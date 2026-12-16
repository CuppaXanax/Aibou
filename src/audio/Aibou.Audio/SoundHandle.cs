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
    /// Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not verify that the sound remains loaded on the device.
    /// </summary>
    public bool IsValid => Value != 0;
}
