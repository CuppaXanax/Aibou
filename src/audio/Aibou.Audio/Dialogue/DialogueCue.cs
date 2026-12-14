namespace Aibou.Audio.Dialogue;

/// <summary>
/// Describes a voiced dialogue line submitted to a <see cref="DialogueManager"/>.
/// </summary>
/// <param name="LineId">Unique identifier of the dialogue line.</param>
/// <param name="Sound">Loaded sound asset handle to trigger when playback starts.</param>
/// <param name="Priority">Numeric priority used by <see cref="DialogueInterruptPolicy.InterruptLowerPriority"/>.</param>
/// <param name="InterruptPolicy">Behavior when another dialogue line is already active.</param>
/// <param name="DurationSeconds">Expected playback duration in seconds (<c>0</c> means manually completed via <see cref="DialogueManager.StopCurrent"/>).</param>
public readonly record struct DialogueCue(
    string LineId,
    SoundHandle Sound,
    int Priority = 0,
    DialogueInterruptPolicy InterruptPolicy = DialogueInterruptPolicy.Queue,
    float DurationSeconds = 0.0f);
