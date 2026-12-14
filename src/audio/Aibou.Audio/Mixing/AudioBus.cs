using Aibou.Audio.Dsp;

namespace Aibou.Audio.Mixing;

/// <summary>
/// Represents a mixing bus with gain, mute/solo state, real-time RMS metering, and an ordered DSP effect chain.
/// </summary>
public sealed class AudioBus
{
    private readonly List<IAudioEffect> _effects = [];
    private float _volume = 1.0f;

    /// <summary>
    /// Gets the unique identifier of this mixing bus.
    /// </summary>
    public AudioBusId Id { get; }

    /// <summary>
    /// Gets the human-readable display name of this bus.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the identifier of the parent bus to which this bus routes its output.
    /// </summary>
    public AudioBusId ParentId { get; }

    /// <summary>
    /// Gets or sets the linear bus output gain in <c>[0, 4]</c>.
    /// </summary>
    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0.0f, 4.0f);
    }

    /// <summary>
    /// Gets or sets a value indicating whether this bus is muted.
    /// </summary>
    public bool Muted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this bus is soloed (silencing non-solo sibling buses).
    /// </summary>
    public bool Solo { get; set; }

    /// <summary>
    /// Gets the most recently measured RMS output level of this bus.
    /// </summary>
    public float CurrentRmsLevel { get; internal set; }

    /// <summary>
    /// Gets the most recently applied sidechain ducking gain scalar in <c>[0, 1]</c>.
    /// </summary>
    public float CurrentDuckGain { get; internal set; } = 1.0f;

    /// <summary>
    /// Gets the number of DSP effects attached to this bus.
    /// </summary>
    public int EffectCount => _effects.Count;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioBus"/> class.
    /// </summary>
    /// <param name="id">Unique bus identifier.</param>
    /// <param name="name">Human-readable bus name.</param>
    /// <param name="parentId">Parent bus identifier.</param>
    public AudioBus(AudioBusId id, string name, AudioBusId parentId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Id = id;
        Name = name;
        ParentId = parentId;
    }

    /// <summary>
    /// Appends a DSP effect to the end of this bus's processing chain.
    /// </summary>
    /// <param name="effect">Effect instance to attach.</param>
    public void AddEffect(IAudioEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (!_effects.Contains(effect))
        {
            _effects.Add(effect);
        }
    }

    /// <summary>
    /// Removes a previously attached DSP effect from this bus's processing chain.
    /// </summary>
    /// <param name="effect">Effect instance to remove.</param>
    /// <returns><see langword="true"/> if the effect was found and removed; otherwise <see langword="false"/>.</returns>
    public bool RemoveEffect(IAudioEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return _effects.Remove(effect);
    }

    internal void ProcessEffects(Span<float> interleavedStereo, int sampleRate)
    {
        for (int i = 0; i < _effects.Count; i++)
        {
            IAudioEffect effect = _effects[i];
            if (effect.Enabled)
            {
                effect.Process(interleavedStereo, sampleRate);
            }
        }
    }

    internal void ResetEffects()
    {
        for (int i = 0; i < _effects.Count; i++)
        {
            _effects[i].Reset();
        }
    }
}
