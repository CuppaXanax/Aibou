namespace Aibou.Audio;

/// <summary>
/// Represents an opaque generation-tagged handle to an active playback voice in an <see cref="IAudioDevice"/> voice pool.
/// </summary>
public readonly record struct VoiceHandle(uint Value)
{
    /// <summary>
    /// Gets an invalid voice handle.
    /// </summary>
    public static VoiceHandle Invalid => default;

    /// <summary>
    /// Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not verify that the voice remains active in the pool.
    /// </summary>
    public bool IsValid => Value != 0;

    internal int SlotIndex => (int)((Value & 0xFFFFu) - 1u);
    internal ushort Generation => (ushort)(Value >> 16);

    internal static VoiceHandle Create(int slotIndex, ushort generation) =>
        new(((uint)generation << 16) | ((uint)(slotIndex + 1) & 0xFFFFu));
}
