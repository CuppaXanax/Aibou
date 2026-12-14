namespace Aibou.Audio.Mixing;

/// <summary>
/// Configures an automatic sidechain ducking rule where signal energy on <paramref name="SourceBus"/>
/// smoothly attenuates <paramref name="TargetBus"/> (for example, ducking music while dialogue plays).
/// </summary>
/// <param name="SourceBus">Sidechain trigger bus whose RMS level activates ducking.</param>
/// <param name="TargetBus">Destination bus attenuated when <paramref name="SourceBus"/> exceeds the threshold.</param>
/// <param name="DuckGain">Target linear gain applied to <paramref name="TargetBus"/> while ducked, in <c>[0, 1]</c>.</param>
/// <param name="ThresholdLinear">Linear RMS level threshold on <paramref name="SourceBus"/> that engages ducking.</param>
/// <param name="AttackSeconds">Time constant in seconds for engaging ducking attenuation.</param>
/// <param name="ReleaseSeconds">Time constant in seconds for recovering back to unity gain.</param>
public readonly record struct AudioDuckingRule(
    AudioBusId SourceBus,
    AudioBusId TargetBus,
    float DuckGain = 0.35f,
    float ThresholdLinear = 0.02f,
    float AttackSeconds = 0.05f,
    float ReleaseSeconds = 0.3f);
