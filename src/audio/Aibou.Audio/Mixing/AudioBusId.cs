namespace Aibou.Audio.Mixing;

/// <summary>
/// Identifies a logical mixing bus within an <see cref="AudioMixer"/> hierarchy.
/// </summary>
/// <param name="Value">Numeric bus identifier.</param>
public readonly record struct AudioBusId(int Value)
{
    /// <summary>
    /// Gets the root master output bus identifier.
    /// </summary>
    public static AudioBusId Master => new(0);

    /// <summary>
    /// Gets the built-in background music bus identifier.
    /// </summary>
    public static AudioBusId Music => new(1);

    /// <summary>
    /// Gets the built-in sound effects bus identifier.
    /// </summary>
    public static AudioBusId Sfx => new(2);

    /// <summary>
    /// Gets the built-in dialogue and voice-acting bus identifier.
    /// </summary>
    public static AudioBusId Voice => new(3);

    /// <summary>
    /// Gets the built-in environmental ambience bus identifier.
    /// </summary>
    public static AudioBusId Ambience => new(4);

    /// <summary>
    /// Gets the built-in user interface sound bus identifier.
    /// </summary>
    public static AudioBusId Ui => new(5);
}
