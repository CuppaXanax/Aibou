namespace Aibou.Audio.Dsp;

/// <summary>
/// Specifies the frequency response shape of a <see cref="BiquadFilterEffect"/>.
/// </summary>
public enum BiquadFilterMode
{
    /// <summary>
    /// Attenuates frequencies above the cutoff frequency (useful for wall occlusion and underwater muffling).
    /// </summary>
    LowPass = 0,

    /// <summary>
    /// Attenuates frequencies below the cutoff frequency (useful for removing rumble or thinning distant sounds).
    /// </summary>
    HighPass = 1,

    /// <summary>
    /// Passes frequencies near the cutoff frequency while attenuating lows and highs (useful for radio voice filters).
    /// </summary>
    BandPass = 2,

    /// <summary>
    /// Boosts or cuts frequencies below the cutoff frequency by <see cref="BiquadFilterEffect.GainDb"/>.
    /// </summary>
    LowShelf = 3,

    /// <summary>
    /// Boosts or cuts frequencies above the cutoff frequency by <see cref="BiquadFilterEffect.GainDb"/>.
    /// </summary>
    HighShelf = 4,
}
