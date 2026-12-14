namespace Aibou.Animation.Curves;

/// <summary>
/// Represents a time-stamped cue event stored on an <see cref="AnimationTimeline"/> (for audio triggers, VFX bursts,
/// gameplay notifies, or frame scripting).
/// </summary>
/// <param name="Time">Time position in seconds at which the cue fires.</param>
/// <param name="Name">Cue identifier name.</param>
/// <param name="Tag">Optional integer tag or category code.</param>
/// <param name="Payload">Optional floating-point payload value.</param>
public readonly record struct AnimationCue(float Time, string Name, int Tag = 0, float Payload = 0f);
